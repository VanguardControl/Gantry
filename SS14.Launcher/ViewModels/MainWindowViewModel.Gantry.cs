// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Threading.Tasks;
using Microsoft.Toolkit.Mvvm.ComponentModel;
using Serilog;
using Splat;
using SS14.Launcher.Errors;
using SS14.Launcher.Updates;
using SS14.Launcher.Utility;

namespace SS14.Launcher.ViewModels;

// The Play button and the screens for starting the game. They take the place of the selected tab.
public sealed partial class MainWindowViewModel
{
    private HomeServerViewModel? _homeServer;

    [ObservableProperty] private FailedConnectionViewModel? _failedConnection;

    public HomeServerViewModel HomeServer => _homeServer ??= new HomeServerViewModel(
        ConfigConstants.HomeServerAddress,
        () => LoggedIn && HomeTab.IsSelected && ConnectingVM == null);

    public bool IsConnecting => ConnectingVM != null;
    public bool IsNotConnecting => ConnectingVM == null;
    public bool ShowTab => ConnectingVM == null && FailedConnection == null;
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
                        GantryUpdater.PutOff();
                    }

                    OnPropertyChanged(nameof(IsConnecting));
                    OnPropertyChanged(nameof(IsNotConnecting));
                    OnPropertyChanged(nameof(ShowTab));
                    OnPropertyChanged(nameof(CanPlay));
                    OnPropertyChanged(nameof(PlayText));
                    break;

                case nameof(FailedConnection):
                    OnPropertyChanged(nameof(ShowTab));
                    break;

                case nameof(SelectedIndex):
                case nameof(LoggedIn):
                    FailedConnection = null;
                    break;
            }
        };

        HomeServer.PropertyChanged += (_, _) => OnPropertyChanged(nameof(CanPlay));
    }

    public LauncherUpdater GantryUpdater { get; } = Locator.Current.GetRequiredService<LauncherUpdater>();

    /// <summary>
    /// Looks for a new version of Gantry. If this one is too old to join servers, it is replaced right away.
    /// </summary>
    private async Task CheckGantryUpdate()
    {
        await GantryUpdater.CheckAsync();
        if (!GantryUpdater.ShouldInstallByItself)
            return;

        BusyTask = _loc.GetString("gantry-updating");
        if (await GantryUpdater.InstallAsync(automatic: true))
            StartAgain();
    }

    /// <summary>
    /// The player wants the new version now.
    /// </summary>
    public async void UpdatePressed()
    {
        BusyTask = _loc.GetString("gantry-updating");
        try
        {
            if (await GantryUpdater.InstallAsync())
                StartAgain();
            else if (GantryUpdater.Failure is { } code)
                ShowErrorOverlay("gantry-update-failed-title", "gantry-update-failed-desc", code);
        }
        finally
        {
            BusyTask = null;
        }
    }

    private void StartAgain()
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
    public void ShowFailedConnection(string title, string message, ErrorCode code, string codeText, Action? retry)
    {
        FailedConnection = new FailedConnectionViewModel(this, title, message, code, codeText, retry);
    }
}
