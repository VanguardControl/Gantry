// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.ComponentModel;
using System.Globalization;
using System.Threading.Tasks;
using Serilog;
using SS14.Launcher.Errors;
using SS14.Launcher.Localization;
using SS14.Launcher.Models.Data;
using SS14.Launcher.Updates;

namespace SS14.Launcher.ViewModels;

/// <summary>
/// What the player sees of new versions of Gantry: the notice under the menu, the rows in Settings, and the window for a version that is
/// too old. See UPDATES.md.
/// </summary>
public sealed class UpdatesViewModel : ViewModelBase
{
    private static readonly TimeSpan CheckAgainAfter = TimeSpan.FromHours(4);
    private static readonly TimeSpan InstallAgainAfter = TimeSpan.FromHours(1);

    private readonly LauncherUpdater _updater;
    private readonly DataManager _cfg;
    private readonly IUpdateHost _host;
    private readonly LocalizationManager _loc = LocalizationManager.Instance;

    // "Later" counts until Gantry is closed. A version that was stopped is another matter than a new one, so it has its own.
    private bool _isNewVersionPutOff;
    private bool _isStoppedPutOff;

    private bool _isChecking;
    private bool _isInstallingForPlayer;
    private int _percent;
    private DateTimeOffset _lastFailedInstall;

    public UpdatesViewModel(LauncherUpdater updater, DataManager cfg, IUpdateHost host)
    {
        _updater = updater;
        _cfg = cfg;
        _host = host;
        updater.PropertyChanged += OnUpdaterChanged;
    }

