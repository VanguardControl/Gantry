// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Toolkit.Mvvm.ComponentModel;
using Serilog;
using SS14.Launcher.Errors;
using SS14.Launcher.Models.ContentManagement;
using SS14.Launcher.Models.Data;

namespace SS14.Launcher.Updates;

/// <summary>
/// Decides whether there is a newer Gantry for this player, and installs it. See UPDATES.md.
/// </summary>
public sealed partial class LauncherUpdater : ObservableObject
{
    private readonly LauncherVersions _versions;
    private readonly LauncherInfoStore _store;
    private readonly PackageInstaller? _installer;
    private readonly LauncherPlatform? _platform;
    private readonly Func<UpdateRing> _ring;
    private readonly Func<bool> _isGameRunning;

    private LauncherPackage? _package;
    private UpdateRings? _rings;
    private CancellationTokenSource? _installing;

    [ObservableProperty] private UpdateState _state = UpdateState.Unknown;

    /// <summary>The newer version, if there is one for this player.</summary>
    [ObservableProperty] private string? _newVersion;

    /// <summary>
    /// Whether Gantry went back from the new version. Then it is only installed if the player asks for it in Settings.
    /// </summary>
    [ObservableProperty] private bool _isHeld;

    /// <summary>When the last check ended, however it ended.</summary>
    [ObservableProperty] private DateTimeOffset? _lastCheck;

    /// <summary>
    /// If this version was stopped, the highest lower one that is open to everyone. Only for a player who can't go back with <see cref="GoBack"/>
    /// and whose starter wouldn't start an installed version anyway.
    /// </summary>
    [ObservableProperty] private string? _olderVersion;

    /// <summary>Why the last check or installation failed.</summary>
    [ObservableProperty] private ErrorCode? _failure;

    [ObservableProperty] private (long Done, long Total)? _progress;

    /// <summary>
    /// Whether the player pressed the button for another version than this one, which is what is offered by now. It takes another press.
    /// </summary>
    [ObservableProperty] private bool _hasChanged;

    /// <summary>Whether this version was stopped because something is wrong with it.</summary>
    [ObservableProperty] private bool _isStopped;

