// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using NSec.Cryptography;
using Serilog;
using SS14.Launcher.Errors;

namespace SS14.Launcher.Updates;

/// <summary>
/// Fetches the signed file and the rings, and keeps the last good signed file on disk.
/// </summary>
public sealed class LauncherInfoStore
{
    private const int MaxInfoSize = 1024 * 1024;
    private static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(10);

    private readonly HttpClient _http;
    private readonly string _infoUrl;
    private readonly string _ringsUrl;
    private readonly string _path;
    private readonly PublicKey? _key;

    private LauncherInfo? _known;

    /// <param name="http">Sends the requests.</param>
    /// <param name="infoUrl">The signed file.</param>
    /// <param name="ringsUrl">The unsigned file with the rings.</param>
    /// <param name="path">Where to keep the signed file. All versions share it.</param>
    /// <param name="key">Null switches everything off.</param>
    public LauncherInfoStore(HttpClient http, string infoUrl, string ringsUrl, string path, PublicKey? key)
    {
        _http = http;
        _infoUrl = infoUrl;
        _ringsUrl = ringsUrl;
        _path = path;
        _key = key;
        _known = key == null ? null : ReadStored(key);
    }

    public bool IsEnabled => _key != null;

    /// <summary>
    /// The minimum version from the newest signed file we ever saw, also if it has expired. Null if there was none.
    /// </summary>
    public string? Minimum => _known?.Minimum;

    /// <summary>
    /// Gets both files anew. Only a result without a failure may lead to an installation.
    /// </summary>
    public async Task<FetchedInfo> FetchAsync(CancellationToken cancel = default)
    {
        if (_key == null)
            return new FetchedInfo(null, null, null);

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(FetchTimeout);

            var ringsTask = DownloadAsync(_http, _ringsUrl, UpdateRings.MaxSize, timeout.Token);
            byte[] file;
            try
            {
                file = await DownloadAsync(_http, _infoUrl, MaxInfoSize, timeout.Token);
            }
            catch
            {
                // Nobody waits for it any more.
                _ = ringsTask.ContinueWith(t => t.Exception, TaskScheduler.Default);
                throw;
            }

            // The minimum version counts from here on, whatever is wrong with the rings.
            var infoProblem = Take(file, _key);

            var rings = UpdateRings.Parse(await ringsTask);
            if (infoProblem != null)
                return Fail(infoProblem.Value);

            return rings == null
                ? Fail(ErrorCodes.UpgRingsInvalid)
                : new FetchedInfo(_known, rings, null);
        }
        catch (Exception e) when (!cancel.IsCancellationRequested)
        {
            var code = e is OperationCanceledException ? ErrorCodes.NetTimeout : ErrorClassifier.Classify(e, ErrorCodes.NetHttp);
            Log.Warning(e, "Unable to check for a new version of Gantry ({ErrorCode})", code);
            return new FetchedInfo(null, null, code);
        }
    }

    private static FetchedInfo Fail(ErrorCode code)
    {
        Log.Warning("The information about new versions of Gantry can't be used ({ErrorCode})", code);
        return new FetchedInfo(null, null, code);
    }

    private ErrorCode? Take(byte[] file, PublicKey key)
    {
        var fetched = LauncherInfo.Parse(file, key);

        if (_known != null && fetched.Serial < _known.Serial)
            return ErrorCodes.UpgInfoOld;

        _known = fetched;
        WriteStored(file);

        return fetched.Expires <= DateTimeOffset.UtcNow ? ErrorCodes.UpgInfoExpired : null;
    }

    /// <summary>Downloads a small file and gives up as soon as it is larger than it may be.</summary>
    private static async Task<byte[]> DownloadAsync(HttpClient http, string url, int maxSize, CancellationToken cancel)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancel);
        var buffer = new byte[maxSize + 1];
        var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancel);
        if (length > maxSize)
            throw new LauncherException($"{url} is larger than {maxSize} bytes", ErrorCodes.UpgInfoInvalid);

        return buffer[..length];
    }

    private LauncherInfo? ReadStored(PublicKey key)
    {
        try
        {
            return File.Exists(_path) ? LauncherInfo.Parse(File.ReadAllBytes(_path), key) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or LauncherException)
        {
            Log.Warning(e, "The stored launcher information can't be used");
            return null;
        }
    }

    private void WriteStored(byte[] file)
    {
        try
        {
            var temp = _path + ".new";
            File.WriteAllBytes(temp, file);
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning(e, "Unable to store the launcher information");
        }
    }
}

/// <param name="Info">Null if there is a failure, or if updates are switched off.</param>
/// <param name="Failure">Why nothing may be installed now.</param>
public sealed record FetchedInfo(LauncherInfo? Info, UpdateRings? Rings, ErrorCode? Failure);
