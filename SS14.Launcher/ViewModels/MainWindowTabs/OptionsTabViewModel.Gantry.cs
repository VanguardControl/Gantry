// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Microsoft.Data.Sqlite;
using Serilog;
using SS14.Launcher.Models.ContentManagement;
using SS14.Launcher.Models.Logins;
using System.ComponentModel;
using Microsoft.Toolkit.Mvvm.ComponentModel;
using Splat;
using SS14.Launcher.Localization;
using SS14.Launcher.Models.Data;
using SS14.Launcher.Models.Devices;
using SS14.Launcher.Models.Reports;
using SS14.Launcher.Utility;

namespace SS14.Launcher.ViewModels.MainWindowTabs;

public partial class OptionsTabViewModel
{
    [ObservableProperty] private bool _showCredits;
    [ObservableProperty] private bool _showHistory;
    [ObservableProperty] private bool _showDevices;

    public bool ShowSettings => !ShowCredits && !ShowHistory && !ShowDevices;

    /// <summary>There is no real device yet, so players don't see the page.</summary>
#if DEVELOPMENT
    public bool HasDevices => true;
#else
    public bool HasDevices => false;
#endif

    private DevicesViewModel? _devices;

    public DevicesViewModel? Devices
    {
        get => _devices;
        internal set
        {
            _devices = value;
            OnPropertyChanged();
        }
    }

    public void OpenDevices()
    {
        if (Devices == null)
        {
            var settings = new DeviceSettings(LauncherPaths.PathDevices);
            settings.Load();
            Devices = new DevicesViewModel(settings);

            // App stops them when Gantry closes.
            Locator.CurrentMutable.RegisterConstant(Devices.Control);
        }

        ShowDevices = true;
    }

    public void CloseDevices() => ShowDevices = false;

