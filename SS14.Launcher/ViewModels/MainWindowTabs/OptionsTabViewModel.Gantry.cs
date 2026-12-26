// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using Microsoft.Toolkit.Mvvm.ComponentModel;
using SS14.Launcher.Localization;
using SS14.Launcher.Models.Data;

namespace SS14.Launcher.ViewModels.MainWindowTabs;

public partial class OptionsTabViewModel
{
    [ObservableProperty] private bool _showCredits;

    /// <summary>Set by the window, which shows the same things.</summary>
    [ObservableProperty] private UpdatesViewModel? _updates;

    /// <summary>Set by the window too.</summary>
    [ObservableProperty] private AlertsViewModel? _alerts;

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
    }
}