    private void OnUpdaterChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LauncherUpdater.Progress))
        {
            // Comes for every few kilobytes.
            var percent = _updater.Progress is { Total: > 0 } progress ? (int)(progress.Done * 100 / progress.Total) : 0;
            if (percent == _percent)
                return;

            _percent = percent;
        }

        Refresh();
    }

    /// <summary>Everything here depends on the same few things, so all of it is looked at again.</summary>
    private void Refresh() => OnPropertyChanged(string.Empty);

    private string New => _updater.NewVersion ?? "";
    private string Percent => _percent.ToString(CultureInfo.CurrentCulture);

    // ---- The settings ----

    /// <summary>Off if this build has no key. Then there is nothing to set.</summary>
    public bool IsOn => _updater.State != UpdateState.Off;

    public bool CanEverInstall => IsOn && _updater.CanEverInstall;

    public bool InstallAutomatically
    {
        get => _cfg.GetCVar(CVars.InstallUpdatesAutomatically);
        set
        {
            _cfg.SetCVar(CVars.InstallUpdatesAutomatically, value);
            _cfg.CommitConfig();
            Refresh();
            InstallInBackground();
        }
    }

    public bool GetVersionsEarly
    {
        get => _cfg.GetCVar(CVars.NewVersionsEarly);
        set
        {
            _cfg.SetCVar(CVars.NewVersionsEarly, value);
            _cfg.CommitConfig();
            Refresh();
            Check();
        }
    }

    public string StatusText
    {
        get
        {
            var text = _updater.State switch
            {
                UpdateState.Off => _loc.GetString("gantry-update-status-off"),
                UpdateState.Installing => _loc.GetString("gantry-update-status-downloading", ("version", New), ("percent", Percent)),
                UpdateState.Ready => _loc.GetString("gantry-update-status-ready", ("version", New)),
                UpdateState.UpToDate when _updater.IsStopped => _loc.GetString("gantry-update-status-stopped"),
                UpdateState.UpToDate => _loc.GetString("gantry-update-status-newest"),
                UpdateState.Available when _updater.Failure is { } code
                    => _loc.GetString("gantry-update-status-install-failed", ("version", New)) + " " + GetReason(code),
                UpdateState.Available when _updater.IsHeld => _loc.GetString("gantry-update-status-held", ("version", New)),
                UpdateState.Available => _loc.GetString("gantry-update-status-available", ("version", New)),
                _ when _updater.Failure is { } code => _loc.GetString("gantry-update-status-check-failed") + " " + GetReason(code),
                _ => ""
            };

            if (!IsOn)
                return text;

            return (text + "\n" + LastCheckText).Trim();
        }
    }

    private string LastCheckText
    {
        get
        {
            if (_updater.LastCheck is not { } last)
                return _loc.GetString("gantry-update-never-checked");

            var local = last.LocalDateTime;
            var time = local.ToString(local.Date == DateTime.Today ? "t" : "g", CultureInfo.CurrentCulture);
            return _loc.GetString("gantry-update-last-check", ("time", time));
        }
    }

    /// <summary>Why something failed, in plain words, and the code for staff.</summary>
    private string GetReason(ErrorCode code)
    {
        var area = $"gantry-update-reason-{code.Area.ToLowerInvariant()}";
        var reason = _loc.TryGetString($"{area}-{code.Number:D3}") ?? _loc.TryGetString(area) ?? _loc.GetString("gantry-update-reason-other");
        return $"{reason} {_loc.GetString("error-code-label", ("code", code.ToString()))}";
    }

    private UpdateAction StatusAction => _updater.State switch
    {
        UpdateState.Ready => UpdateAction.Restart,
        UpdateState.Available => _updater.CanInstall ? UpdateAction.Update : UpdateAction.Download,
        _ => UpdateAction.Check
    };

    public string StatusActionText => _isChecking ? _loc.GetString("gantry-update-checking") : GetText(StatusAction);
    public bool IsStatusActionGreen => StatusAction == UpdateAction.Update;
    public bool CanUseStatusAction => !_isChecking && _updater.State != UpdateState.Installing;

    public void StatusActionPressed() => Run(StatusAction);

    public bool CanGoBack => _updater.CheckGoBack() == GoBackResult.Done;

    public string GoBackTitle => _updater.PreviousVersion is { } previous
        ? _loc.GetString("gantry-go-back-to", ("version", previous))
        : _loc.GetString("gantry-go-back-title");

    public string GoBackText
    {
        get
        {
            var key = _updater.CheckGoBack() switch
            {
                GoBackResult.Done => "gantry-go-back-desc",
                GoBackResult.NoPrevious => "gantry-go-back-none",
                GoBackResult.BelowMinimum => "gantry-go-back-too-old",
                GoBackResult.Stopped => "gantry-go-back-stopped",
                _ => "gantry-go-back-busy"
            };
            return _loc.GetString(key, ("version", _updater.PreviousVersion ?? ""), ("running", _updater.Running));
        }
    }

    // ---- The notice ----

    private enum NoticeKind
    {
        None,
        NewVersion,
        Downloading,
        Ready,
        GoBack,
        Older
    }

    private NoticeKind Notice
    {
        get
        {
            switch (_updater.State)
            {
                case UpdateState.Installing:
                    return _isInstallingForPlayer ? NoticeKind.Downloading : NoticeKind.None;

                case UpdateState.Ready:
                    return NoticeKind.Ready;

                case UpdateState.Available when !_updater.IsHeld:
                    return _isNewVersionPutOff || IsHandledInBackground ? NoticeKind.None : NoticeKind.NewVersion;

                case UpdateState.Available or UpdateState.UpToDate when _updater.IsStopped && !_isStoppedPutOff:
                    return CanGoBack ? NoticeKind.GoBack
                        : _updater.OlderVersion != null ? NoticeKind.Older
                        : NoticeKind.None;

                default:
                    return NoticeKind.None;
            }
        }
    }

    private bool IsHandledInBackground => InstallAutomatically && _updater.Failure == null && _updater.CanInstallInBackground;

    public bool HasNotice => Notice != NoticeKind.None;

    public string NoticeTitle => Notice switch
    {
        NoticeKind.NewVersion => _loc.GetString("gantry-update-notice-new", ("version", New)),
        NoticeKind.Downloading => _loc.GetString("gantry-update-notice-downloading", ("version", New)),
        NoticeKind.Ready => _loc.GetString("gantry-update-notice-ready", ("version", New)),
        _ => _loc.GetString("gantry-update-notice-stopped")
    };

    public string NoticeText => Notice switch
    {
        NoticeKind.NewVersion when _updater.IsStopped => _loc.GetString("gantry-update-notice-new-stopped-desc"),
        NoticeKind.NewVersion => _loc.GetString(_updater.CanInstall ? "gantry-update-notice-new-desc" : "gantry-update-notice-download-desc"),
        NoticeKind.Downloading => _loc.GetString("gantry-update-notice-downloading-desc", ("percent", Percent)),
        NoticeKind.Ready => _loc.GetString("gantry-update-notice-ready-desc"),
        NoticeKind.GoBack => _loc.GetString("gantry-update-notice-go-back-desc", ("version", _updater.Running)),
        NoticeKind.Older => _loc.GetString("gantry-update-notice-older-desc", ("version", _updater.OlderVersion)),
        _ => ""
    };

    private UpdateAction NoticeAction => Notice switch
    {
        NoticeKind.NewVersion => _updater.CanInstall ? UpdateAction.Update : UpdateAction.Download,
        NoticeKind.GoBack => UpdateAction.GoBack,
        NoticeKind.Older => UpdateAction.Download,
        _ => UpdateAction.None
    };

    public bool HasNoticeButtons => NoticeAction != UpdateAction.None;
    public string NoticeActionText => GetText(NoticeAction);

    public void NoticeActionPressed() => Run(NoticeAction);

    public void LaterPressed()
    {
        if (Notice == NoticeKind.NewVersion)
            _isNewVersionPutOff = true;
        else
            _isStoppedPutOff = true;

        Refresh();
    }

    // ---- The window for a version that is too old ----

    public bool CanUpdateNow => _updater.CanInstallNow;

    /// <summary>Also as a way out if the update just failed.</summary>
    public bool ShowDownload => !CanUpdateNow || _updater.Failure != null;

    public string OutOfDateText => _loc.GetString(CanUpdateNow ? "gantry-out-of-date-update" : "gantry-out-of-date-download");

    public string BusyText => _updater.State == UpdateState.Installing
        ? _loc.GetString("gantry-updating-percent", ("percent", Percent))
        : _loc.GetString("gantry-updating");

    // ---- What the buttons do ----

    private enum UpdateAction
    {
        None,
        Check,
        Update,
        Download,
        GoBack,
        Restart
    }

    private string GetText(UpdateAction action) => action switch
    {
        UpdateAction.Check => _loc.GetString("gantry-update-check"),
        UpdateAction.Update => _loc.GetString("gantry-update-now"),
        UpdateAction.Download => _loc.GetString("gantry-update-download"),
        UpdateAction.GoBack => GoBackTitle,
        UpdateAction.Restart => _loc.GetString("gantry-update-restart"),
        _ => ""
    };

    private void Run(UpdateAction action)
    {
        switch (action)
        {
            case UpdateAction.Download:
                Download();
                break;

            // Nothing changes while a game runs, but a press on a button needs an answer.
            case UpdateAction.Check or UpdateAction.Update or UpdateAction.GoBack or UpdateAction.Restart when _updater.IsGameRunning:
                _host.ShowGameIsRunning();
                break;

            case UpdateAction.Check:
                Check();
                break;

            case UpdateAction.Update:
                Update();
                break;

            case UpdateAction.GoBack:
                GoBackPressed();
                break;

            case UpdateAction.Restart:
                _host.Restart();
                break;
        }
    }

    public void Download()
        => _host.OpenLink((_updater.NewVersion ?? _updater.OlderVersion) is { } version ? ConfigConstants.VersionUrl(version) : ConfigConstants.DownloadUrl);

    public void GoBackPressed()
    {
        if (_updater.IsGameRunning)
        {
            _host.ShowGameIsRunning();
            return;
        }

        var version = _updater.PreviousVersion;
        var result = _updater.GoBack();
        Log.Information("Going back to {Version}: {Result}", version, result);

        if (result == GoBackResult.Done)
            _host.Restart();
        else if (result == GoBackResult.Busy)
            _host.ShowUpdateFailed(ErrorCodes.UpgBusy);

        Refresh();
    }

    /// <summary>Installs the new version while the player goes on, and then starts it.</summary>
    private async void Update()
    {
        _isInstallingForPlayer = true;
        try
        {
            if (await _updater.InstallAsync())
            {
                // Otherwise it runs from the next start, and the notice says so.
                if (!_host.IsConnecting)
                    _host.Restart();
            }
            else if (_updater.Failure is { } code)
            {
                _host.ShowUpdateFailed(code);
            }
        }
        finally
        {
            _isInstallingForPlayer = false;
            Refresh();
        }
    }

    private async void Check()
    {
        if (_isChecking)
            return;

        _isChecking = true;
        Refresh();
        try
        {
            await _updater.CheckAsync();
        }
        catch (Exception e)
        {
            Log.Warning(e, "The check for a new version of Gantry failed");
        }
        finally
        {
            _isChecking = false;
            Refresh();
        }

        InstallInBackground();
    }

    /// <summary>
    /// If the player wants that. A failure shows in Settings and brings up the notice, and is tried again later.
    /// </summary>
    public async void InstallInBackground()
    {
        try
        {
            if (!InstallAutomatically || _host.IsConnecting || !_updater.CanInstallInBackground
                || DateTimeOffset.UtcNow - _lastFailedInstall < InstallAgainAfter)
            {
                return;
            }

            if (!await _updater.InstallAsync(automatic: true) && _updater.Failure != null)
                _lastFailedInstall = DateTimeOffset.UtcNow;
        }
        catch (Exception e)
        {
            Log.Warning(e, "Unable to install the new version in the background");
        }
    }

    /// <summary>
    /// Called every few minutes. Checks again after some hours, and goes on with what a game has interrupted.
    /// </summary>
    public void OnTimer()
    {
        if (!IsOn || _host.IsConnecting)
            return;

        if (_updater.LastCheck is not { } last || DateTimeOffset.Now - last > CheckAgainAfter)
            Check();
        else
            InstallInBackground();
    }
}

/// <summary>What the updates need from the window.</summary>
public interface IUpdateHost
{
    bool IsConnecting { get; }

    /// <summary>Closes Gantry and starts the current version.</summary>
    void Restart();

    void OpenLink(string url);
    void ShowUpdateFailed(ErrorCode code);
    void ShowGameIsRunning();
}
