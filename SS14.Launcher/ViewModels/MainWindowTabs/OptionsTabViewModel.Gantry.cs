// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.ComponentModel;
using Microsoft.Toolkit.Mvvm.ComponentModel;
using Splat;
using SS14.Launcher.Localization;
using SS14.Launcher.Models.Data;
using SS14.Launcher.Models.Reports;
using SS14.Launcher.Utility;

namespace SS14.Launcher.ViewModels.MainWindowTabs;

public partial class OptionsTabViewModel
{
    [ObservableProperty] private bool _showCredits;
    [ObservableProperty] private bool _showHistory;

    public bool ShowSettings => !ShowCredits && !ShowHistory;

    public HistoryViewModel History { get; } = new(Locator.Current.GetRequiredService<JoinHistory>());

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(ShowCredits) or nameof(ShowHistory))
            OnPropertyChanged(nameof(ShowSettings));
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
    }
}
