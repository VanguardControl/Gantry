// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SS14.Launcher.Models.Devices;

/// <summary>
/// The only way to a device. It keeps to the player's limits and stops everything as soon as something is wrong. See DEVICES.md for the rules.
/// </summary>
/// <remarks>Nothing in here is written to a log. That somebody uses such a device is nobody's business.</remarks>
public sealed class DeviceControl : IDisposable
{
    /// <summary>For this long the game may be silent.</summary>
    internal static readonly TimeSpan AliveTime = TimeSpan.FromSeconds(1);

    /// <summary>How much of an effect a device gets at once.</summary>
    internal static readonly TimeSpan Slice = TimeSpan.FromSeconds(0.5);

    private static readonly TimeSpan TickTime = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);
    private static readonly TimeSpan DeviceTime = TimeSpan.FromSeconds(2);
    private const int MaxNotes = 100;

    private sealed class Effect
    {
        public required IDevice Device { get; init; }
        public required DeviceAction Action { get; init; }
        public required int Strength { get; set; }
        public required DateTimeOffset End { get; init; }
        public required bool NeedsGame { get; init; }
        public DateTimeOffset CoveredUntil { get; set; }
    }

    private readonly DeviceSettings _settings;
    private readonly IReadOnlyList<IDevice> _devices;
    private readonly Func<bool> _hasStopKey;
    private readonly Func<DateTimeOffset> _now;
    private readonly Timer? _timer;

    private readonly Lock _lock = new();
    private readonly List<Effect> _running = [];
    private readonly List<DeviceNote> _notes = [];
    private readonly Dictionary<(string, DeviceAction), List<(DateTimeOffset Start, DateTimeOffset End)>> _past = [];
    private DateTimeOffset? _alive;
    private bool _isStopped;

    /// <param name="hasStopKey">Whether the key that stops everything works right now.</param>
    /// <param name="now">Tests have a clock of their own, and call <see cref="Tick"/> themselves. Null for the real time.</param>
    public DeviceControl(DeviceSettings settings, IReadOnlyList<IDevice> devices, Func<bool> hasStopKey, Func<DateTimeOffset>? now = null)
    {
        _settings = settings;
        _devices = devices;
        _hasStopKey = hasStopKey;
        // Not the clock of the system, which somebody or something can set back.
        var (begin, ticks) = (DateTimeOffset.UtcNow, Stopwatch.GetTimestamp());
        _now = now ?? (() => begin + Stopwatch.GetElapsedTime(ticks));

        // Not on the UI thread, which could hang.
        if (now == null)
            _timer = new Timer(_ => Tick(), null, TickTime, TickTime);
    }

    /// <summary>Something changed that the page shows. From any thread.</summary>
    public event Action? Changed;

    /// <summary>Whether everything was stopped, and waits for the player to switch it on again.</summary>
    public bool IsStopped
    {
        get
        {
            lock (_lock)
            {
                return _isStopped;
            }
        }
    }

    public bool IsAnythingRunning
    {
        get
        {
            lock (_lock)
            {
                return _running.Count > 0;
            }
        }
    }

    /// <summary>What happened last, the newest first. Only in memory, so it is gone when Gantry closes.</summary>
    public IReadOnlyList<DeviceNote> Notes
    {
        get
        {
            lock (_lock)
            {
                return _notes.AsEnumerable().Reverse().ToList();
            }
        }
    }

    // ---- From the game ----

    /// <summary>The game says that it runs and is connected.</summary>
    public void NoteAlive()
    {
        lock (_lock)
        {
            _alive = _now();
        }
    }

    /// <summary>The game ended or lost the connection.</summary>
    public void NoteGone()
    {
        lock (_lock)
        {
            _alive = null;
        }

        Tick();
    }

    public void Handle(GameEvent e)
    {
        foreach (var connection in _settings.Connections.Where(c => c.Kind == e.Kind))
        {
            if (_devices.FirstOrDefault(d => d.Id == connection.Device) is { } device && device.Actions.Contains(connection.Action))
                Start(e, device, connection.Action);
        }
    }

    /// <summary>What the player tries on the page. The limits hold for that too.</summary>
    public void Try(string device, DeviceAction action, int strength)
    {
        if (_devices.FirstOrDefault(d => d.Id == device) is { } found)
            Start(new GameEvent("try", strength, EventCause.Test), found, action);
    }

    private void Start(GameEvent e, IDevice device, DeviceAction action)
    {
        Effect? effect = null;
        var asked = Math.Clamp(e.Strength, 0, 100);
        lock (_lock)
        {
            var now = _now();
            var limits = _settings.GetLimits(device.Id, action);
            var past = _past.GetValueOrDefault((device.Id, action)) ?? [];
            past.RemoveAll(p => now - p.End > Hour);
            var left = limits.SecondsPerHour - past.Sum(p => (p.End - p.Start).TotalSeconds);
            var strength = Math.Min(asked, limits.Strength);
            var seconds = Math.Min(limits.Seconds, left);

            var answer = Decide();
            if (answer == DeviceAnswer.Ran)
            {
                effect = new Effect
                {
                    Device = device, Action = action, Strength = strength, End = now + TimeSpan.FromSeconds(seconds),
                    NeedsGame = e.Cause != EventCause.Test, CoveredUntil = now
                };
                _running.Add(effect);
                past.Add((now, effect.End));
                _past[(device.Id, action)] = past;
            }

            Note(answer, answer == DeviceAnswer.Ran ? strength : 0, answer == DeviceAnswer.Ran ? seconds : 0);

            DeviceAnswer Decide()
            {
                if (!IsSwitchedOn(device))
                    return DeviceAnswer.SwitchedOff;
                if (_isStopped)
                    return DeviceAnswer.Stopped;
                if (device.IsReal && !_hasStopKey())
                    return DeviceAnswer.NoStopKey;
                if (e.Cause != EventCause.Test && !IsAlive(now))
                    return DeviceAnswer.GameIsGone;
                if (action == DeviceAction.Shock && e.Cause == EventCause.OtherPlayer)
                    return DeviceAnswer.NotFromOthers;
                if (action == DeviceAction.Shock && !_settings.ShocksAllowed)
                    return DeviceAnswer.ShocksAreOff;
                if (limits.IsOff || strength <= 0)
                    return DeviceAnswer.LimitIsZero;
                if (past.Count > 0 && now - past.Max(p => p.End) < TimeSpan.FromSeconds(limits.Pause))
                    return DeviceAnswer.Pause;
                return seconds <= 0.05 ? DeviceAnswer.HourIsUsedUp : DeviceAnswer.Ran;
            }

            void Note(DeviceAnswer a, int s, double time)
            {
                _notes.Add(new DeviceNote(now, e.Kind, device.Id, action, asked, s, time, a));
                if (_notes.Count > MaxNotes)
                    _notes.RemoveAt(0);
            }
        }

        if (effect != null)
            Tick();
        Changed?.Invoke();
    }

    private bool IsSwitchedOn(IDevice device) => _settings.IsOn && (!device.IsAdult || _settings.AdultDevices);

    private bool IsAlive(DateTimeOffset now) => _alive is { } alive && now - alive <= AliveTime;

    // ---- Keeping effects going, and ending them ----

    /// <summary>Gives running effects their next slice, and stops them if the game went silent.</summary>
    internal void Tick()
    {
        List<(Effect Effect, TimeSpan Length)> next = [];
        List<IDevice> stop = [];
        lock (_lock)
        {
            var now = _now();
            foreach (var effect in _running.ToList())
            {
                if (now >= effect.End)
                {
                    _running.Remove(effect);
                }
                else if ((effect.NeedsGame && !IsAlive(now)) || !IsStillAllowed(effect))
                {
                    _running.Remove(effect);
                    GiveBack(effect, now);
                    stop.Add(effect.Device);
                }
                else if (effect.CoveredUntil - now < TickTime)
                {
                    var length = Min(effect.End - now, Slice);
                    effect.CoveredUntil = now + length;
                    next.Add((effect, length));
                }
            }
        }

        foreach (var device in stop.Distinct())
        {
            _ = Call(device, c => device.StopAsync(c));
        }

        foreach (var (effect, length) in next)
        {
            _ = Run(effect, length);
        }

        if (stop.Count > 0)
            Changed?.Invoke();
    }

    // The player can change something while an effect runs. Then the lower limit counts at once.
    private bool IsStillAllowed(Effect effect)
    {
        var limits = _settings.GetLimits(effect.Device.Id, effect.Action);
        effect.Strength = Math.Min(effect.Strength, limits.Strength);
        return IsSwitchedOn(effect.Device) && !limits.IsOff && effect.Strength > 0
               && (effect.Action != DeviceAction.Shock || _settings.ShocksAllowed)
               && (!effect.Device.IsReal || _hasStopKey());
    }

    private bool IsRunning(Effect effect)
    {
        lock (_lock)
        {
            return _running.Contains(effect);
        }
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    // The part that didn't happen doesn't count for the hour, and the pause begins now.
    private void GiveBack(Effect effect, DateTimeOffset now)
    {
        var past = _past[(effect.Device.Id, effect.Action)];
        var index = past.FindLastIndex(p => p.End == effect.End);
        if (index >= 0)
            past[index] = (past[index].Start, now);
    }

    private async Task Run(Effect effect, TimeSpan length)
    {
        if (!IsRunning(effect))
            return;

        if (await Call(effect.Device, c => effect.Device.RunAsync(effect.Action, effect.Strength, length, c)))
        {
            // Stopped while the order was on its way, so the stop may have arrived first.
            if (!IsRunning(effect))
                await Call(effect.Device, c => effect.Device.StopAsync(c));
            return;
        }

        // Nobody knows what it does now, so nothing more is sent to it but a stop.
        lock (_lock)
        {
            _running.RemoveAll(r => r.Device == effect.Device);
            _notes.Add(new DeviceNote(_now(), "", effect.Device.Id, effect.Action, 0, 0, 0, DeviceAnswer.DeviceFailed));
        }

        await Call(effect.Device, c => effect.Device.StopAsync(c));
        Changed?.Invoke();
    }

    private static async Task<bool> Call(IDevice device, Func<CancellationToken, Task> action)
    {
        using var limit = new CancellationTokenSource(DeviceTime);
        try
        {
            await action(limit.Token).WaitAsync(limit.Token);
            return true;
        }
        catch (Exception)
        {
            // A driver can throw anything.
            return false;
        }
    }

    /// <summary>
    /// Stops every device at once, and keeps everything stopped until <see cref="Resume"/>. For the stop key, and safe to call from any thread.
    /// </summary>
    public void StopAll()
    {
        ForgetAll();

        // Every device, not only those that we think are running.
        foreach (var device in _devices)
        {
            _ = Call(device, c => device.StopAsync(c));
        }

        Changed?.Invoke();
    }

    /// <summary>Stops every device and waits until they have heard it, because nobody is left afterwards to do it.</summary>
    /// <returns>False if one of them didn't answer in time.</returns>
    public bool StopForClosing(TimeSpan limit)
    {
        ForgetAll();

        // Not on the thread that waits here.
        return Task.WhenAll(_devices.Select(device => Task.Run(() => Call(device, c => device.StopAsync(c))))).Wait(limit);
    }

    private void ForgetAll()
    {
        lock (_lock)
        {
            _isStopped = true;
            var now = _now();
            foreach (var effect in _running)
            {
                GiveBack(effect, now);
            }

            _running.Clear();
        }
    }

    /// <summary>Only for a press on the page.</summary>
    public void Resume()
    {
        lock (_lock)
        {
            _isStopped = false;
        }

        Changed?.Invoke();
    }

    public void Dispose()
    {
        _timer?.Dispose();
        StopAll();
    }
}
