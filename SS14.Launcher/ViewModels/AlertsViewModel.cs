// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using Serilog;
using SS14.Launcher.Localization;
using SS14.Launcher.Models.Alerts;
using SS14.Launcher.Models.Data;
using SS14.Launcher.Models.ServerStatus;

namespace SS14.Launcher.ViewModels;

/// <summary>
/// Messages on the desktop, each only if the player switched it on. An alert that can't be shown right away is dropped: nobody wants
/// to hear after a game what happened during it.
/// </summary>
/// <param name="cfg">Has the switches.</param>
/// <param name="desktop">Shows the messages.</param>
/// <param name="isPlaying">Whether a game runs or is about to.</param>
/// <param name="isInFront">Whether the player looks at Gantry already.</param>
/// <param name="getWindow">The launcher's window.</param>
public sealed class AlertsViewModel(
    DataManager cfg,
    IDesktopAlerts desktop,
    Func<bool> isPlaying,
    Func<bool> isInFront,
    Func<IntPtr> getWindow) : ViewModelBase
{
    private readonly LocalizationManager _loc = LocalizationManager.Instance;
    private string? _knownVersion;

    public bool IsSupported => desktop.IsSupported;

    public bool NewShift
    {
        get => cfg.GetCVar(CVars.AlertNewShift);
        set => Set(CVars.AlertNewShift, value);
    }

    public bool ServerBack
    {
        get => cfg.GetCVar(CVars.AlertServerBack);
        set => Set(CVars.AlertServerBack, value);
    }

    public bool Update
    {
        get => cfg.GetCVar(CVars.AlertUpdate);
        set => Set(CVars.AlertUpdate, value);
    }

    /// <summary>Whether the server has to be asked although nobody looks at Home.</summary>
    public bool WaitsForServer => IsSupported && (NewShift || ServerBack) && !isPlaying();

    private void Set(CVarDef<bool> setting, bool value)
    {
        cfg.SetCVar(setting, value);
        cfg.CommitConfig();
        OnPropertyChanged(string.Empty);
    }

    /// <summary>The settings were changed somewhere else.</summary>
    public void OnReset() => OnPropertyChanged(string.Empty);

    public void OnServerNews(string server, WatchNews news)
    {
        switch (news)
        {
            case WatchNews.NewRound when NewShift:
                Show(server, "gantry-alert-new-shift");
                break;

            // One message for both, whichever of the two the player wants.
            case WatchNews.BackWithNewRound when NewShift || ServerBack:
                Show(server, "gantry-alert-back-new-shift");
                break;

            case WatchNews.Back when ServerBack:
                Show(server, "gantry-alert-back");
                break;
        }
    }

    /// <summary>Tells about each version once, and never about one that Gantry went back from.</summary>
    public void OnNewVersion(string version)
    {
        if (version == _knownVersion)
            return;

        _knownVersion = version;
        if (Update)
            Show(_loc.GetString("gantry-update-notice-new", ("version", version)), "gantry-alert-update");
    }

    private void Show(string title, string textKey)
    {
        if (!IsSupported || isInFront() || isPlaying() || desktop.IsScreenTaken)
        {
            Log.Debug("Dropped the alert {Alert}", textKey);
            return;
        }

        Log.Information("Showing the alert {Alert}", textKey);
        desktop.Show(getWindow(), title, _loc.GetString(textKey));
    }
}
