// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using SS14.Launcher.Errors;
using SS14.Launcher.Models.Data;
using SS14.Launcher.Models.Lupine;
using SS14.Launcher.Utility;

namespace SS14.Launcher.Models.EngineManager;

public sealed partial class EngineManagerDynamic
{
    // This part of the code picks between our own client builds and the official ones.

    private LupineManifestStore? _lupineManifests;

    // Tests put in a store with a key of their own.
    internal LupineManifestStore LupineManifests
    {
        get => _lupineManifests ??= new LupineManifestStore(
            _http,
            ConfigConstants.LupineBuildsManifest,
            LauncherPaths.PathLupineManifest,
            LupineKey.Load(LauncherPaths.PathLupinePublicKey));
        set => _lupineManifests = value;
    }

    public async Task<ServerEngine> DownloadEngineForServer(
        string engineVersion,
        LupineServer? server,
        Helpers.DownloadProgressCallback? progress = null,
        CancellationToken cancel = default)
    {
        if (server != null && server.Base == engineVersion)
        {
            if (await TryInstallLupineBuild(server, progress, cancel) is { } build)
                return new ServerEngine(build, server.Base);

            Log.Warning("Starting the official client {EngineVersion} instead of {Build} ({ErrorCode})",
                engineVersion, server.Build, ErrorCodes.LupOfficialFallback);
        }

        var official = await DownloadEngineIfNecessary(engineVersion, progress, cancel);
        return new ServerEngine(official.Version, official.Version);
    }

    /// <returns>The name of the installed build, or null if the official client has to be used.</returns>
    private async Task<string?> TryInstallLupineBuild(
        LupineServer server,
        Helpers.DownloadProgressCallback? progress,
        CancellationToken cancel)
    {
#if DEVELOPMENT
        // The override replaces every engine.
        if (_cfg.GetCVar(CVars.EngineOverrideEnabled))
            return null;
#endif

        if (LupineManifests.Key is not { } key || await LupineManifests.GetAsync(server.Build, cancel) is not { } manifest)
            return null;

        if (manifest.Find(server) is not { } build)
        {
            Log.Information("{Build} is missing from the Lupine manifest, withdrawn, or doesn't fit the server", server.Build);
            return null;
        }

        if (!build.IsPatched(await GetUpstreamVersion(server.Base, cancel)))
        {
            Log.Warning("{Build} lacks a security fix that upstream marked for {Base}", build.Name, server.Base);
            return null;
        }

        var rid = RidUtility.FindBestRid(build.Info.Platforms!.Keys);
        if (rid == null)
        {
            Log.Information("There is no {Build} for this platform", build.Name);
            return null;
        }

        var file = build.Info.Platforms[rid];
        var path = Path.Combine(LauncherPaths.DirEngineInstallations, $"{build.Name}.zip");
        var installed = _cfg.EngineInstallations.Lookup(build.Name);

        if (installed.HasValue && installed.Value.Signature == file.Sig && await IsSigned(path))
            return build.Name;

        // An installed build may still start: upstream's list, checked above, covers security fixes.
        if (manifest.Expires <= DateTimeOffset.UtcNow)
        {
            Log.Warning("Not installing {Build}, the Lupine manifest expired on {Expires} ({ErrorCode})",
                build.Name, manifest.Expires, ErrorCodes.LupManifestExpired);
            return null;
        }

        // Outside of the "try", where a no from the player would look like a failed download.
        await DownloadApproval.PassAsync(DownloadKind.Engine, build.Name, _http, file.Url, cancel);

        try
        {
            Log.Information("Installing {Build}...", build.Name);
            Helpers.EnsureDirectoryExists(LauncherPaths.DirEngineInstallations);

            // Only a file that passed the check gets the name the launcher looks for.
            var temp = path + ".new";
            try
            {
                await using (var stream = File.Create(temp, 4096, FileOptions.Asynchronous))
                {
                    await _http.DownloadToStream(file.Url, stream, progress, cancel);
                }

                if (!await IsSigned(temp))
                    throw new LauncherException($"{build.Name} has a wrong signature", ErrorCodes.LupBuildSignature);

                File.Move(temp, path, overwrite: true);
            }
            finally
            {
                File.Delete(temp);
            }
        }
        catch (Exception e) when (!cancel.IsCancellationRequested)
        {
            Log.Error(e, "Unable to install {Build} ({ErrorCode})", build.Name, ErrorClassifier.Classify(e, ErrorCodes.NetHttp));
            return null;
        }

        _cfg.AddEngineInstallation(new InstalledEngineVersion(build.Name, file.Sig));
        _cfg.CommitConfig();
        return build.Name;

        async Task<bool> IsSigned(string zip)
        {
            return File.Exists(zip) && LupineKey.Verify(key, await File.ReadAllBytesAsync(zip, cancel), file.Sig);
        }
    }

    private async Task<UpstreamVersion?> GetUpstreamVersion(string version, CancellationToken cancel)
    {
        if (await GetVersionInfo(version, followRedirects: false, cancel) is not { } own
            || await GetVersionInfo(version, followRedirects: true, cancel) is not { } current)
        {
            return null;
        }

        var replaced = current.Version != version;
        return new UpstreamVersion(own.Info.Insecure || replaced, replaced && !current.Info.Insecure ? current.Version : null);
    }

    /// <summary>
    /// The content database only knows the official version a server names, so our builds are kept as long as their base is in use.
    /// </summary>
    private static bool IsLupineBuildInUse(string installed, (string Name, string Version)[] used)
    {
        return LupineServer.TryGetBase(installed, out var baseVersion) && used.Contains(("Robust", baseVersion));
    }
}

/// <param name="Version">The installed engine to start.</param>
/// <param name="UpstreamVersion">The upstream version it is made from, which engine modules are picked by.</param>
public sealed record ServerEngine(string Version, string UpstreamVersion);
