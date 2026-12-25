// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using NSec.Cryptography;
using Serilog;
using SS14.Launcher.Errors;
using SS14.Launcher.Utility;

namespace SS14.Launcher.Models.Lupine;

/// <summary>
/// Fetches our build manifest and keeps the last good one on disk, so installed builds still start while our server is down
/// and an older manifest can't be slipped in.
/// </summary>
public sealed class LupineManifestStore(HttpClient http, UrlFallbackSet url, string path, PublicKey? key)
{
    // Falling back to the official client is better than a long wait.
    private static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(10);

    private LupineManifest? _manifest;
    private long _validUntil;

    /// <summary>Null if no key exists yet.</summary>
    public PublicKey? Key => key;

    /// <summary>
    /// The newest manifest we can get, or null if there is none we may use.
    /// </summary>
    /// <param name="build">A build that should be listed. If it isn't, a cached manifest is fetched again.</param>
    /// <param name="cancel">Cancellation token.</param>
    public async Task<LupineManifest?> GetAsync(string build, CancellationToken cancel = default)
    {
        if (key == null)
            return null;

        _manifest ??= ReadStored(key);

        if (_manifest?.Lists(build) == true && Environment.TickCount64 < _validUntil)
            return _manifest;

        await FetchAsync(key, cancel);
        return _manifest;
    }

    private async Task FetchAsync(PublicKey publicKey, CancellationToken cancel)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(FetchTimeout);

            var file = await url.GetByteArrayAsync(http, timeout.Token);
            var fetched = LupineManifest.Parse(file, publicKey);

            if (_manifest != null && fetched.Serial < _manifest.Serial)
            {
                Log.Error("Ignoring a Lupine manifest with serial {Serial}, we already had {KnownSerial} ({ErrorCode})",
                    fetched.Serial, _manifest.Serial, ErrorCodes.LupManifestOld);
                return;
            }

            _manifest = fetched;
            _validUntil = Environment.TickCount64 + (long)ConfigConstants.RobustManifestCacheTime.TotalMilliseconds;
            WriteStored(file);
        }
        catch (Exception e) when (!cancel.IsCancellationRequested)
        {
            Log.Warning(e, "Unable to get a new Lupine manifest ({ErrorCode})", ErrorClassifier.Classify(e, ErrorCodes.NetHttp));
        }
    }

    private LupineManifest? ReadStored(PublicKey publicKey)
    {
        try
        {
            return File.Exists(path) ? LupineManifest.Parse(File.ReadAllBytes(path), publicKey) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or LauncherException)
        {
            Log.Warning(e, "The stored Lupine manifest can't be used");
            return null;
        }
    }

    private void WriteStored(byte[] file)
    {
        try
        {
            var temp = path + ".new";
            File.WriteAllBytes(temp, file);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning(e, "Unable to store the Lupine manifest");
        }
    }
}
