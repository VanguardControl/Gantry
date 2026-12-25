// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using SS14.Launcher.Errors;

namespace SS14.Launcher.Updates;

/// <summary>
/// Downloads a version, checks it and makes it the one for the next start. Until the last step nothing changes for the player.
/// </summary>
public sealed class PackageInstaller(LauncherVersions versions, HttpClient http, LauncherPlatform platform)
{
    // Stop when nothing arrives for this long. A slow connection may take as long as it needs.
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Tests replace this. Null if the space is unknown.</summary>
    internal Func<string, long?> GetFreeSpace { get; set; } = FreeSpaceOf;

    /// <summary>How long to wait for the lock. The clean-up after the start has it too, in this Gantry or another one.</summary>
    internal TimeSpan LockTimeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <param name="version">The version to install.</param>
    /// <param name="package">Its package for this platform.</param>
    /// <param name="automatic">Nobody asked for it. That is noted, unless only the download failed.</param>
    /// <param name="progress">Gets the bytes so far and in total.</param>
    /// <param name="cancel">Cancellation token.</param>
    /// <exception cref="LauncherException">Something is wrong with the package, or another Gantry is at work.</exception>
    /// <exception cref="IOException">The files can't be written.</exception>
    /// <exception cref="HttpRequestException">The download failed.</exception>
    public async Task InstallAsync(
        string version,
        LauncherPackage package,
        bool automatic = false,
        Action<long, long>? progress = null,
        CancellationToken cancel = default)
    {
        var root = versions.Folder.Root;

        // Fails with the real reason if we can't write there. A lock that fails later then means another Gantry.
        Directory.CreateDirectory(root);
        var probe = Path.Combine(root, $".new-{Guid.NewGuid():N}");
        await File.WriteAllBytesAsync(probe, [], cancel);
        File.Delete(probe);

        using var held = await WaitForLockAsync(cancel)
                         ?? throw new LauncherException("Another Gantry is changing versions", ErrorCodes.UpgBusy);

        versions.CleanLocked();

        if (GetFreeSpace(root) is { } free && free < package.Size + package.Unpacked)
            throw new LauncherException($"The update needs {package.Size + package.Unpacked} bytes, {free} are free", ErrorCodes.IoDiskFull);

        var folder = versions.UnfinishedPath(version);
        var zip = folder + ".zip";
        try
        {
            await DownloadAsync(package, zip, progress, cancel);

            await Task.Run(() =>
            {
                using var stream = File.OpenRead(zip);
                PackageUnpacker.Unpack(stream, folder, package.Unpacked);
            }, cancel);

            CheckVersion(folder, version);
            cancel.ThrowIfCancellationRequested();

            versions.Activate(version);
            if (automatic)
                versions.SetAutomatic(version);
        }
        catch (LauncherException e) when (automatic && (e.Code == ErrorCodes.UpgPackageDamaged || e.Code == ErrorCodes.UpgPackageUnusable))
        {
            // The next try would download the same again.
            versions.SetAutomatic(version);
            throw;
        }
        finally
        {
            Remove(zip, folder);
        }
    }

    private async Task<IDisposable?> WaitForLockAsync(CancellationToken cancel)
    {
        var start = Stopwatch.GetTimestamp();
        while (true)
        {
            if (versions.TryLock() is { } held)
                return held;

            if (Stopwatch.GetElapsedTime(start) >= LockTimeout)
                return null;

            await Task.Delay(200, cancel);
        }
    }

    private async Task DownloadAsync(LauncherPackage package, string path, Action<long, long>? progress, CancellationToken cancel)
    {
        Log.Information("Downloading {Url}", package.Url);

        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        stall.CancelAfter(StallTimeout);
        try
        {
            using var response = await http.GetAsync(package.Url, HttpCompletionOption.ResponseHeadersRead, stall.Token);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is { } announced && announced != package.Size)
                throw Damaged($"{announced} bytes instead of {package.Size}");

            await using var source = await response.Content.ReadAsStreamAsync(stall.Token);
            await using var file = new FileStream(path, FileMode.Create, FileAccess.Write);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            var buffer = new byte[81920];
            var total = 0L;
            int read;
            while ((read = await source.ReadAsync(buffer, stall.Token)) > 0)
            {
                stall.CancelAfter(StallTimeout);
                total += read;
                if (total > package.Size)
                    throw Damaged($"more than {package.Size} bytes");

                hash.AppendData(buffer, 0, read);
                await file.WriteAsync(buffer.AsMemory(0, read), cancel);
                progress?.Invoke(total, package.Size);
            }

            if (total != package.Size)
                throw Damaged($"{total} bytes instead of {package.Size}");

            if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(package.Sha256, StringComparison.OrdinalIgnoreCase))
                throw Damaged("another checksum");
        }
        catch (OperationCanceledException e) when (!cancel.IsCancellationRequested)
        {
            throw new LauncherException("The download stalled", ErrorCodes.NetDownloadInterrupted, e);
        }
    }

    private void CheckVersion(string folder, string version)
    {
        var file = Path.Combine(folder, "version");
        if (!File.Exists(file) || File.ReadAllText(file).Trim() != version || !File.Exists(Path.Combine(folder, platform.Program)))
            throw new LauncherException($"The package doesn't contain version {version} for {platform.Name}", ErrorCodes.UpgPackageUnusable);
    }

    private static LauncherException Damaged(string difference)
    {
        return new LauncherException($"The downloaded package has {difference}", ErrorCodes.UpgPackageDamaged);
    }

    private static void Remove(string zip, string folder)
    {
        try
        {
            File.Delete(zip);
            // Gone after a success, because it was renamed.
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The next start tries again.
            Log.Warning(e, "Unable to remove the unfinished update");
        }
    }

    private static long? FreeSpaceOf(string path)
    {
        try
        {
            return new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(path)! : path).AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
