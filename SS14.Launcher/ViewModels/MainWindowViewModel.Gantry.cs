// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.ComponentModel;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using Microsoft.Toolkit.Mvvm.ComponentModel;
using Serilog;
using Splat;
using SS14.Launcher.Errors;
using SS14.Launcher.Models.Alerts;
using SS14.Launcher.Models.Data;
using SS14.Launcher.Models.Reports;
using SS14.Launcher.Updates;
using SS14.Launcher.Utility;
using SS14.Launcher.ViewModels.Login;

namespace SS14.Launcher.ViewModels;

// The Play button and the screens for starting the game. They take the place of the selected tab.
public sealed partial class MainWindowViewModel : IUpdateHost
{
    private HomeServerViewModel? _homeServer;

    [ObservableProperty] private FailedConnectionViewModel? _failedConnection;
    [ObservableProperty] private ConnectionCheckViewModel? _connectionCheck;
    [ObservableProperty] private CrashedViewModel? _crashed;

    // The one that is on the screen. It stops once it isn't any more.
    private ConnectionCheckViewModel? _shownCheck;
    private CrashedViewModel? _shownCrash;

    public HomeServerViewModel HomeServer => _homeServer ??= new HomeServerViewModel(
        ConfigConstants.HomeServerAddress,
        () => LoggedIn && HomeTab.IsSelected && ConnectingVM == null,
        () => Control?.WindowState == WindowState.Minimized,
        Alerts);

    private AlertsViewModel? _alerts;

    public AlertsViewModel Alerts => _alerts ??= new AlertsViewModel(
        _cfg,
        DesktopAlerts.Create(),
        () => IsConnecting || GantryUpdater.IsGameRunning,
        () => Control is { IsActive: true, WindowState: not WindowState.Minimized },
        () => Control?.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero);

    public bool IsConnecting => ConnectingVM != null;
    public bool IsNotConnecting => ConnectingVM == null;
    public bool ShowTab => ConnectingVM == null && FailedConnection == null && ConnectionCheck == null && Crashed == null;
    public bool CanPlay => IsNotConnecting && HomeServer.IsSet;

    public string PlayText => _loc.GetString(IsConnecting ? "gantry-play-busy" : "gantry-play");

