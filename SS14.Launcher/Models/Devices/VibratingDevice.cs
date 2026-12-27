// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SS14.Launcher.Models.Devices;

/// <summary>
/// A device that keeps vibrating until somebody tells it to stop. This ends each effect in time, whatever happens to the rest of Gantry's work.
/// </summary>
/// <remarks>Nothing about it is written to a log, see DEVICES.md.</remarks>
public abstract class VibratingDevice : IDevice, IDisposable
{
    // The next part of a longer effect comes shortly before the last one ends, so it needs a moment.
    private static readonly TimeSpan Grace = TimeSpan.FromMilliseconds(150);

    private readonly Timer _end;
    private readonly Lock _lock = new();
    private long _endsAt;
    private bool _wasUsed;

    protected VibratingDevice()
    {
        _end = new Timer(_ => EndInTime());
    }

    public abstract string Id { get; }
    public IReadOnlyCollection<DeviceAction> Actions { get; } = [DeviceAction.Vibrate];
    public bool IsReal => true;
    public abstract bool IsAdult { get; }

    /// <summary>Looks for what is there, and gives back the names. Only for a press on the page.</summary>
    /// <exception cref="DeviceMissingException">There is nothing to talk to.</exception>
    public abstract Task<IReadOnlyList<string>> LookAsync(CancellationToken cancel);

    public async Task RunAsync(DeviceAction action, int strength, TimeSpan length, CancellationToken cancel)
    {
        if (action != DeviceAction.Vibrate)
            throw new NotSupportedException();

        lock (_lock)
        {
            _wasUsed = true;
            _endsAt = Environment.TickCount64 + (long)(length + Grace).TotalMilliseconds;
            _end.Change(length + Grace, Timeout.InfiniteTimeSpan);
        }

        await VibrateAsync(Math.Clamp(strength, 0, 100), length, cancel);
    }

    public Task StopAsync(CancellationToken cancel)
    {
        lock (_lock)
        {
            _end.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

            // Then there is nothing to stop, and nobody has asked us to contact anything.
            if (!_wasUsed)
                return Task.CompletedTask;
        }

        return VibrateAsync(0, TimeSpan.Zero, cancel);
    }

    private async void EndInTime()
    {
        lock (_lock)
        {
            // Another part came while the timer was already on its way.
            if (Environment.TickCount64 < _endsAt)
                return;
        }

        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await VibrateAsync(0, TimeSpan.Zero, limit.Token);
        }
        catch (Exception)
        {
            // It ends by itself then, each device says how.
        }
    }

    /// <param name="strength">From 0 to 100. 0 stops everything that belongs to this device.</param>
    /// <param name="length">How long it is needed. A new call replaces the last one.</param>
    protected abstract Task VibrateAsync(int strength, TimeSpan length, CancellationToken cancel);

    /// <summary>Turns a strength into the steps that a device has. Never above what was asked for.</summary>
    internal static int ToSteps(int strength, int steps) => (int)((long)strength * steps / 100);

    /// <summary>The player switched devices off, so nothing stays connected.</summary>
    public virtual void LetGo()
    {
    }

    public virtual void Dispose() => _end.Dispose();
}

/// <summary>The device, or the program that drives it, isn't there.</summary>
public sealed class DeviceMissingException(string message) : Exception(message);
