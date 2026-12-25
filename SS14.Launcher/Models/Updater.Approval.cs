// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using SS14.Launcher.Models.ContentManagement;

namespace SS14.Launcher.Models;

// Asking before a download, for joins that no press of the player started.
public sealed partial class Updater
{
    /// <summary>
    /// Looks at what the update would download, without downloading it, and asks the player. Before the update begins, because that keeps the
    /// content database locked.
    /// </summary>
    private async Task AskBeforeDownloading(ServerBuildInformation buildInfo, DownloadApproval approval, CancellationToken cancel)
    {
        Status = UpdateStatus.CheckingClientUpdate;
        await approval.PlanAsync(
        [
            () => Task.Run(() => PlanContent(buildInfo, cancel), CancellationToken.None),
            () => _engineManager.DownloadEngineForServer(buildInfo.EngineVersion, buildInfo.Lupine, null, cancel)
        ], cancel);
    }

    private async Task PlanContent(ServerBuildInformation buildInfo, CancellationToken cancel)
    {
        // ReSharper disable once UseAwaitUsing
        using var con = ContentManager.GetSqliteConnection();
        if (CheckExisting(con, buildInfo) != null)
            return;

        // The list of files is small and says how many are new. It isn't a part of the game.
        if (HasManifest(buildInfo))
        {
            var manifest = await ManifestFetchContentManifest(buildInfo, cancel);
            var count = ManifestCalculateFilesToDownload(manifest, con, new Stopwatch()).Count;
            if (count > 0)
                await DownloadApproval.PassAsync(DownloadKind.Game, buildInfo.Version, _http, null, cancel, count);
        }
        else if (buildInfo.DownloadUrl != null)
        {
            await DownloadApproval.PassAsync(DownloadKind.Game, buildInfo.Version, _http, buildInfo.DownloadUrl, cancel);
        }
    }

    private static bool HasManifest(ServerBuildInformation buildInfo)
    {
        return !string.IsNullOrEmpty(buildInfo.ManifestUrl)
               && !string.IsNullOrEmpty(buildInfo.ManifestDownloadUrl)
               && !string.IsNullOrEmpty(buildInfo.ManifestHash);
    }
}