    private void InitializeGantry()
    {
        PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(ConnectingVM):
                    if (ConnectingVM != null)
                    {
                        FailedConnection = null;
                        ConnectionCheck = null;
                        Crashed = null;
                        GantryUpdater.PutOff();
                    }

                    OnPropertyChanged(nameof(IsConnecting));
                    OnPropertyChanged(nameof(IsNotConnecting));
                    OnPropertyChanged(nameof(ShowTab));
                    OnPropertyChanged(nameof(CanPlay));
                    OnPropertyChanged(nameof(PlayText));
                    break;

                case nameof(Crashed):
                    _shownCrash?.Stop();
                    _shownCrash = Crashed;
                    OnPropertyChanged(nameof(ShowTab));
                    break;

                case nameof(FailedConnection):
                case nameof(ConnectionCheck):
                    if (e.PropertyName == nameof(FailedConnection) && FailedConnection != null)
                        ConnectionCheck = null;

                    var shown = FailedConnection?.Check ?? ConnectionCheck;
                    if (shown != _shownCheck)
                    {
                        _shownCheck?.Stop();
                        if (_shownCheck != null)
                            _shownCheck.PropertyChanged -= NoteCheck;

                        _shownCheck = shown;
                        if (_shownCheck != null)
                            _shownCheck.PropertyChanged += NoteCheck;
                    }

                    OnPropertyChanged(nameof(ShowTab));
                    break;

                case nameof(SelectedIndex):
                case nameof(LoggedIn):
                    FailedConnection = null;
                    ConnectionCheck = null;
                    Crashed = null;
                    break;
            }
        };

        HomeServer.PropertyChanged += (_, _) => OnPropertyChanged(nameof(CanPlay));
        HomeServer.JoinNow = () =>
        {
            // The press was a while ago, so a download needs a yes, and nothing that the player does now is interrupted.
            if (LoggedIn && !IsConnecting && OverlayViewModel == null && !GantryUpdater.IsGameRunning)
                ConnectingViewModel.StartConnect(this, HomeServer.Address, wasPressed: false);
        };
    }

    public LauncherUpdater GantryUpdater { get; } = Locator.Current.GetRequiredService<LauncherUpdater>();

    public UpdatesViewModel Updates { get; private set; } = default!;

    private DispatcherTimer? _updateTimer;

    private void InitializeUpdates()
    {
        Updates = new UpdatesViewModel(GantryUpdater, _cfg, this);
        OptionsTab.Updates = Updates;
        OptionsTab.Alerts = Alerts;
        OptionsTab.Ask = Ask;

        GantryUpdater.PropertyChanged += (_, e) =>
        {
            // Not the state, which stays the same when one new version follows another.
            if (e.PropertyName == nameof(GantryUpdater.NewVersion) && GantryUpdater is { IsHeld: false, NewVersion: { } version })
                Alerts.OnNewVersion(version);
        };

        Updates.PropertyChanged += (_, _) =>
        {
            // The spinner that covers the window shows how far it is.
            if (_isReplacingOldVersion)
                BusyTask = Updates.BusyText;
        };
    }

    // Set while a version that is too old is replaced. Nothing else can be done until then.
    private bool _isReplacingOldVersion;

    private async Task<bool> ReplaceOldVersion()
    {
        _isReplacingOldVersion = true;
        BusyTask = Updates.BusyText;
        try
        {
            return await GantryUpdater.InstallAsync();
        }
        finally
        {
            _isReplacingOldVersion = false;
        }
    }

    /// <summary>
    /// Looks for a new version of Gantry. Nothing is downloaded: that takes a press on a button, also if this version is too old to join servers.
    /// </summary>
    private async Task CheckGantryUpdate()
    {
        await GantryUpdater.CheckAsync();
        _updateTimer ??= new DispatcherTimer(TimeSpan.FromMinutes(5), DispatcherPriority.Background, (_, _) =>
        {
            Updates.OnTimer();
            OutOfDate |= GantryUpdater.IsBelowMinimum;
        });
    }

    /// <summary>
    /// The player wants the new version now, because this one is too old to join servers.
    /// </summary>
    public async void UpdatePressed()
    {
        if (GantryUpdater.IsGameRunning)
        {
            ShowGameIsRunning();
            return;
        }

        try
        {
            if (await ReplaceOldVersion())
                Restart();
            else if (GantryUpdater.Failure is { } code)
                ShowUpdateFailed(code);
        }
        finally
        {
            BusyTask = null;
        }
    }

    /// <summary>Asks something with the texts <c>[key]-title</c>, <c>[key]-desc</c> and <c>[key]-yes</c>.</summary>
    public void Ask(string key, Action yes)
    {
        if (OverlayViewModel == null)
        {
            OverlayViewModel = new QuestionViewModel(
                this, _loc.GetString($"{key}-title"), _loc.GetString($"{key}-desc"), _loc.GetString($"{key}-yes"), yes);
        }
    }

    /// <summary>Opens a website out of a text that we didn't write, after the player has said yes.</summary>
    public void AskToOpen(string address)
    {
        if (OverlayViewModel == null && Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http")
            OverlayViewModel = new OpenLinkViewModel(this, uri);
    }

    public void OpenLink(string url) => Helpers.OpenUri(new Uri(url));

    public void ShowUpdateFailed(ErrorCode code) => ShowErrorOverlay("gantry-update-failed-title", "gantry-update-failed-desc", code);

    public void ShowGameIsRunning()
    {
        PushOverlay(new AuthErrorsOverlayViewModel(
            this,
            _loc.GetString("gantry-update-game-title"),
            [_loc.GetString("gantry-update-game-desc")]));
    }

    public void Restart()
    {
        Locator.Current.GetRequiredService<LauncherVersions>().RestartWanted = true;
        Control?.Close();
    }

    /// <summary>
    /// The window is open, so this version works.
    /// </summary>
    public void OnGantryOpened()
    {
        var versions = Locator.Current.GetRequiredService<LauncherVersions>();
        versions.ReportStarted();
        Log.Information("The window is open");
        Task.Run(versions.Clean);

        if (versions.WentBackFrom != null)
            ShowErrorOverlay("gantry-went-back-title", "gantry-went-back-desc", ErrorCodes.UpgDidNotStart, showHint: false);
    }

    public void PlayPressed()
    {
        if (CanPlay)
            ConnectingViewModel.StartConnect(this, HomeServer.Address);
    }

    /// <summary>
    /// Shows why the game didn't start, in place of the selected tab.
    /// </summary>
    /// <param name="retry">Starts the same thing again. Null if that isn't possible.</param>
    /// <param name="address">The server, to test the way to it. Null if it wasn't about a server.</param>
    /// <param name="number">The number of this try, see <see cref="JoinNumber"/>.</param>
    public void ShowFailedConnection(
        string title, string message, ErrorCode code, string codeText, Action? retry, string? address = null, string? number = null)
    {
        var check = address != null && UriHelper.TryParseSs14Uri(address, out var server)
            ? new ConnectionCheckViewModel(server, null, code, joinNumber: number)
            : null;

        Crashed = null;
        FailedConnection = new FailedConnectionViewModel(this, title, message, code, codeText, retry, check, number);
        check?.StartAfterFailure();
    }

    /// <summary>
    /// Shows that the game crashed, in place of the selected tab, unless the player is already busy with something else.
    /// </summary>
    /// <param name="address">The server. Null for a file.</param>
    public void ShowCrash(GameEnd end, string? address, string report)
    {
        var plan = CrashPacing.Shared.Note(end, address != null, _cfg.GetCVar(CVars.RejoinAfterCrash));
        if (ConnectingVM != null || !LoggedIn)
            return;

        // A second game is still open, so nobody waits for this one.
        if (plan == RejoinPlan.Countdown && GantryUpdater.IsGameRunning)
            plan = RejoinPlan.SwitchedOff;

        FailedConnection = null;
        ConnectionCheck = null;
        Crashed = new CrashedViewModel(this, end, plan, address, report);
    }

    /// <summary>
    /// Tests the way to a server because the player asked for it.
    /// </summary>
    public void CheckConnection(string address, string? name)
    {
        if (IsConnecting || !UriHelper.TryParseSs14Uri(address, out var server))
            return;

        FailedConnection = null;
        Crashed = null;
        ConnectionCheck = new ConnectionCheckViewModel(server, name, null, back: () => ConnectionCheck = null);
        ConnectionCheck.Start();
    }

    private void NoteCheck(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is ConnectionCheckViewModel { HasVerdict: true } check)
            HomeServer.NoteCheck(check.Server, check.VerdictText);
    }

    /// <summary>
    /// Leaves the page or the question that is open, as its Back or Cancel button would. A running download has to be cancelled with its button.
    /// </summary>
    /// <returns>False if there was nothing to leave.</returns>
    public bool EscapePressed()
    {
        if (OverlayViewModel is OpenLinkViewModel link)
            link.Cancel();
        else if (OverlayViewModel is QuestionViewModel question)
            question.Cancel();
        else if (OverlayViewModel != null || BusyTask != null || OutOfDate || ShowWarning || !LoggedIn || IsConnecting)
            return false;
        else if (Crashed is { IsCounting: true } counting)
            counting.Stop();
        else if (Crashed != null)
            Crashed.Back();
        else if (FailedConnection != null)
            FailedConnection.Back();
        else if (ConnectionCheck != null)
            ConnectionCheck.Cancel();
        else if (GuidesTab is { IsSelected: true, ShowPage: true })
            GuidesTab.Back();
        else if (OptionsTab is { IsSelected: true, ShowCredits: true })
            OptionsTab.CloseCredits();
        else if (OptionsTab is { IsSelected: true, ShowHistory: true })
            OptionsTab.CloseHistory();
        else if (OptionsTab is { IsSelected: true, ShowDevices: true })
            OptionsTab.CloseDevices();
        else
            return false;

        return true;
    }

    /// <summary>The window is back, so what Home shows may be old.</summary>
    public void OnRestored()
    {
        if (LoggedIn && HomeTab.IsSelected && ConnectingVM == null)
            HomeServer.Refresh();
    }

    public void CheckHomeServer()
    {
        if (HomeServer.IsSet)
            CheckConnection(HomeServer.Address, HomeServer.IsOnline ? HomeServer.Name : null);
    }
}
