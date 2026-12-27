// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Splat;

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

    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(0.25);
    private static readonly TimeSpan LastRetry = TimeSpan.FromSeconds(5);

    /// <summary>A time in which a device did something.</summary>
    private sealed class Span(DateTimeOffset start, DateTimeOffset end)
    {
        public DateTimeOffset Start => start;
        public DateTimeOffset End { get; set; } = end;
    }

    private sealed class Effect
    {
        public required Lane Lane { get; init; }
        public required DeviceAction Action { get; init; }
        public required int Strength { get; set; }
        public required Span Span { get; init; }
        public required bool NeedsGame { get; init; }
        public DateTimeOffset CoveredUntil { get; set; }
        public TimeSpan NextLength { get; set; }
    }

    /// <summary>The orders of one device. Only one is on its way at a time, and a stop goes before everything else.</summary>
    private sealed class Lane(IDevice device)
    {
        public IDevice Device => device;
        public readonly List<Effect> Due = [];
        public bool IsBusy;
        public bool WantsStop;

        /// <summary>The part of an effect that is on its way right now. A stop breaks it off.</summary>
        public CancellationTokenSource? OnItsWay;

        /// <summary>Stops in a row that didn't work. As long as there are any, the device gets nothing but stops.</summary>
        public int FailedStops;
        public DateTimeOffset RetryAt;
    }

    private readonly DeviceSettings _settings;
    private readonly IReadOnlyList<IDevice> _devices;
    private readonly IReadOnlyList<Lane> _lanes;
    private readonly Func<bool> _hasStopKey;
    private readonly Func<DateTimeOffset> _now;
    private readonly Timer? _timer;
    private readonly Timer? _endTimer;

    private readonly Lock _lock = new();
    private readonly List<Effect> _running = [];
    private readonly List<DeviceNote> _notes = [];
    private readonly Dictionary<(string Device, DeviceAction Action), List<Span>> _past = [];
    private DateTimeOffset? _hourUnknownUntil;
    private bool _wasOn;
    private DateTimeOffset? _alive;
    private bool _isStopped;

    /// <param name="hasStopKey">Whether the key that stops everything works right now.</param>
    /// <param name="now">Tests have a clock of their own, and call <see cref="Tick"/> themselves. Null for the real time.</param>
    public DeviceControl(DeviceSettings settings, IReadOnlyList<IDevice> devices, Func<bool> hasStopKey, Func<DateTimeOffset>? now = null)
    {
        _settings = settings;
        _devices = devices;
        _lanes = devices.Select(d => new Lane(d)).ToList();
        _hasStopKey = hasStopKey;
        // Not the clock of the system, which somebody or something can set back.
        var (begin, ticks) = (DateTimeOffset.UtcNow, Stopwatch.GetTimestamp());
        _now = now ?? (() => begin + Stopwatch.GetElapsedTime(ticks));

        // What was used before a restart still counts.
        LoadUsed();
        _wasOn = settings.IsOn;

        // A limit that was changed or a switch counts at once.
        settings.Changed += OnSettingsChanged;

        // Not on the UI thread, which could hang.
        if (now == null)
        {
            _timer = new Timer(_ => Tick(), null, TickTime, TickTime);
            _endTimer = new Timer(_ => Tick());
        }
    }

    private void OnSettingsChanged()
    {
        lock (_lock)
        {
            // Another copy of Gantry can have used something since.
            if (_settings.IsOn && !_wasOn)
                LoadUsed();
            _wasOn = _settings.IsOn;
        }

        Tick();
    }

    private void LoadUsed()
    {
        var now = _now();
        if (_settings.LoadUsed(now) is not { } used)
        {
            _hourUnknownUntil = now + Hour;
            return;
        }

        foreach (var u in used)
        {
            var past = PastOf(u.Device, u.Action);
            if (past.All(p => p.Start != u.Start))
                past.Add(new Span(u.Start, u.End));
        }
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
        var asked = Math.Clamp(e.Strength, 0, 100);
        lock (_lock)
        {
            var now = _now();
            var lane = _lanes.First(l => l.Device == device);
            var limits = _settings.GetLimits(device.Id, action);
            var past = PastOf(device.Id, action);
            past.RemoveAll(p => now - p.End > Hour);
            var left = limits.SecondsPerHour - past.Sum(p => (p.End - p.Start).TotalSeconds);
            var strength = Math.Min(asked, limits.Strength);
            var seconds = Math.Min(limits.Seconds, left);

            var answer = Decide();
            if (answer == DeviceAnswer.Ran)
            {
                var span = new Span(now, now + TimeSpan.FromSeconds(seconds));
                past.Add(span);
                _running.Add(new Effect
                {
                    Lane = lane, Action = action, Strength = strength, Span = span, NeedsGame = e.Cause != EventCause.Test, CoveredUntil = now
                });
                SaveUsed(now);
            }

            Note(new DeviceNote(
                now, e.Kind, device.Id, action, asked, answer == DeviceAnswer.Ran ? strength : 0, answer == DeviceAnswer.Ran ? seconds : 0, answer));

            DeviceAnswer Decide()
            {
                if (!IsSwitchedOn(device))
                    return DeviceAnswer.SwitchedOff;
                if (_isStopped)
                    return DeviceAnswer.Stopped;
                if (device.IsReal && !_settings.IsClaimed)
                    return DeviceAnswer.OtherCopy;
                if (device.IsReal && !_hasStopKey())
                    return DeviceAnswer.NoStopKey;
                if (e.Cause != EventCause.Test && !IsAlive(now))
                    return DeviceAnswer.GameIsGone;
                if (action == DeviceAction.Shock && e.Cause == EventCause.OtherPlayer)
                    return DeviceAnswer.NotFromOthers;
                if (action == DeviceAction.Shock && !_settings.ShocksAllowed)
                    return DeviceAnswer.ShocksAreOff;
                if (lane.FailedStops > 0)
                    return DeviceAnswer.StopFailed;
                if (limits.IsOff || strength <= 0)
                    return DeviceAnswer.LimitIsZero;
                if (past.Count > 0 && now - past.Max(p => p.End) < TimeSpan.FromSeconds(limits.Pause))
                    return DeviceAnswer.Pause;
                return seconds <= 0.05 || now < _hourUnknownUntil ? DeviceAnswer.HourIsUsedUp : DeviceAnswer.Ran;
            }
        }

        Tick();
        Changed?.Invoke();
    }

    private void Note(DeviceNote note)
    {
        _notes.Add(note);
        if (_notes.Count > MaxNotes)
            _notes.RemoveAt(0);
    }

    private List<Span> PastOf(string device, DeviceAction action)
    {
        if (!_past.TryGetValue((device, action), out var past))
            _past[(device, action)] = past = [];
        return past;
    }

    // Only how long, never why.
    private void SaveUsed(DateTimeOffset now)
    {
        // What is in the file now is all that says that the hour counts as used up. After a restart that has to be so again.
        if (now < _hourUnknownUntil)
            return;

        _settings.SaveUsed(
            _past.SelectMany(p => p.Value.Where(s => now - s.End <= Hour).Select(s => new DeviceUse(p.Key.Device, p.Key.Action, s.Start, s.End))).ToList());
    }

    private bool IsSwitchedOn(IDevice device) => _settings.IsOn && (!device.IsAdult || _settings.AdultDevices);

    private bool IsAlive(DateTimeOffset now) => _alive is { } alive && now - alive <= AliveTime;

    // ---- Keeping effects going, and ending them ----

    /// <summary>Gives running effects their next slice, ends them in time, and stops them if the game went silent.</summary>
    internal void Tick()
    {
        var hasEnded = false;
        List<CancellationTokenSource> breakOff = [];
        List<Lane> work;
        lock (_lock)
        {
            var now = _now();

            // The hour that nobody knew about is over, and so is the file.
            if (now >= _hourUnknownUntil && _settings.IsClaimed)
            {
                _hourUnknownUntil = null;
                SaveUsed(now);
            }

            foreach (var effect in _running.ToList())
            {
                KeepToLimits(effect, now);
                if (now < effect.Span.End && (!effect.NeedsGame || IsAlive(now)) && IsStillAllowed(effect))
                    continue;

                hasEnded = true;
                _running.Remove(effect);

                // The part that didn't happen doesn't count for the hour, and the pause begins now.
                if (now < effect.Span.End)
                    effect.Span.End = now;

                // If the same kind goes on because of something else, its next part replaces this one.
                var others = _running.Where(r => r.Lane == effect.Lane).ToList();
                foreach (var other in others)
                {
                    other.CoveredUntil = now;
                }

                if (others.Count == 0 || others.Any(o => o.Action != effect.Action))
                    AskForStop(effect.Lane, breakOff);
            }

            foreach (var effect in _running.Where(e => e.CoveredUntil - now < TickTime))
            {
                effect.NextLength = Min(effect.Span.End - now, Slice);
                effect.CoveredUntil = now + effect.NextLength;
                if (!effect.Lane.Due.Contains(effect))
                    effect.Lane.Due.Add(effect);
            }

            foreach (var lane in _lanes.Where(l => l.FailedStops > 0 && now >= l.RetryAt))
            {
                lane.WantsStop = true;
            }

            if (hasEnded)
                SaveUsed(now);

            // The next look is up to a tenth of a second away, and a limit is a limit.
            if (_running.Count > 0)
                _endTimer?.Change(Max(_running.Min(e => e.Span.End) - now, TimeSpan.FromMilliseconds(1)), Timeout.InfiniteTimeSpan);

            work = _lanes.Where(l => l.WantsStop || l.Due.Count > 0).ToList();
        }

        BreakOff(breakOff);
        foreach (var lane in work)
        {
            _ = WorkAsync(lane);
        }

        if (hasEnded)
            Changed?.Invoke();
    }

    // The player can lower a limit while an effect runs. Raising one is only for the next.
    private void KeepToLimits(Effect effect, DateTimeOffset now)
    {
        var (device, span) = (effect.Lane.Device, effect.Span);
        var limits = _settings.GetLimits(device.Id, effect.Action);
        if (limits.Strength < effect.Strength)
        {
            effect.Strength = limits.Strength;
            effect.CoveredUntil = DateTimeOffset.MinValue;
        }

        var others = PastOf(device.Id, effect.Action).Where(p => p != span).Sum(p => (p.End - p.Start).TotalSeconds);
        var end = span.Start + TimeSpan.FromSeconds(Math.Max(0, Math.Min(limits.Seconds, limits.SecondsPerHour - others)));
        // What was used stays used.
        if (end < span.End)
            span.End = Max(end, now);
    }

    private bool IsStillAllowed(Effect effect)
    {
        var limits = _settings.GetLimits(effect.Lane.Device.Id, effect.Action);
        return IsSwitchedOn(effect.Lane.Device) && !limits.IsOff && effect.Strength > 0
               && (effect.Action != DeviceAction.Shock || _settings.ShocksAllowed)
               && (!effect.Lane.Device.IsReal || _hasStopKey());
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

    private static void AskForStop(Lane lane, List<CancellationTokenSource> breakOff)
    {
        lane.WantsStop = true;
        lane.Due.Clear();
        if (lane.OnItsWay is { } onItsWay)
            breakOff.Add(onItsWay);
    }

    // Not while the lock is held, because whatever waits for it may go on right here.
    private static void BreakOff(List<CancellationTokenSource> orders)
    {
        foreach (var order in orders)
        {
            order.Cancel();
        }
    }

    // ---- The orders of a device, one after another ----

    private async Task WorkAsync(Lane lane)
    {
        while (true)
        {
            Effect? effect = null;
            (int Strength, TimeSpan Length) part = default;
            CancellationTokenSource? onItsWay = null;
            lock (_lock)
            {
                if (lane.IsBusy)
                    return;

                if (lane.WantsStop)
                {
                    lane.WantsStop = false;
                }
                else if (lane.FailedStops == 0 && lane.Due.Count > 0)
                {
                    effect = lane.Due[0];
                    lane.Due.RemoveAt(0);
                    part = (effect.Strength, effect.NextLength);
                    onItsWay = lane.OnItsWay = new CancellationTokenSource();
                }
                else
                {
                    return;
                }

                lane.IsBusy = true;
            }

            var answer = effect == null
                ? await Call(c => lane.Device.StopAsync(c), null, CancellationToken.None).ConfigureAwait(false)
                : await Call(c => lane.Device.RunAsync(effect.Action, part.Strength, part.Length, c), () => ArrivedLate(lane), onItsWay!.Token).ConfigureAwait(false);

            var isNews = false;
            lock (_lock)
            {
                lane.IsBusy = false;
                lane.OnItsWay = null;
                if (effect == null)
                {
                    isNews = lane.FailedStops > 0 != (answer != null);
                    lane.FailedStops = answer == null ? 0 : lane.FailedStops + 1;
                    lane.RetryAt = _now() + Min(FirstRetry * Math.Pow(2, Math.Min(lane.FailedStops, 10)), LastRetry);
                }
                else if (answer != null && !onItsWay!.IsCancellationRequested)
                {
                    // Nobody knows what it does now, so nothing more is sent to it but a stop.
                    var now = _now();
                    foreach (var gone in _running.Where(r => r.Lane == lane).ToList())
                    {
                        _running.Remove(gone);
                        if (now < gone.Span.End)
                            gone.Span.End = now;
                    }

                    Note(new DeviceNote(now, "", lane.Device.Id, effect.Action, 0, 0, 0, answer.Value));
                    lane.WantsStop = true;
                    lane.Due.Clear();
                    isNews = true;
                }
            }

            if (isNews)
                Changed?.Invoke();
        }
    }

    // A driver that didn't listen when its order was broken off. The stop may have been there first.
    private void ArrivedLate(Lane lane)
    {
        lock (_lock)
        {
            if (_running.All(e => e.Lane != lane))
                lane.WantsStop = true;
        }

        _ = WorkAsync(lane);
    }

    /// <param name="late">Called if the order ends after nobody has waited for it any more.</param>
    /// <returns>Null if it worked.</returns>
    private static async Task<DeviceAnswer?> Call(Func<CancellationToken, Task> action, Action? late, CancellationToken breakOff)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(breakOff);
        limit.CancelAfter(DeviceTime);
        Task? order = null;
        try
        {
            order = action(limit.Token);
            await order.WaitAsync(limit.Token).ConfigureAwait(false);
            return null;
        }
        catch (Exception e)
        {
            // If nobody waits for it any more, its end must not show up in the log as an error that nobody looked at.
            var isLate = order is { IsCompleted: false };
            _ = order?.ContinueWith(o =>
            {
                _ = o.Exception;
                if (isLate)
                    late?.Invoke();
            }, TaskScheduler.Default);

            // A driver can throw anything.
            return e is DeviceNotSafeException ? DeviceAnswer.NotSafe : DeviceAnswer.DeviceFailed;
        }
    }

    /// <summary>
    /// Stops every device at once, and keeps everything stopped until <see cref="Resume"/>. For the stop key, and safe to call from any thread.
    /// </summary>
    public void StopAll()
    {
        // Every device, not only those that we think are running.
        End(_ => true, isForGood: true);
        foreach (var lane in _lanes)
        {
            _ = WorkAsync(lane);
        }

        Changed?.Invoke();
    }

    /// <summary>Ends what one device does right now.</summary>
    public void StopDevice(string id)
    {
        End(l => l.Device.Id == id, isForGood: false);
        foreach (var lane in _lanes.Where(l => l.Device.Id == id))
        {
            _ = WorkAsync(lane);
        }

        Changed?.Invoke();
    }

    /// <summary>For every way out of Gantry, also after a crash. It never throws, and does nothing if devices were never opened.</summary>
    public static void StopBeforeExit()
    {
        try
        {
            // On another thread, because a crash can have left anything locked.
            if (Locator.Current.GetService<DeviceControl>() is { } control)
                Task.Run(() => control.StopForClosing(TimeSpan.FromSeconds(2.5))).Wait(TimeSpan.FromSeconds(4));
        }
        catch (Exception)
        {
            // Whatever is broken now, the rest of the way out still has to happen.
        }
    }

    /// <summary>Stops every device and waits until they have heard it, because nobody is left afterwards to do it.</summary>
    /// <returns>False if one of them didn't answer in time.</returns>
    public bool StopForClosing(TimeSpan limit)
    {
        End(_ => true, isForGood: true);
        using var enough = new CancellationTokenSource(limit);

        // Not on the thread that waits here.
        var stops = Task.Run(() => Task.WhenAll(_lanes.Select(l => StopForSureAsync(l, enough.Token))));
        try
        {
            stops.Wait(enough.Token);
            _settings.WaitUntilSaved(TimeSpan.FromSeconds(1));
            return true;
        }
        catch (Exception e) when (e is OperationCanceledException or AggregateException)
        {
            return false;
        }
    }

    private async Task StopForSureAsync(Lane lane, CancellationToken enough)
    {
        while (true)
        {
            await WorkAsync(lane).ConfigureAwait(false);
            lock (_lock)
            {
                if (lane is { IsBusy: false, WantsStop: false, FailedStops: 0 })
                    return;
                if (!lane.IsBusy)
                    lane.WantsStop = true;
            }

            await Task.Delay(20, enough).ConfigureAwait(false);
        }
    }

    private void End(Func<Lane, bool> which, bool isForGood)
    {
        List<CancellationTokenSource> breakOff = [];
        lock (_lock)
        {
            _isStopped |= isForGood;
            var now = _now();
            foreach (var effect in _running.Where(e => which(e.Lane)).ToList())
            {
                _running.Remove(effect);
                if (now < effect.Span.End)
                    effect.Span.End = now;
            }

            foreach (var lane in _lanes.Where(which))
            {
                AskForStop(lane, breakOff);
            }

            SaveUsed(now);
        }

        BreakOff(breakOff);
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
        _settings.Changed -= OnSettingsChanged;
        _timer?.Dispose();
        _endTimer?.Dispose();
        StopAll();
    }
}