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
    private CancellationTokenSource? _installing;

    [ObservableProperty] private UpdateState _state = UpdateState.Unknown;

    /// <summary>The newer version, if there is one for this player.</summary>
    [ObservableProperty] private string? _newVersion;

    /// <summary>Why the last check or installation failed.</summary>
    [ObservableProperty] private ErrorCode? _failure;

    [ObservableProperty] private (long Done, long Total)? _progress;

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

    /// <summary>For a button: there is a new version, and nothing speaks against installing it now.</summary>
    public bool CanInstallNow => CanInstall && State == UpdateState.Available;

    /// <summary>
    /// Whether to install the new version without asking: this one is too old to join servers, and it wasn't tried like that before.
    /// </summary>
    public bool ShouldInstallByItself => IsBelowMinimum && CanInstall && NewVersion != _versions.Folder.ReadState().Automatic;

    /// <summary>The lowest version that <see cref="LauncherVersions.GoBack"/> may lead to.</summary>
    public string? Minimum => _store.Minimum;

    /// <summary>
    /// Looks for a newer version. Does nothing while a game runs.
    /// </summary>
    public async Task CheckAsync(CancellationToken cancel = default)
    {
        if (State is UpdateState.Off or UpdateState.Installing or UpdateState.Ready || _isGameRunning())
            return;

        var fetched = await _store.FetchAsync(cancel);
        OnPropertyChanged(nameof(IsBelowMinimum));

        NewVersion = null;
        _package = null;
        Failure = fetched.Failure;

        if (fetched is not { Info: { } info, Rings: { } rings, Failure: null })
        {
            State = UpdateState.Unknown;
            return;
        }

        IsStopped = rings.IsStopped(_versions.Running);
        // Somebody went back from the held version. But if this one can't join servers any more, it may be the only way.
        var held = IsBelowMinimum ? null : _versions.Folder.ReadState().Held;
        NewVersion = Choose(info, rings, _ring(), _versions.Running, held);

        if (NewVersion != null && _platform != null)
            _package = info.Versions[NewVersion].Packages!.GetValueOrDefault(_platform.Name);

        OnPropertyChanged(nameof(CanInstall));
        State = NewVersion == null ? UpdateState.UpToDate : UpdateState.Available;
        Log.Information("Running {Running}, newest version for us is {New}", _versions.Running, NewVersion ?? "the same");
    }

    /// <summary>
    /// The highest version that is in the signed file, open for the player and newer than the running one.
    /// </summary>
    /// <param name="held">A version not to offer. Null if there is none.</param>
    internal static string? Choose(LauncherInfo info, UpdateRings rings, UpdateRing player, string running, string? held)
    {
        return info.Versions.Keys
            .Where(v => VersionFolder.IsNewer(v, running) && v != held && rings.Allows(v, player))
            .MaxBy(Version.Parse);
    }

    /// <summary>
    /// Installs the version that <see cref="CheckAsync"/> found. It runs from the next start on.
    /// </summary>
    /// <param name="automatic">Nobody asked for it, see <see cref="ShouldInstallByItself"/>.</param>
    /// <returns>False if it didn't work. Then this version stays as it is, and <see cref="Failure"/> says why.</returns>
    public async Task<bool> InstallAsync(bool automatic = false)
    {
        if (State != UpdateState.Available || !CanInstall || _isGameRunning())
            return false;

        _installing = new CancellationTokenSource();
        State = UpdateState.Installing;
        Failure = null;
        try
        {
            await _installer!.InstallAsync(NewVersion!, _package!, automatic, (done, total) => Progress = (done, total), _installing.Token);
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
    /// Stops an installation because the player starts a game. It begins anew later.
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
