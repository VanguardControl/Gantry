// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using SS14.Launcher.Models.Devices;

namespace SS14.Launcher.Tests;

/// <summary>The rules of DEVICES.md, one by one, with a clock of its own.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public sealed class DeviceTests : IDisposable
{
    private static readonly DeviceLimits Wide = new(60, 10, 2, 600);

    private readonly string _folder = Directory.CreateTempSubdirectory("gantry-devices-").FullName;
    private readonly FakeDevice _device = new();
    private readonly DeviceSettings _settings;
    private readonly DeviceControl _control;
    private DateTimeOffset _now = new(2026, 12, 27, 18, 0, 0, TimeSpan.Zero);
    private bool _hasStopKey = true;

    private sealed class FakeDevice : IDevice
    {
        public string Id => "fake";
        public IReadOnlyCollection<DeviceAction> Actions { get; } = Enum.GetValues<DeviceAction>();
        public bool IsReal { get; set; } = true;
        public bool IsBroken;
        public TaskCompletionSource? OnItsWay;
        public readonly List<(DeviceAction Action, int Strength, double Seconds)> Runs = [];
        public int Stops;
        public int BrokenStops;
        public readonly List<string> Orders = [];
        private int _busy;

        public Task RunAsync(DeviceAction action, int strength, TimeSpan length, CancellationToken cancel)
        {
            if (IsBroken)
                throw new InvalidOperationException("Unplugged");
            Runs.Add((action, strength, length.TotalSeconds));
            Orders.Add($"{action} {strength}");
            return OnItsWay == null ? Task.CompletedTask : Take(OnItsWay.Task);
        }

        public Task StopAsync(CancellationToken cancel)
        {
            Stops++;
            Orders.Add("stop");
            return BrokenStops-- > 0 ? Task.FromException(new InvalidOperationException("Unplugged")) : Task.CompletedTask;
        }

        /// <summary>The most orders that were on their way at once.</summary>
        public int MostAtOnce;

        private async Task Take(Task task)
        {
            MostAtOnce = Math.Max(MostAtOnce, Interlocked.Increment(ref _busy));
            await task;
            Interlocked.Decrement(ref _busy);
        }
    }

    public DeviceTests()
    {
        _settings = new DeviceSettings(Path.Combine(_folder, "devices.json"));
        _settings.Load();
        _control = new DeviceControl(_settings, [_device], () => _hasStopKey, () => _now);
    }

    public void Dispose()
    {
        _control.Dispose();
        _settings.IsOn = false;
        _settings.WaitUntilSaved(TimeSpan.FromSeconds(5));
        Directory.Delete(_folder, true);
    }

    /// <summary>Everything switched on, as a player would do it on the page.</summary>
    private void SwitchOn()
    {
        _settings.IsOn = true;
        _settings.AllowShocks(true);
        foreach (var action in Enum.GetValues<DeviceAction>())
        {
            _settings.SetLimits("fake", action, Wide);
            _settings.Connect(new DeviceConnection($"hit-{action}", "fake", action), true);
        }

        _control.NoteAlive();
    }

    private DeviceAnswer Send(DeviceAction action = DeviceAction.Vibrate, int strength = 100, EventCause cause = EventCause.OwnCharacter)
    {
        _control.Handle(new GameEvent($"hit-{action}", strength, cause));
        return _control.Notes[0].Answer;
    }

    /// <summary>Lets time pass in small steps, as the timer does. The game says that it is alive, or doesn't.</summary>
    private void Pass(double seconds, bool isAlive = true)
    {
        for (var i = 0; i < seconds * 10; i++)
        {
            _now += TimeSpan.FromSeconds(0.1);
            if (isAlive)
                _control.NoteAlive();
            _control.Tick();
        }
    }

    // ---- Off at first ----

    [Test]
    public void EverythingIsOffAtFirst()
    {
        Assert.That(_settings.IsOn, Is.False);
        Assert.That(_settings.ShocksAllowed, Is.False);
        Assert.That(_settings.Connections, Is.Empty);
        Assert.That(_settings.GetLimits("fake", DeviceAction.Vibrate).IsOff, Is.True);

        _control.NoteAlive();
        _control.Handle(new GameEvent("hit", 100, EventCause.OwnCharacter));
        Assert.That(_control.Notes, Is.Empty, "Nothing is connected");

        _settings.Connect(new DeviceConnection("hit-Vibrate", "fake", DeviceAction.Vibrate), true);
        Assert.That(Send(), Is.EqualTo(DeviceAnswer.SwitchedOff));
        _settings.IsOn = true;
        Assert.That(Send(), Is.EqualTo(DeviceAnswer.LimitIsZero));
        Assert.That(_device.Runs, Is.Empty);
    }

    [Test]
    public void ItIsOffAgainAfterARestartAndTheRestStays()
    {
        SwitchOn();
        var again = new DeviceSettings(Path.Combine(_folder, "devices.json"));
        again.Load();
        Assert.That(again.IsOn, Is.False);
        Assert.That(again.ShocksAllowed, Is.True);
        Assert.That(again.GetLimits("fake", DeviceAction.Vibrate), Is.EqualTo(Wide));
        Assert.That(again.Connections, Has.Count.EqualTo(3));
    }

    [Test]
    public void TheStopKeyIsRemembered()
    {
        Assert.That(_settings.StopKey, Is.EqualTo(StopKeyChoice.Pause));
        _settings.SetStopKey(StopKeyChoice.ScrollLock);
        _settings.Load();
        Assert.That(_settings.StopKey, Is.EqualTo(StopKeyChoice.ScrollLock));

        File.WriteAllText(Path.Combine(_folder, "devices.json"), """{ "StopKey": 65 }""");
        _settings.Load();
        Assert.That(_settings.StopKey, Is.EqualTo(StopKeyChoice.Pause), "The letter A would be a bad one");
    }

    [TestCase("")]
    [TestCase("null")]
    [TestCase("{ \"Limits\": 5 }")]
    [TestCase("not json")]
    public void ADamagedFileMeansOff(string text)
    {
        SwitchOn();
        File.WriteAllText(Path.Combine(_folder, "devices.json"), text);
        _settings.Load();
        Assert.That(_settings.ShocksAllowed, Is.False);
        Assert.That(_settings.Connections, Is.Empty);
        Assert.That(_settings.GetLimits("fake", DeviceAction.Vibrate).IsOff, Is.True);
    }

    // ---- Limits ----

    [Test]
    public void TheLimitsCutEverythingDown()
    {
        SwitchOn();
        Assert.That(Send(strength: 100), Is.EqualTo(DeviceAnswer.Ran));
        Assert.That(_control.Notes[0], Has.Property("Strength").EqualTo(60).And.Property("Seconds").EqualTo(10).And.Property("Asked").EqualTo(100));
        Pass(15);
        Assert.That(_device.Runs.Max(r => r.Strength), Is.EqualTo(60));
        Assert.That(_device.Runs.Sum(r => r.Seconds), Is.InRange(9.5, 12), "The slices overlap a little, so that there is no gap");

        // Less than the limit stays as it is.
        _device.Runs.Clear();
        Send(strength: 20);
        Assert.That(_device.Runs[0].Strength, Is.EqualTo(20));
        Pass(20);
        Assert.That(Send(strength: int.MaxValue), Is.EqualTo(DeviceAnswer.Ran));
        Assert.That(_device.Runs.Max(r => r.Strength), Is.EqualTo(60));
        Pass(20);
        Assert.That(Send(strength: -5), Is.EqualTo(DeviceAnswer.LimitIsZero));
    }

    [Test]
    public void ThereIsAPauseBetweenTwo()
    {
        SwitchOn();
        Send();
        Assert.That(Send(), Is.EqualTo(DeviceAnswer.Pause), "While it runs");
        Pass(10.5);
        Assert.That(Send(), Is.EqualTo(DeviceAnswer.Pause), "It ended half a second ago");
        Pass(2);
        Assert.That(Send(), Is.EqualTo(DeviceAnswer.Ran));
    }

    [Test]
    public void TheTimePerHourIsKept()
    {
        SwitchOn();
        _settings.SetLimits("fake", DeviceAction.Vibrate, Wide with { SecondsPerHour = 25 });
        for (var i = 0; i < 3; i++)
        {
            Assert.That(Send(), Is.EqualTo(DeviceAnswer.Ran));
            Pass(15);
        }

        Assert.That(_control.Notes[0].Seconds, Is.EqualTo(5).Within(0.01), "Only the rest");
        Assert.That(Send(), Is.EqualTo(DeviceAnswer.HourIsUsedUp));
        Assert.That(Send(DeviceAction.Beep), Is.EqualTo(DeviceAnswer.Ran), "Each kind has its own");
        _now += TimeSpan.FromHours(1.1);
        _control.NoteAlive();
        Assert.That(Send(), Is.EqualTo(DeviceAnswer.Ran));
    }

    [Test]
    public void NumbersOutOfRangeAreBroughtBack()
    {
        _settings.SetLimits("fake", DeviceAction.Shock, new DeviceLimits(900, 900, 0, double.PositiveInfinity));
        var limits = _settings.GetLimits("fake", DeviceAction.Shock);
        Assert.That(limits, Is.EqualTo(new DeviceLimits(100, DeviceLimits.LongestShock, DeviceLimits.ShortestPause, 0)));

        // Also if somebody writes them into the file.
        File.WriteAllText(Path.Combine(_folder, "devices.json"), """{ "Limits": { "fake/Shock": { "Strength": 500, "Seconds": 60, "Pause": -1, "SecondsPerHour": 99999 } } }""");
        _settings.Load();
        Assert.That(_settings.GetLimits("fake", DeviceAction.Shock), Is.EqualTo(new DeviceLimits(100, 1, 0.5, 3600)));
    }

    // ---- Shocks ----

    [Test]
    public void AnotherPlayerNeverCausesAShock()
    {
        SwitchOn();
        Assert.That(Send(DeviceAction.Shock, cause: EventCause.OtherPlayer), Is.EqualTo(DeviceAnswer.NotFromOthers));
        Assert.That(Send(DeviceAction.Vibrate, cause: EventCause.OtherPlayer), Is.EqualTo(DeviceAnswer.Ran));
        Assert.That(_device.Runs.Select(r => r.Action), Has.None.EqualTo(DeviceAction.Shock));
    }

    [Test]
    public void ShocksNeedTheirOwnSwitchAndStayShort()
    {
        SwitchOn();
        _settings.AllowShocks(false);
        Assert.That(Send(DeviceAction.Shock), Is.EqualTo(DeviceAnswer.ShocksAreOff));
        _settings.AllowShocks(true);
        Assert.That(Send(DeviceAction.Shock), Is.EqualTo(DeviceAnswer.Ran));
        Assert.That(_control.Notes[0].Seconds, Is.EqualTo(1), "Ten seconds were set");
        Pass(5);
        Assert.That(_device.Runs.Max(r => r.Seconds), Is.LessThanOrEqualTo(0.5));
        Assert.That(_device.Runs.Sum(r => r.Seconds), Is.LessThanOrEqualTo(1.3));
    }

    // ---- What the game sends ----

    [Test]
    public void AMessageCannotChangeALimit()
    {
        SwitchOn();
        var before = File.ReadAllText(Path.Combine(_folder, "devices.json"));
        foreach (var line in new[]
                 {
                     """{ "event": "hit-Vibrate", "strength": 100, "cause": "self", "limits": { "strength": 100 }, "max_strength": 100, "seconds": 3600 }""",
                     """{ "limits": { "fake/Vibrate": { "Strength": 100 } } }""",
                     """{ "ShocksAllowed": true, "IsOn": true, "resume": true }"""
                 })
        {
            DeviceMessage.Handle(line, _control);
        }

        Assert.That(File.ReadAllText(Path.Combine(_folder, "devices.json")), Is.EqualTo(before));
        Assert.That(_device.Runs.Max(r => r.Strength), Is.EqualTo(60));
        Assert.That(_control.Notes[0].Seconds, Is.EqualTo(10));

        // Whoever adds a way to the settings has to think of this test.
        Assert.That(typeof(DeviceControl).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .SelectMany(m => m.GetParameters()).Select(p => p.ParameterType),
            Has.None.EqualTo(typeof(DeviceLimits)).And.None.EqualTo(typeof(DeviceSettings)));
    }

    [TestCase("""{ "event": "hit-Shock", "strength": 50 }""", DeviceAnswer.NotFromOthers)]
    [TestCase("""{ "event": "hit-Shock", "strength": 50, "cause": "other" }""", DeviceAnswer.NotFromOthers)]
    [TestCase("""{ "event": "hit-Shock", "strength": 50, "cause": ["self"] }""", DeviceAnswer.NotFromOthers)]
    [TestCase("""{ "event": "hit-Shock", "strength": 50, "cause": "self" }""", DeviceAnswer.Ran)]
    public void OnlyAClearCauseCounts(string line, DeviceAnswer expected)
    {
        SwitchOn();
        Assert.That(DeviceMessage.Handle(line, _control), Is.True);
        Assert.That(_control.Notes[0].Answer, Is.EqualTo(expected));
    }

    [TestCase("")]
    [TestCase("[]")]
    [TestCase("null")]
    [TestCase("{ \"event\": 5, \"strength\": 5 }")]
    [TestCase("{ \"event\": \"hit-Vibrate\" }")]
    [TestCase("{ \"event\": \"hit-Vibrate\", \"strength\": \"100\" }")]
    [TestCase("{ \"event\": \"hit-Vibrate\", \"strength\": 1e99 }")]
    [TestCase("{ \"alive\": \"yes\" }")]
    [TestCase("not json")]
    public void NonsenseIsIgnored(string line)
    {
        SwitchOn();
        Assert.That(DeviceMessage.Handle(line, _control), Is.False);
        Assert.That(DeviceMessage.Handle(new string(' ', 2000) + "{ \"alive\": true }", _control), Is.False);
        Assert.That(_device.Runs, Is.Empty);
    }

    // ---- Every way to stop ----

    [Test]
    public void TheStopKeyStopsEverythingUntilThePlayerSwitchesItOnAgain()
    {
        SwitchOn();
        Send();
        _control.StopAll();
        Assert.That(_device.Stops, Is.EqualTo(1));
        Assert.That(_control.IsAnythingRunning, Is.False);
        var runs = _device.Runs.Count;
        Pass(20);
        Assert.That(_device.Runs, Has.Count.EqualTo(runs), "Nothing goes on");
        Assert.That(Send(), Is.EqualTo(DeviceAnswer.Stopped));
        DeviceMessage.Handle("""{ "alive": true }""", _control);
        Assert.That(_control.IsStopped, Is.True, "The game can't switch it on");

        _control.Resume();
        Assert.That(Send(), Is.EqualTo(DeviceAnswer.Ran));
    }

    [Test]
    public void ItStopsWhenTheGameFreezesOrCrashes()
    {
        SwitchOn();
        Send();
        Pass(2);
        Assert.That(_device.Stops, Is.Zero);

        Pass(1.2, isAlive: false);
        Assert.That(_device.Stops, Is.EqualTo(1));
        Assert.That(_control.IsAnythingRunning, Is.False);
        Assert.That(Send(), Is.EqualTo(DeviceAnswer.GameIsGone));

        // The game goes on, but not the effect from before.
        var runs = _device.Runs.Count;
        Pass(5);
        Assert.That(_device.Runs, Has.Count.EqualTo(runs));
        Assert.That(Send(), Is.EqualTo(DeviceAnswer.Ran));
    }

    [Test]
    public void ItStopsAtOnceWhenTheConnectionIsLost()
    {
        SwitchOn();
        Send();
        Assert.That(DeviceMessage.Handle("""{ "gone": true }""", _control), Is.True);
        Assert.That(_device.Stops, Is.EqualTo(1));
        Assert.That(_control.IsAnythingRunning, Is.False);
        Assert.That(Send(), Is.EqualTo(DeviceAnswer.GameIsGone));
    }

    /// <summary>If Gantry itself dies, nobody can stop anything. So the device never knows of more than half a second.</summary>
    [Test]
    public void ADeviceNeverGetsMoreThanASlice()
    {
        SwitchOn();
        Send();
        Assert.That(_device.Runs, Has.Count.EqualTo(1));
        Pass(12);
        Assert.That(_device.Runs.Max(r => r.Seconds), Is.LessThanOrEqualTo(0.5));
    }

    [Test]
    public void ItStopsWhenGantryCloses()
    {
        SwitchOn();
        Send();
        _control.Dispose();
        Assert.That(_device.Stops, Is.EqualTo(1));
        Assert.That(Send(), Is.EqualTo(DeviceAnswer.Stopped));
    }

    [Test]
    public void ABrokenDeviceIsStoppedAndLeftAlone()
    {
        SwitchOn();
        _device.IsBroken = true;
        Send();
        Assert.That(_control.Notes[0].Answer, Is.EqualTo(DeviceAnswer.DeviceFailed));
        Assert.That(_device.Stops, Is.EqualTo(1));
        Assert.That(_control.IsAnythingRunning, Is.False);
    }

    [Test]
    public void AStopThatDoesntWorkIsTriedAgainUntilItDoes()
    {
        SwitchOn();
        Send();
        _device.BrokenStops = 5;
        _control.StopAll();
        _control.Resume();
        _control.NoteAlive();
        _control.Try("fake", DeviceAction.Vibrate, 100);
        Assert.That(_control.Notes[0].Answer, Is.EqualTo(DeviceAnswer.StopFailed), "Nothing new before that");
        Pass(20);
        Assert.That(_device.Stops, Is.EqualTo(6));
        Pass(20);
        Assert.That(_device.Stops, Is.EqualTo(6), "It worked");
        _control.Try("fake", DeviceAction.Vibrate, 100);
        Assert.That(_control.Notes[0].Answer, Is.EqualTo(DeviceAnswer.Ran));
    }

    [Test]
    public void ALowerTimeEndsWhatIsRunningAtOnce()
    {
        SwitchOn();
        Send();
        Pass(3);
        _settings.SetLimits("fake", DeviceAction.Vibrate, Wide with { Seconds = 4 });
        Assert.That(_control.IsAnythingRunning, Is.True);
        _settings.SetLimits("fake", DeviceAction.Vibrate, Wide with { Seconds = 2 });
        Assert.That((_control.IsAnythingRunning, _device.Stops), Is.EqualTo((false, 1)), "Without waiting for the next look");
    }

    [Test]
    public void ALowerTimePerHourEndsWhatIsRunningAtOnce()
    {
        SwitchOn();
        Send();
        Pass(13);
        Send();
        Pass(3);
        Assert.That(_control.IsAnythingRunning, Is.True);
        _device.Stops = 0;
        _settings.SetLimits("fake", DeviceAction.Vibrate, Wide with { SecondsPerHour = 12 });
        Assert.That((_control.IsAnythingRunning, _device.Stops), Is.EqualTo((false, 1)), "10 s of the first and 3 s of the second");
    }

    [Test]
    public void ALowerStrengthCountsAtOnce()
    {
        SwitchOn();
        Send();
        _device.Runs.Clear();
        _settings.SetLimits("fake", DeviceAction.Vibrate, Wide with { Strength = 10 });
        Assert.That(_device.Runs.Single().Strength, Is.EqualTo(10));
    }

    [Test]
    public void AnEffectIsStoppedWhenItsTimeIsOver()
    {
        SwitchOn();
        _settings.SetLimits("fake", DeviceAction.Vibrate, new DeviceLimits(60, 0.3, 0.5, 600));
        Send();
        Pass(0.3);
        Assert.That(_device.Orders, Is.EqualTo(new[] { "Vibrate 60", "stop" }));

        // The stop of the old one is there before the new one begins.
        Pass(1);
        Send();
        Assert.That(_device.Orders, Is.EqualTo(new[] { "Vibrate 60", "stop", "Vibrate 60" }));
    }

    /// <summary>With the real timers. With only the usual look every tenth of a second, half of these would be 0.05 s late or more.</summary>
    [Test]
    public async Task AnEffectDoesntRunPastItsLimit()
    {
        _settings.IsOn = true;
        var late = new List<double>();
        for (var i = 0; i < 9; i++)
        {
            var length = 0.51 + i * 0.012;
            _settings.SetLimits("fake", DeviceAction.Vibrate, new DeviceLimits(60, length, 0.5, 600));
            _device.Stops = 0;
            using var control = new DeviceControl(_settings, [_device], () => true, null);
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            control.Try("fake", DeviceAction.Vibrate, 100);
            Assert.That(control.Notes[0].Answer, Is.EqualTo(DeviceAnswer.Ran));
            while (Volatile.Read(ref _device.Stops) == 0 && System.Diagnostics.Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(5))
            {
                await Task.Delay(1);
            }

            late.Add(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalSeconds - length);
            control.Dispose();
            _settings.WaitUntilSaved(TimeSpan.FromSeconds(5));
            await Task.Delay(600);
        }

        // The one in the middle, because a busy PC can be late now and then.
        Assert.That(late, Is.All.GreaterThan(-0.02));
        Assert.That(late.Order().ElementAt(4), Is.LessThan(0.035), string.Join(", ", late));
    }

    [Test]
    public async Task AnAbandonedOrderSaysNothingInTheLog()
    {
        var secret = Guid.NewGuid().ToString();
        var unobserved = 0;
        EventHandler<UnobservedTaskExceptionEventArgs> note = (_, e) => unobserved += e.Exception.ToString().Contains(secret) ? 1 : 0;
        TaskScheduler.UnobservedTaskException += note;
        try
        {
            await Abandon();
            for (var i = 0; i < 5; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                await Task.Delay(50);
            }

            Assert.That(unobserved, Is.Zero);
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= note;
        }

        async Task Abandon()
        {
            SwitchOn();
            var order = _device.OnItsWay = new TaskCompletionSource();
            Send();
            _control.StopAll();
            for (var i = 0; i < 100 && _device.Stops < 1; i++)
            {
                await Task.Delay(20);
            }

            // Now nobody waits for it any more, and it fails.
            _device.OnItsWay = null;
            order.SetException(new InvalidOperationException(secret));
            _ = order.Task.Exception;
        }
    }
    [Test]
    public async Task OnlyOneOrderIsOnItsWay()
    {
        SwitchOn();
        _device.OnItsWay = new TaskCompletionSource();
        Send();
        Pass(1.5);
        Assert.That(_device.Runs, Has.Count.EqualTo(1), "The next part waits for this one");
        _device.OnItsWay.SetResult();
        for (var i = 0; i < 100 && _device.Runs.Count < 2; i++)
        {
            await Task.Delay(20);
        }

        Assert.That(_device.MostAtOnce, Is.EqualTo(1));
    }

    [Test]
    public void OnlyWhatIsAskedForIsStopped()
    {
        SwitchOn();
        Send();
        _control.StopDevice("another");
        Assert.That(_control.IsAnythingRunning, Is.True);
        _control.StopDevice("fake");
        Assert.That((_control.IsAnythingRunning, _device.Stops, _control.IsStopped), Is.EqualTo((false, 1, false)));
    }

    // ---- After a restart ----

    private DeviceControl Restart()
    {
        _control.Dispose();
        _settings.WaitUntilSaved(TimeSpan.FromSeconds(5));
        return new DeviceControl(_settings, [_device], () => true, () => _now);
    }

    [Test]
    public void TheHourGoesOnAfterARestart()
    {
        SwitchOn();
        _settings.SetLimits("fake", DeviceAction.Vibrate, new DeviceLimits(60, 10, 0.5, 12));
        Send();
        Pass(10);
        using var control = Restart();
        var text = File.ReadAllText(Path.Combine(_folder, "devices.json.used"));
        Assert.That(text, Does.Contain("Vibrate").And.Not.Contain("hit"), "How long, but not why");

        _now += TimeSpan.FromMinutes(30);
        control.Try("fake", DeviceAction.Vibrate, 100);
        Assert.That(control.Notes[0].Seconds, Is.EqualTo(2).Within(0.2));
        _now += TimeSpan.FromMinutes(61);
        control.Try("fake", DeviceAction.Vibrate, 100);
        Assert.That(control.Notes[0].Seconds, Is.EqualTo(10).Within(0.01));
    }

    [Test]
    public void AfterADamagedFileTheHourIsUsedUp()
    {
        SwitchOn();
        File.WriteAllText(Path.Combine(_folder, "devices.json.used"), "nonsense");
        using var control = new DeviceControl(_settings, [_device], () => true, () => _now);
        control.Try("fake", DeviceAction.Vibrate, 100);
        Assert.That(control.Notes[0].Answer, Is.EqualTo(DeviceAnswer.HourIsUsedUp));
        _now += TimeSpan.FromMinutes(61);
        control.Try("fake", DeviceAction.Vibrate, 100);
        Assert.That(control.Notes[0].Answer, Is.EqualTo(DeviceAnswer.Ran));
    }

    private string Used => Path.Combine(_folder, "devices.json.used");

    private static string Use(DateTimeOffset start, DateTimeOffset end)
        => $$"""[ { "Device": "fake", "Action": "Vibrate", "Start": "{{start:O}}", "End": "{{end:O}}" } ]""";

    /// <summary>A restart must not turn a file that nobody can read into one that says that nothing was used.</summary>
    [Test]
    public void AFileThatCantBeReadStaysUntilItsHourIsOver()
    {
        SwitchOn();
        File.WriteAllText(Used, "nonsense");
        for (var i = 0; i < 2; i++)
        {
            using var control = new DeviceControl(_settings, [_device], () => true, () => _now);
            control.Try("fake", DeviceAction.Vibrate, 100);
            Assert.That(control.Notes[0].Answer, Is.EqualTo(DeviceAnswer.HourIsUsedUp));
            control.StopAll();
            _settings.WaitUntilSaved(TimeSpan.FromSeconds(5));
            Assert.That(File.ReadAllText(Used), Is.EqualTo("nonsense"));
        }

        using var last = new DeviceControl(_settings, [_device], () => true, () => _now);
        _now += TimeSpan.FromMinutes(61);
        last.Tick();
        _settings.WaitUntilSaved(TimeSpan.FromSeconds(5));
        Assert.That(File.Exists(Used), Is.False, "Then nothing was used in the last hour");
    }

    [Test]
    public void TheLastChangeIsReadAlsoWhileItIsWritten()
    {
        SwitchOn();
        for (var i = 1; i <= 50; i++)
        {
            _settings.SaveUsed(Enumerable.Range(0, i).Select(n => new DeviceUse("fake", DeviceAction.Vibrate, _now.AddMinutes(-n - 1), _now.AddMinutes(-n))).ToList());
            Assert.That(_settings.LoadUsed(_now), Has.Count.EqualTo(i));
        }
    }

    [Test]
    public void AFileThatIsLockedStaysTheSame()
    {
        SwitchOn();
        var text = Use(_now.AddMinutes(-10), _now.AddMinutes(-9));
        File.WriteAllText(Used, text);
        using (new FileStream(Used, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            using var control = new DeviceControl(_settings, [_device], () => true, () => _now);
            control.Try("fake", DeviceAction.Vibrate, 100);
            Assert.That(control.Notes[0].Answer, Is.EqualTo(DeviceAnswer.HourIsUsedUp));
        }

        _settings.WaitUntilSaved(TimeSpan.FromSeconds(5));
        Assert.That(File.ReadAllText(Used), Is.EqualTo(text));
    }

    [TestCase(-600, -540, true)]
    [TestCase(-5, 55, true, Description = "Written when it began, and Gantry was gone before its end")]
    [TestCase(-5, 90, false, Description = "The clock was ahead")]
    [TestCase(86400, 86410, false)]
    [TestCase(-500, -560, false, Description = "It would give time back")]
    public void OnlyWhatCanBeRightIsBelieved(int start, int end, bool isRight)
    {
        File.WriteAllText(Used, Use(_now.AddSeconds(start), _now.AddSeconds(end)));
        Assert.That(_settings.LoadUsed(_now), isRight ? Has.Count.EqualTo(1) : Is.Null);
    }

    [Test]
    public void AClockThatWasAheadOnlyBlocksForAnHour()
    {
        SwitchOn();
        File.WriteAllText(Used, Use(_now.AddYears(1), _now.AddYears(1).AddSeconds(5)));
        using var control = new DeviceControl(_settings, [_device], () => true, () => _now);
        control.Try("fake", DeviceAction.Vibrate, 100);
        Assert.That(control.Notes[0].Answer, Is.EqualTo(DeviceAnswer.HourIsUsedUp));
        _now += TimeSpan.FromMinutes(61);
        control.Try("fake", DeviceAction.Vibrate, 100);
        Assert.That(control.Notes[0].Answer, Is.EqualTo(DeviceAnswer.Ran));
    }

    // ---- Two copies of Gantry ----

    [Test]
    public void OnlyOneCopyUsesRealDevices()
    {
        SwitchOn();
        _settings.SetLimits("fake", DeviceAction.Vibrate, new DeviceLimits(60, 10, 0.5, 12));
        Send();
        Pass(10);

        var other = new DeviceSettings(Path.Combine(_folder, "devices.json"));
        other.Load();
        using var control = new DeviceControl(other, [_device], () => true, () => _now);
        other.IsOn = true;
        Assert.That((_settings.IsClaimed, other.IsClaimed), Is.EqualTo((true, false)));
        control.Try("fake", DeviceAction.Vibrate, 100);
        Assert.That(control.Notes[0].Answer, Is.EqualTo(DeviceAnswer.OtherCopy));
        _device.IsReal = false;
        _now += TimeSpan.FromSeconds(1);
        control.Try("fake", DeviceAction.Vibrate, 100);
        Assert.That(control.Notes[0].Answer, Is.EqualTo(DeviceAnswer.Ran), "The test device hurts nobody");
        control.StopAll();
        control.Resume();
        _device.IsReal = true;
        other.IsOn = false;

        // When the first one is done, the other gets the devices and what is left of the hour.
        _settings.IsOn = false;
        _settings.WaitUntilSaved(TimeSpan.FromSeconds(5));
        _now += TimeSpan.FromMinutes(1);
        other.IsOn = true;
        Assert.That(other.IsClaimed, Is.True);
        control.Try("fake", DeviceAction.Vibrate, 100);
        Assert.That(control.Notes[0].Answer, Is.EqualTo(DeviceAnswer.Ran));
        Assert.That(control.Notes[0].Seconds, Is.LessThan(2.3));
        control.StopAll();
        other.IsOn = false;
        other.WaitUntilSaved(TimeSpan.FromSeconds(5));
        Assert.That(File.Exists(Path.Combine(_folder, "devices.json.lock")), Is.False, "Nothing is left of it");
    }

    [Test]
    public void AFailedSaveIsNoticedAndTheChangeStillCounts()
    {
        // The place of the new file is taken by a folder.
        Directory.CreateDirectory(Path.Combine(_folder, "devices.json.new"));
        _settings.SetStopKey(StopKeyChoice.F9);
        Assert.That((_settings.IsUnsaved, _settings.StopKey), Is.EqualTo((true, StopKeyChoice.F9)));
        Directory.Delete(Path.Combine(_folder, "devices.json.new"));
        _settings.SetStopKey(StopKeyChoice.F10);
        Assert.That(_settings.IsUnsaved, Is.False);
    }

    // ---- The way out ----

    [Test]
    public void EveryWayOutStopsTheDevicesFirst()
    {
        var program = File.ReadAllText(Path.Combine(Source(), "..", "..", "Program.cs"));
        var app = File.ReadAllText(Path.Combine(Source(), "..", "..", "App.xaml.cs"));
        const string stop = "DeviceControl.StopBeforeExit();";
        Assert.That(program, Does.Match(@"UnhandledException \+= \(_, e\) =>\s*\{\s*" + System.Text.RegularExpressions.Regex.Escape(stop)));
        Assert.That(app, Does.Match(@"givingUp = true;\s*" + System.Text.RegularExpressions.Regex.Escape(stop)));
        Assert.That(app, Does.Match(@"void OnExit\([^)]*\)\s*\{\s*(//[^\n]*\s*)?" + System.Text.RegularExpressions.Regex.Escape(stop)));
    }

    [Test]
    public void ClosingTriesAStopAgain()
    {
        SwitchOn();
        Send();
        _device.BrokenStops = 2;
        Assert.That(_control.StopForClosing(TimeSpan.FromSeconds(5)), Is.True);
        Assert.That(_device.Stops, Is.EqualTo(3));

        _device.BrokenStops = int.MaxValue;
        Assert.That(_control.StopForClosing(TimeSpan.FromSeconds(0.2)), Is.False);
    }

    // ---- The stop key ----

    [Test]
    public void TheStopKeyWorksWhateverElseIsHeld()
    {
        const uint ctrl = 2, cancel = 3;
        foreach (var key in Enum.GetValues<StopKeyChoice>())
        {
            var all = StopKey.GetCombinations(key);
            Assert.That(all, Is.Unique);
            Assert.That(all.Where(c => c.Key == (uint)key).Select(c => c.Modifiers), Is.EquivalentTo(Enumerable.Range(0, 8)), "Alt, Ctrl and Shift");

            var breaks = all.Where(c => c.Key == cancel).ToList();
            Assert.That(breaks, Has.Count.EqualTo(key is StopKeyChoice.Pause or StopKeyChoice.ScrollLock ? 4 : 0));
            Assert.That(breaks.All(c => (c.Modifiers & ctrl) != 0), Is.True);
        }
    }

    [Test]
    [Platform(Include = "Win")]
    public void AStopKeyIsFreeAgainAtOnce()
    {
        using (var first = new StopKey(() => { }, StopKeyChoice.F10))
        {
            if (!first.Works)
                Assert.Ignore("Something on this PC already has that key");
        }

        for (var i = 0; i < 30; i++)
        {
            using var next = new StopKey(() => { }, StopKeyChoice.F10);
            Assert.That(next.Works, Is.True, $"Change {i}");
        }
    }

    [Test]
    [NonParallelizable]
    [Platform(Include = "Win")]
    public void AStopKeyThatIsHalfTakenDoesntCount()
    {
        using var first = new StopKey(() => { }, StopKeyChoice.ScrollLock);
        if (!first.Works)
            Assert.Ignore("Something on this PC already has a part of that key");
        using (var second = new StopKey(() => { }, StopKeyChoice.ScrollLock))
        {
            Assert.That(second.Works, Is.False);
        }

        // Pause shares the combinations with Ctrl.
        using var half = new StopKey(() => { });
        Assert.That(half.Works, Is.False);
    }

    [Test]
    public void AChangeOnThePageCountsForWhatIsRunning()
    {
        SwitchOn();
        Send();
        _settings.SetLimits("fake", DeviceAction.Vibrate, Wide with { Strength = 10 });
        _device.Runs.Clear();
        Pass(2);
        Assert.That(_device.Runs.Select(r => r.Strength), Is.Not.Empty.And.All.EqualTo(10));

        // Raising it again is only for the next one.
        _settings.SetLimits("fake", DeviceAction.Vibrate, Wide);
        _device.Runs.Clear();
        Pass(2);
        Assert.That(_device.Runs.Select(r => r.Strength), Is.Not.Empty.And.All.EqualTo(10));

        _settings.IsOn = false;
        Pass(0.1);
        Assert.That((_control.IsAnythingRunning, _device.Stops), Is.EqualTo((false, 1)));
    }

    [Test]
    public void ItStopsWhenTheStopKeyIsLost()
    {
        SwitchOn();
        Send();
        _hasStopKey = false;
        Pass(0.1);
        Assert.That((_control.IsAnythingRunning, _device.Stops), Is.EqualTo((false, 1)));
    }

    /// <summary>A slice that is on its way when everything is stopped must not outlive the stop.</summary>
    [Test]
    public async Task AStopWinsAgainstASliceOnItsWay()
    {
        SwitchOn();
        _device.OnItsWay = new TaskCompletionSource();
        Send();
        _control.StopAll();
        for (var i = 0; i < 100 && _device.Stops < 1; i++)
        {
            await Task.Delay(20);
        }

        Assert.That(_device.Stops, Is.EqualTo(1), "It doesn't wait for the slice");
        _device.OnItsWay.SetResult();
        for (var i = 0; i < 100 && _device.Stops < 2; i++)
        {
            await Task.Delay(20);
        }

        Assert.That(_device.Stops, Is.EqualTo(2), "Once more, after it arrived");
    }

    [Test]
    public void WithoutAStopKeyNoRealDeviceRuns()
    {
        SwitchOn();
        _hasStopKey = false;
        Assert.That(Send(), Is.EqualTo(DeviceAnswer.NoStopKey));
        _device.IsReal = false;
        Assert.That(Send(), Is.EqualTo(DeviceAnswer.Ran), "The test device hurts nobody");
    }

    [Test]
    public void TryingItKeepsToTheLimitsAndNeedsNoGame()
    {
        SwitchOn();
        _control.NoteGone();
        _control.Try("fake", DeviceAction.Vibrate, 100);
        Assert.That(_control.Notes[0], Has.Property("Answer").EqualTo(DeviceAnswer.Ran).And.Property("Strength").EqualTo(60));
        Pass(3, isAlive: false);
        Assert.That(_control.IsAnythingRunning, Is.True);
        _control.StopAll();
        Assert.That(_control.IsAnythingRunning, Is.False);
    }

    [Test]
    public void TheListOfEventsStaysShort()
    {
        SwitchOn();
        for (var i = 0; i < 150; i++)
        {
            Send();
        }

        Assert.That(_control.Notes, Has.Count.EqualTo(100));
    }

    /// <summary>With the real timer and the real key message, but without anything pressing the key for the whole system.</summary>
    [Test]
    public async Task TheRealTimerAndKeyWork()
    {
        SwitchOn();
        using var control = new DeviceControl(_settings, [_device], () => true);
        control.NoteAlive();
        control.Handle(new GameEvent("hit-Vibrate", 100, EventCause.OwnCharacter));
        await Task.Delay(2500);
        Assert.That(control.IsAnythingRunning, Is.False, "The game said nothing for more than a second");
        Assert.That(_device.Stops, Is.EqualTo(1));

        if (!OperatingSystem.IsWindows())
            Assert.Ignore("The key is only for Windows so far");

        using var pressed = new ManualResetEventSlim();
        using var key = new StopKey(pressed.Set);
        if (!key.Works)
            Assert.Ignore("Something on this PC already has the Pause key");
        key.Simulate();
        Assert.That(pressed.Wait(TimeSpan.FromSeconds(10)), Is.True);
    }

    [Test]
    public void NothingAboutDevicesIsLogged()
    {
        foreach (var file in Directory.GetFiles(Source(), "*.cs"))
        {
            Assert.That(File.ReadAllText(file), Does.Not.Contain("Serilog").And.Not.Contain("Log."), Path.GetFileName(file));
        }
    }

    private static string Source([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "")
        => Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "SS14.Launcher", "Models", "Devices");
}
