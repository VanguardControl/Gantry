// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SS14.Launcher.Models.Devices;

/// <summary>
/// A device that keeps vibrating until somebody tells it to stop. <see cref="DeviceControl"/> stops it in time. If that stop stays out or doesn't
/// work, a timer in here tries it until it does.
/// </summary>
/// <remarks>Nothing about it is written to a log, see DEVICES.md.</remarks>
public abstract class VibratingDevice : IDevice, IDisposable
{
    /// <summary>How long after its time an effect is ended from here, if nobody else has done it.</summary>
    internal static readonly TimeSpan Grace = TimeSpan.FromMilliseconds(150);

    private static readonly TimeSpan RetryTime = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan StopTime = TimeSpan.FromSeconds(2);

    private readonly Timer _end;
    private readonly Lock _lock = new();

    // One order at a time, whoever gives it.
    private readonly SemaphoreSlim _order = new(1);

    // When it has to be over, in the milliseconds of the system. Null if it is known to stand still.
    private long? _endsAt;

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
    /// <exception cref="DeviceNotSafeException">There is something, but it can't be used safely.</exception>
    /// <remarks>Never on the thread of the page, like every order, because that one can hang or wait for a stop itself.</remarks>
    public Task<IReadOnlyList<string>> LookAsync(CancellationToken cancel) => Task.Run(() => FindAsync(cancel), cancel);

    /// <summary>What <see cref="LookAsync"/> does, on another thread than the page.</summary>
    protected abstract Task<IReadOnlyList<string>> FindAsync(CancellationToken cancel);

    public async Task RunAsync(DeviceAction action, int strength, TimeSpan length, CancellationToken cancel)
    {
        if (action != DeviceAction.Vibrate)
            throw new NotSupportedException();

        await _order.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            cancel.ThrowIfCancellationRequested();
            lock (_lock)
            {
                _endsAt = Environment.TickCount64 + (long)(length + Grace).TotalMilliseconds;
                Arm(length + Grace);
            }

            // Whoever asks may be the thread of the page. If a driver went on there, a page that hangs would keep every stop waiting.
            await Task.Run(() => VibrateAsync(Math.Clamp(strength, 0, 100), length, cancel), CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _order.Release();
        }
    }

    public async Task StopAsync(CancellationToken cancel)
    {
        await _order.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            await StopNowAsync(cancel).ConfigureAwait(false);
        }
        finally
        {
            _order.Release();
        }
    }

    private async Task StopNowAsync(CancellationToken cancel)
    {
        lock (_lock)
        {
            // Then there is nothing to stop, and nobody has asked us to contact anything.
            if (_endsAt == null)
                return;
        }

        // The timer stays as it is until this has worked.
        await Task.Run(() => VibrateAsync(0, TimeSpan.Zero, cancel), CancellationToken.None).ConfigureAwait(false);
        lock (_lock)
        {
            _endsAt = null;
            Arm(Timeout.InfiniteTimeSpan);
        }
    }

    private async void EndInTime()
    {
        try
        {
            using var limit = new CancellationTokenSource(StopTime);
            await _order.WaitAsync(limit.Token).ConfigureAwait(false);
            try
            {
                lock (_lock)
                {
                    // Another part came while the timer was already on its way.
                    if (_endsAt is not { } end || Environment.TickCount64 < end)
                        return;
                }

                await StopNowAsync(limit.Token).ConfigureAwait(false);
            }
            finally
            {
                _order.Release();
            }
        }
        catch (Exception)
        {
            lock (_lock)
            {
                Arm(RetryTime);
            }
        }
    }

    private void Arm(TimeSpan time)
    {
        try
        {
            _end.Change(time, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // Gantry closes.
        }
    }

    /// <summary>One order. Always on another thread than the page, and never two at once.</summary>
    /// <param name="strength">From 0 to 100. 0 stops everything that belongs to this device, and has to fail if that isn't certain.</param>
    /// <param name="length">How long it is needed. A new call replaces the last one.</param>
    protected abstract Task VibrateAsync(int strength, TimeSpan length, CancellationToken cancel);

    /// <summary>Turns a strength into the steps that a device has. Never above what was asked for.</summary>
    internal static int ToSteps(int strength, int steps) => (int)((long)strength * steps / 100);

    /// <summary>The player switched devices off or changed an address, so nothing stays connected.</summary>
    public virtual void LetGo()
    {
    }

    public virtual void Dispose() => _end.Dispose();
}

/// <summary>The device, or the program that drives it, isn't there.</summary>
public sealed class DeviceMissingException(string message) : Exception(message);

/// <summary>It would answer, but nobody could be sure that it stops.</summary>
public sealed class DeviceNotSafeException(string message) : Exception(message);