    public LauncherUpdater(
        LauncherVersions versions,
        LauncherInfoStore store,
        PackageInstaller? installer,
        LauncherPlatform? platform,
        Func<UpdateRing> ring,
        Func<bool> isGameRunning)
    {
        _versions = versions;
        _store = store;
        _installer = installer;
        _platform = platform;
        _ring = ring;
        _isGameRunning = isGameRunning;

        if (!store.IsEnabled)
            _state = UpdateState.Off;

        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(State))
                OnPropertyChanged(nameof(CanInstallNow));
        };
    }

    public static LauncherUpdater Create(LauncherVersions versions, HttpClient http, DataManager cfg)
    {
        var platform = LauncherPlatform.Current;
        var store = new LauncherInfoStore(
            http,
            ConfigConstants.LauncherInfoUrl,
            ConfigConstants.LauncherRingsUrl,
            LauncherPaths.PathLauncherInfo,
            LauncherKey.Load(LauncherPaths.PathLauncherKey, LauncherPaths.PathLupinePublicKey));

        return new LauncherUpdater(
            versions,
            store,
            platform == null ? null : new PackageInstaller(versions, http, platform),
            platform,
            () => versions.IsStaff ? UpdateRing.Staff
                : cfg.GetCVar(CVars.NewVersionsEarly) ? UpdateRing.Volunteers
                : UpdateRing.Everyone,
            IsAnyGameRunning);
    }

    /// <summary>
    /// Whether this version is too old to join servers. Comes from the last signed file, so it also holds offline.
    /// </summary>
    public bool IsBelowMinimum => VersionFolder.IsNewer(_store.Minimum, _versions.Running);

    /// <summary>
    /// Whether Gantry can install the new version. If not, all it can do is to show where to get it.
    /// </summary>
    public bool CanInstall => _package != null && _installer != null && _versions.Starter != null;

    /// <summary>Whether this Gantry can replace itself at all. It can't on macOS, and not without the starter.</summary>
    public bool CanEverInstall => _installer != null && _versions.Starter != null;

    public string Running => _versions.Running;

    public bool IsGameRunning => _isGameRunning();

    /// <summary>For a button: there is a new version, and nothing speaks against installing it now.</summary>
    public bool CanInstallNow => CanInstall && State == UpdateState.Available;

    /// <summary>The version that <see cref="GoBack"/> leads to. Null if there is none.</summary>
    public string? PreviousVersion => _versions.GetPrevious();

    /// <summary>What <see cref="GoBack"/> would answer now.</summary>
    public GoBackResult CheckGoBack()
    {
        if (State is UpdateState.Installing or UpdateState.Ready)
            return GoBackResult.Busy;

        if (PreviousVersion is not { } previous)
            return GoBackResult.NoPrevious;

        if (VersionFolder.IsNewer(Minimum, previous))
            return GoBackResult.BelowMinimum;

        return _rings?.IsStopped(previous) == true ? GoBackResult.Stopped : GoBackResult.Done;
    }

    /// <summary>Makes the previous version the one that the next start uses.</summary>
    public GoBackResult GoBack()
    {
        var result = CheckGoBack();
        return result == GoBackResult.Done ? _versions.GoBack(Minimum) : result;
    }

    /// <summary>The lowest version that <see cref="LauncherVersions.GoBack"/> may lead to.</summary>
    public string? Minimum => _store.Minimum;

    /// <summary>
    /// Looks for a newer version. Does nothing while a game runs.
    /// </summary>
    public async Task CheckAsync(CancellationToken cancel = default)
    {
        if (State is UpdateState.Off or UpdateState.Installing or UpdateState.Ready || _isGameRunning())
            return;

        HasChanged = false;
        State = await FindVersionAsync(cancel);
    }

    /// <summary>Gets the information anew and decides what this player is offered.</summary>
    private async Task<UpdateState> FindVersionAsync(CancellationToken cancel)
    {
        var fetched = await _store.FetchAsync(cancel);
        OnPropertyChanged(nameof(IsBelowMinimum));

        LastCheck = DateTimeOffset.Now;
        _package = null;
        Failure = fetched.Failure;

        if (fetched is not { Info: { } info, Rings: { } rings, Failure: null })
        {
            NewVersion = null;
            IsHeld = false;
            return UpdateState.Unknown;
        }

        _rings = rings;
        IsStopped = rings.IsStopped(_versions.Running);
        OlderVersion = IsStopped && !_versions.IsInstalled ? ChooseOlder(info, rings, _versions.Running) : null;

        // Somebody went back from the held version. But if this one can't join servers any more, it may be the only way.
        var held = IsBelowMinimum ? null : _versions.Folder.ReadState().Held;
        var chosen = Choose(info, rings, _ring(), _versions.Running, held);
        IsHeld = chosen == null && held != null && Choose(info, rings, _ring(), _versions.Running, null) == held;
        NewVersion = IsHeld ? held : chosen;

        if (NewVersion != null && _platform != null)
            _package = info.Versions[NewVersion].Packages!.GetValueOrDefault(_platform.Name);

        OnPropertyChanged(nameof(CanInstall));
        Log.Information("Running {Running}, newest version for us is {New}{Held}",
            _versions.Running, NewVersion ?? "the same", IsHeld ? ", which we went back from" : "");
        return NewVersion == null ? UpdateState.UpToDate : UpdateState.Available;
    }

    private static string? ChooseOlder(LauncherInfo info, UpdateRings rings, string running)
    {
        return info.Versions.Keys
            .Where(v => VersionFolder.IsNewer(running, v) && !VersionFolder.IsNewer(info.Minimum, v) && rings.Allows(v, UpdateRing.Everyone))
            .MaxBy(Version.Parse);
    }

    /// <summary>
    /// The highest version that is in the signed file, not below its minimum, open for the player and newer than the running one.
    /// </summary>
    /// <param name="held">A version not to offer. Null if there is none.</param>
    internal static string? Choose(LauncherInfo info, UpdateRings rings, UpdateRing player, string running, string? held)
    {
        return info.Versions.Keys
            .Where(v => VersionFolder.IsNewer(v, running) && !VersionFolder.IsNewer(info.Minimum, v) && v != held && rings.Allows(v, player))
            .MaxBy(Version.Parse);
    }

    /// <summary>
    /// Installs the version that <see cref="CheckAsync"/> found. It runs from the next start on. Only call this when the player has pressed a
    /// button for that version: Gantry never downloads or installs one without that.
    /// </summary>
    /// <remarks>
    /// The check can be hours old. So this asks once more, and only goes on if the same version is still offered. If it is another one by now,
    /// <see cref="HasChanged"/> is set and nothing is installed.
    /// </remarks>
    /// <returns>False if it didn't work. Then this version stays as it is, and <see cref="Failure"/> says why.</returns>
    public async Task<bool> InstallAsync()
    {
        if (State != UpdateState.Available || !CanInstall || _isGameRunning())
            return false;

        _installing = new CancellationTokenSource();
        State = UpdateState.Installing;
        Failure = null;
        HasChanged = false;
        var offered = NewVersion;
        try
        {
            var state = await FindVersionAsync(_installing.Token);
            if (state != UpdateState.Available)
            {
                Log.Warning("Version {Version} isn't offered any more", offered);
                Failure ??= ErrorCodes.UpgWithdrawn;
                State = state;
                return false;
            }

            if (NewVersion != offered || !CanInstall)
            {
                Log.Information("Version {New} is offered instead of {Version} now, so the player is asked again", NewVersion, offered);
                HasChanged = true;
                State = UpdateState.Available;
                return false;
            }

            await _installer!.InstallAsync(NewVersion!, _package!, (done, total) => Progress = (done, total), _installing.Token);
            State = UpdateState.Ready;
            return true;
        }
        catch (OperationCanceledException) when (_installing.IsCancellationRequested)
        {
            Log.Information("The update was put off");
            State = UpdateState.Available;
            return false;
        }
        catch (Exception e)
        {
            Failure = ErrorClassifier.Classify(e, ErrorCodes.GenUnexpected);
            Log.Error(e, "Unable to install version {Version} ({ErrorCode})", NewVersion, Failure);
            State = UpdateState.Available;
            return false;
        }
        finally
        {
            Progress = null;
            _installing.Dispose();
            _installing = null;
        }
    }

    /// <summary>
    /// Stops an installation because the player starts a game. The player can ask for it again.
    /// </summary>
    public void PutOff() => _installing?.Cancel();

    private static bool IsAnyGameRunning()
    {
        try
        {
            using var con = ContentManager.GetSqliteConnection();
            return ContentManager.GetRunningClientVersions(con).Count > 0;
        }
        catch (Exception e)
        {
            // We can't tell, so better don't touch anything.
            Log.Warning(e, "Unable to find out whether a game is running");
            return true;
        }
    }
}

public enum UpdateState
{
    /// <summary>This build has no public launcher key.</summary>
    Off,

    /// <summary>Not checked yet, or the check failed.</summary>
    Unknown,

    UpToDate,

    /// <summary>There is a new version. If installing it failed, the failure says why.</summary>
    Available,

    Installing,

    /// <summary>The new version runs from the next start on.</summary>
    Ready
}