    public HistoryViewModel History { get; } = new(Locator.Current.GetRequiredService<JoinHistory>());

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(ShowCredits) or nameof(ShowHistory) or nameof(ShowDevices))
            OnPropertyChanged(nameof(ShowSettings));
        if (e.PropertyName is nameof(GameFilesSize))
            OnPropertyChanged(nameof(GameFilesText));
        if (e.PropertyName is nameof(EngineFilesSize))
            OnPropertyChanged(nameof(EngineFilesText));
        if (e.PropertyName is nameof(CheckText))
            OnPropertyChanged(nameof(CheckFilesText));
        if (e.PropertyName is nameof(StaffLogsText))
            OnPropertyChanged(nameof(LogsForStaffText));
        if (e.PropertyName is nameof(IsWorking))
            OnPropertyChanged(nameof(IsIdle));
    }

    public void OpenHistory()
    {
        History.Refresh();
        ShowHistory = true;
    }

    public void CloseHistory() => ShowHistory = false;

    /// <summary>Set by the window, which shows the same things.</summary>
    [ObservableProperty] private UpdatesViewModel? _updates;

    /// <summary>Set by the window too.</summary>
    [ObservableProperty] private AlertsViewModel? _alerts;

    // ---- Files ----

    [ObservableProperty] private string _gameFilesSize = "";
    [ObservableProperty] private string _engineFilesSize = "";
    [ObservableProperty] private string _checkText = "";
    [ObservableProperty] private string _staffLogsText = "";
    [ObservableProperty] private bool _isWorking;

    public string GameFilesText => LocalizationManager.Instance.GetString("gantry-settings-content-desc") + GameFilesSize;
    public string EngineFilesText => LocalizationManager.Instance.GetString("gantry-settings-engines-desc") + EngineFilesSize;
    public string CheckFilesText => CheckText.Length > 0 ? CheckText : LocalizationManager.Instance.GetString("gantry-settings-check-desc");
    public string LogsForStaffText => StaffLogsText.Length > 0 ? StaffLogsText : LocalizationManager.Instance.GetString("gantry-settings-staff-logs-desc");
    public bool IsIdle => !IsWorking;

    public async void MeasureFiles()
    {
        var (game, engine) = await Task.Run(() => (
            SizeOf(Path.GetDirectoryName(LauncherPaths.PathContentDb)!, Path.GetFileName(LauncherPaths.PathContentDb) + "*"),
            SizeOf(LauncherPaths.DirEngineInstallations, "*") + SizeOf(LauncherPaths.DirModuleInstallations, "*")));
        GameFilesSize = Describe(game);
        EngineFilesSize = Describe(engine);

        static string Describe(long bytes) => " " + LocalizationManager.Instance.GetString("gantry-settings-size", ("size", Helpers.FormatBytes(bytes)));
    }

    private static long SizeOf(string folder, string pattern)
    {
        try
        {
            return new DirectoryInfo(folder).EnumerateFiles(pattern, SearchOption.AllDirectories).Sum(f => f.Length);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    public async void CheckFiles()
    {
        if (IsWorking)
            return;

        var loc = LocalizationManager.Instance;
        IsWorking = true;
        CheckText = loc.GetString("gantry-settings-check-running", ("percent", 0));
        try
        {
            var result = await Task.Run(() => ContentCare.Check(
                done => Dispatcher.UIThread.Post(() =>
                {
                    if (IsWorking)
                        CheckText = loc.GetString("gantry-settings-check-running", ("percent", (int)(done * 100)));
                }), CancellationToken.None));
            CheckText = result switch
            {
                { IsGameRunning: true } => loc.GetString("gantry-settings-check-game"),
                { IsBeyondRepair: true } => loc.GetString("gantry-settings-check-broken"),
                { Damaged: > 0 } => loc.GetString("gantry-settings-check-damaged", ("damaged", result.Damaged)),
                _ => loc.GetString("gantry-settings-check-fine", ("files", result.Checked))
            };
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            Log.Error(e, "Unable to check the game files");
            CheckText = loc.GetString("gantry-settings-check-broken");
        }
        finally
        {
            IsWorking = false;
            MeasureFiles();
        }
    }

    public async void SaveStaffLogs()
    {
        if (IsWorking)
            return;

        IsWorking = true;
        try
        {
            var scrubber = CrashReport.MakeScrubber(Locator.Current.GetRequiredService<LoginManager>());
            var file = await Task.Run(() => StaffLogs.Create(LauncherPaths.DirLogs, LauncherPaths.DirStaffLogs, scrubber, DateTimeOffset.Now));
            StaffLogsText = LocalizationManager.Instance.GetString("gantry-settings-staff-logs-done", ("file", Path.GetFileName(file)));
            OpenStaffLogs(LauncherPaths.DirStaffLogs);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error(e, "Unable to put the logs together");
            StaffLogsText = LocalizationManager.Instance.GetString("gantry-settings-staff-logs-failed");
        }
        finally
        {
            IsWorking = false;
        }
    }

    /// <summary>Tests replace this, so that no window of the system opens.</summary>
    internal Action<string> OpenStaffLogs { get; set; } = Helpers.OpenFolder;

    // ---- Downloads ----

    private static readonly int[] Limits = [0, 1, 2, 5, 10, 20];

    public IReadOnlyList<LimitChoice> DownloadLimits { get; } = Limits.Select(l => new LimitChoice(l)).ToList();

    public LimitChoice? DownloadLimit
    {
        get => DownloadLimits.FirstOrDefault(l => l.Megabytes == Cfg.GetCVar(CVars.DownloadLimit)) ?? DownloadLimits[0];
        set
        {
            if (value == null)
                return;

            Cfg.SetCVar(CVars.DownloadLimit, value.Megabytes);
            Cfg.CommitConfig();
            DownloadPace.Limit = value.Megabytes * 1_000_000L;
        }
    }

    // ---- Everything as it was at first ----

    /// <summary>Set by the window.</summary>
    public Action<string, Action>? Ask { get; set; }

    public void ResetPressed() => Ask?.Invoke("gantry-reset", Reset);

    /// <summary>Only what is on this page. Accounts, favorites, the history and the game's files stay.</summary>
    internal void Reset()
    {
        foreach (var setting in new[]
                 {
                     CVars.ReducedMotion, CVars.CompatMode, CVars.LogLauncherVerbose, CVars.PrefetchFavoriteServers, CVars.RejoinAfterCrash, CVars.FasterStart,
                     CVars.NightMode, CVars.SaveInBackground,
                     CVars.AlertNewShift, CVars.AlertServerBack, CVars.AlertUpdate, CVars.NewVersionsEarly
                 })
        {
            Cfg.ResetCVar(setting);
        }

        Cfg.ResetCVar(CVars.DownloadLimit);
        DownloadPace.Limit = 0;
        Cfg.CommitConfig();
        OnPropertyChanged(string.Empty);
        Alerts?.OnReset();
        Updates?.OnReset();
    }

    public bool FasterStart
    {
        get => Cfg.GetCVar(CVars.FasterStart);
        set
        {
            Cfg.SetCVar(CVars.FasterStart, value);
            Cfg.CommitConfig();
        }
    }

    public bool NightMode
    {
        get => Cfg.GetCVar(CVars.NightMode);
        set
        {
            Cfg.SetCVar(CVars.NightMode, value);
            Cfg.CommitConfig();
        }
    }

    public bool SaveInBackground
    {
        get => Cfg.GetCVar(CVars.SaveInBackground);
        set
        {
            Cfg.SetCVar(CVars.SaveInBackground, value);
            Cfg.CommitConfig();
        }
    }

    public bool RejoinAfterCrash
    {
        get => Cfg.GetCVar(CVars.RejoinAfterCrash);
        set
        {
            Cfg.SetCVar(CVars.RejoinAfterCrash, value);
            Cfg.CommitConfig();
        }
    }

    public bool ReducedMotion
    {
        get => Cfg.GetCVar(CVars.ReducedMotion);
        set
        {
            Cfg.SetCVar(CVars.ReducedMotion, value);
            Cfg.CommitConfig();
        }
    }

    public string VersionText => LocalizationManager.Instance.GetString("gantry-settings-version",
        ("version", LauncherVersion.Version?.ToString(3)));

    public bool HasWebsite => !ConfigConstants.IsPlaceholder(ConfigConstants.WebsiteUrl);
    public bool HasDiscord => !ConfigConstants.IsPlaceholder(ConfigConstants.DiscordUrl);

    public void OpenWebsite() => Helpers.OpenUri(new Uri(ConfigConstants.WebsiteUrl));
    public void OpenDiscord() => Helpers.OpenUri(new Uri(ConfigConstants.DiscordUrl));
    public void OpenCredits() => ShowCredits = true;
    public void CloseCredits() => ShowCredits = false;

    public override void Selected()
    {
        ShowCredits = false;
        ShowHistory = false;
        ShowDevices = false;
        CheckText = IsWorking ? CheckText : "";
        StaffLogsText = "";
        MeasureFiles();
    }
}

public sealed record LimitChoice(int Megabytes)
{
    public string Text => Megabytes == 0
        ? LocalizationManager.Instance.GetString("gantry-settings-limit-none")
        : LocalizationManager.Instance.GetString("gantry-settings-limit-mb", ("mb", Megabytes));

    public override string ToString() => Text;
}
