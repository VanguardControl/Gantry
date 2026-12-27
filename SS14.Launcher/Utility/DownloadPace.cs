// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SS14.Launcher.Errors;

namespace SS14.Launcher.Utility;

/// <summary>
/// Reads the downloads of the game and the engine: notices when nothing comes any more, and keeps to the player's speed limit.
/// </summary>
public static class DownloadPace
{
    /// <summary>After this long without a single byte, the connection counts as broken.</summary>
    internal static TimeSpan StallTime { get; set; } = TimeSpan.FromSeconds(60);

    private const int SlicesPerSecond = 10;

    private static readonly Lock Lock = new();
    private static long _limit;
    private static long _busyUntil;

    /// <summary>In bytes per second, for all downloads together. 0 for no limit.</summary>
    public static long Limit
    {
        get => Interlocked.Read(ref _limit);
        set => Interlocked.Exchange(ref _limit, Math.Max(0, value));
    }

    public static async ValueTask<int> ReadAsync(Stream source, Memory<byte> buffer, CancellationToken cancel)
    {
        var limit = Limit;
        if (limit > 0 && buffer.Length > limit / SlicesPerSecond)
            buffer = buffer[..(int)Math.Max(1, limit / SlicesPerSecond)];

        int read;
        using (var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel))
        {
            stall.CancelAfter(StallTime);
            try
            {
                read = await source.ReadAsync(buffer, stall.Token);
            }
            catch (OperationCanceledException e) when (!cancel.IsCancellationRequested)
            {
                throw new LauncherException("Nothing came any more", ErrorCodes.NetDownloadInterrupted, e);
            }
            catch (Exception e) when (e is IOException or HttpRequestException)
            {
                // From here it can only be the connection. Later nobody could tell it from a problem with the disk.
                throw new LauncherException("The connection broke off", ErrorCodes.NetDownloadInterrupted, e);
            }
        }

        if (limit > 0 && read > 0)
            await Task.Delay(Book(read, limit), cancel);

        return read;
    }

    // Every read takes its time after the ones before it.
    private static TimeSpan Book(int bytes, long limit)
    {
        lock (Lock)
        {
            var now = Stopwatch.GetTimestamp();
            _busyUntil = Math.Max(_busyUntil, now) + (long)((double)bytes / limit * Stopwatch.Frequency);
            return Stopwatch.GetElapsedTime(now, _busyUntil);
        }
    }
}
