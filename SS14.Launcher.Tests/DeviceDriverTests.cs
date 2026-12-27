// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using SS14.Launcher.Models.Devices;

namespace SS14.Launcher.Tests;

/// <summary>The drivers of real devices, with stand-ins for the devices and the vendors' programs. Nothing here moves.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed partial class DeviceDriverTests
{
    private static readonly TimeSpan Part = TimeSpan.FromSeconds(0.5);

    private sealed class FakeGamepads(int count) : IGamepads
    {
        public int Places => 4;

        /// <summary>The places where a gamepad is plugged in.</summary>
        public volatile int[] Plugged = Enumerable.Range(0, count).ToArray();

        /// <summary>What the motors do right now, also while a gamepad is unplugged.</summary>
        public readonly int[] Motors = new int[4];

        /// <summary>What reached a gamepad.</summary>
        public readonly ConcurrentQueue<ushort> Orders = new();
        public readonly ConcurrentQueue<int> Asked = new();

        public bool Rumble(int place, ushort strength)
        {
            Asked.Enqueue(place);
            if (!Plugged.Contains(place))
                return false;

            Orders.Enqueue(strength);
            Volatile.Write(ref Motors[place], strength);
            return true;
        }
    }
    private static async Task WaitUntil(Func<bool> condition, string what)
    {
        var start = Stopwatch.GetTimestamp();
        while (!condition())
        {
            Assert.That(Stopwatch.GetElapsedTime(start), Is.LessThan(TimeSpan.FromSeconds(10)), what);
            await Task.Delay(10);
        }
    }

    // ---- What all of them share ----

    [TestCase(0, 20, 0)]
    [TestCase(4, 20, 0, Description = "Less than the smallest step is nothing, not one step")]
    [TestCase(5, 20, 1)]
    [TestCase(99, 20, 19)]
    [TestCase(100, 20, 20)]
    [TestCase(100, 65535, 65535)]
    [TestCase(50, 1, 0)]
    public void AStepIsNeverAboveTheStrength(int strength, int steps, int expected)
    {
        Assert.That(VibratingDevice.ToSteps(strength, steps), Is.EqualTo(expected));
    }

    [Test]
    public async Task AnEffectEndsByItselfIfNobodyCallsAgain()
    {
        var pads = new FakeGamepads(1);
        using var device = new GamepadDevice(pads);
        await device.RunAsync(DeviceAction.Vibrate, 40, TimeSpan.FromSeconds(0.1), default);
        await WaitUntil(() => pads.Orders.Count == 2, "It goes on");
        Assert.That(pads.Orders, Is.EqualTo(new ushort[] { 26214, 0 }));
    }

    [Test]
    public async Task ALongerEffectIsNotInterrupted()
    {
        var pads = new FakeGamepads(1);
        using var device = new GamepadDevice(pads);
        for (var i = 0; i < 4; i++)
        {
            await device.RunAsync(DeviceAction.Vibrate, 100, TimeSpan.FromSeconds(1), default);
            await Task.Delay(100);
        }

        Assert.That(pads.Orders, Is.All.EqualTo(ushort.MaxValue));
        await device.StopAsync(default);
        Assert.That(pads.Orders.Last(), Is.Zero);
    }

    [Test]
    public void ClosingGantryWaitsForTheStop()
    {
        var path = Path.GetTempFileName();
        try
        {
            var now = DateTimeOffset.UnixEpoch;
            var pads = new FakeGamepads(1);
            using var device = new GamepadDevice(pads);
            var settings = new DeviceSettings(path) { IsOn = true };
            settings.SetLimits("gamepad", DeviceAction.Vibrate, new DeviceLimits(30, 5, 0.5, 60));
            using var control = new DeviceControl(settings, [device], () => true, () => now);
            control.Try("gamepad", DeviceAction.Vibrate, 100);
            Assert.That(() => pads.Orders.Count, Is.EqualTo(1).After(2000, 10));

            Assert.That(control.StopForClosing(TimeSpan.FromSeconds(5)), Is.True);
            Assert.That(pads.Orders.Last(), Is.Zero, "Without waiting for it here");
            Assert.That(control.IsStopped, Is.True);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task WhatWasNeverUsedIsLeftAlone()
    {
        var pads = new FakeGamepads(1);
        using var device = new GamepadDevice(pads);
        await device.StopAsync(default);
        Assert.That(pads.Orders, Is.Empty);
    }

    [Test]
    public void OnlyVibration()
    {
        using var device = new GamepadDevice(new FakeGamepads(1));
        Assert.That(device.Actions, Is.EqualTo(new[] { DeviceAction.Vibrate }));
        Assert.That(() => device.RunAsync(DeviceAction.Shock, 10, Part, default), Throws.InstanceOf<NotSupportedException>());
    }

    // ---- Gamepads ----

    [Test]
    public async Task GamepadsAreCounted()
    {
        using var two = new GamepadDevice(new FakeGamepads(2));
        Assert.That(await two.LookAsync(default), Is.EqualTo(new[] { "#1", "#2" }));
        Assert.That(two.IsReal, Is.True);
        Assert.That(two.IsAdult, Is.False);

        using var none = new GamepadDevice(new FakeGamepads(0));
        Assert.That(await none.LookAsync(default), Is.Empty);
        Assert.That(() => none.RunAsync(DeviceAction.Vibrate, 50, Part, default), Throws.TypeOf<DeviceMissingException>());
        Assert.That(() => none.StopAsync(default), Throws.Nothing, "Nothing ever shook");
    }

    [Test]
    public async Task AGamepadThatIsGoneIsStoppedWhenItIsBack()
    {
        var pads = new FakeGamepads(2);
        var now = 0L;
        using var device = new GamepadDevice(pads, () => Volatile.Read(ref now));
        await device.RunAsync(DeviceAction.Vibrate, 40, TimeSpan.FromSeconds(30), default);
        pads.Plugged = [0];
        Assert.That(() => device.StopAsync(default), Throws.TypeOf<DeviceMissingException>(), "One of two isn't all");
        Assert.That(pads.Motors[0], Is.Zero);
        Assert.That(pads.Motors[1], Is.Positive);

        // After a while it doesn't hold up anything any more.
        Volatile.Write(ref now, GamepadDevice.GoneTime);
        Assert.That(() => device.StopAsync(default), Throws.Nothing);

        pads.Plugged = [0, 1];
        await WaitUntil(() => Volatile.Read(ref pads.Motors[1]) == 0, "It came back and still shakes");
        await Task.Delay(100);
        var asked = pads.Asked.Count;
        await Task.Delay(2200);
        Assert.That(pads.Asked, Has.Count.EqualTo(asked), "Then nobody asks any more");
    }

    [Test]
    public async Task AGamepadThatIsGoneDoesntHoldUpAnotherOne()
    {
        var pads = new FakeGamepads(2);
        var now = 0L;
        using var device = new GamepadDevice(pads, () => Volatile.Read(ref now));
        await device.RunAsync(DeviceAction.Vibrate, 40, TimeSpan.FromSeconds(30), default);
        pads.Plugged = [0];
        Assert.That(() => device.StopAsync(default), Throws.TypeOf<DeviceMissingException>());
        Volatile.Write(ref now, GamepadDevice.GoneTime);
        await device.StopAsync(default);

        await device.RunAsync(DeviceAction.Vibrate, 40, TimeSpan.FromSeconds(30), default);
        await Task.Delay(1500);
        Assert.That(pads.Motors[0], Is.Positive, "The one that is waited for doesn't stop this one");
    }

    [Test]
    public async Task OnlyTheGamepadsThatShookGetAStop()
    {
        var pads = new FakeGamepads(1);
        using var device = new GamepadDevice(pads);
        await device.RunAsync(DeviceAction.Vibrate, 40, TimeSpan.FromSeconds(30), default);
        pads.Plugged = [0, 2];
        pads.Asked.Clear();
        await device.StopAsync(default);
        Assert.That(pads.Asked, Is.EqualTo(new[] { 0 }));
    }

    /// <summary>With the timer of the device alone, as if nothing else in Gantry worked any more.</summary>
    [Test]
    public async Task AFailedStopIsRepeatedByTheDeviceItself()
    {
        var pads = new FakeGamepads(1);
        using var device = new GamepadDevice(pads);
        await device.RunAsync(DeviceAction.Vibrate, 40, TimeSpan.FromSeconds(0.05), default);
        pads.Plugged = [];
        await WaitUntil(() => pads.Asked.Count >= 7, "It gave up");
        pads.Plugged = [0];
        await WaitUntil(() => Volatile.Read(ref pads.Motors[0]) == 0, "It never stopped");
        await Task.Delay(100);
        var count = pads.Asked.Count;
        await Task.Delay(2200);
        Assert.That(pads.Asked, Has.Count.EqualTo(count), "Once is enough when it worked");
    }

    // ---- A page that hangs ----

    /// <summary>The thread of the page while it hangs: it takes everything and does nothing.</summary>
    private sealed class HangingPage : SynchronizationContext
    {
        public int Waiting;

        public override void Post(SendOrPostCallback d, object? state) => Interlocked.Increment(ref Waiting);
        public override void Send(SendOrPostCallback d, object? state) => throw new InvalidOperationException();
    }

    private static Task FromAHangingPage(HangingPage page, Func<Task> action)
    {
        var usual = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(page);
        try
        {
            return action();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(usual);
        }
    }

    [TestCase("lovense")]
    [TestCase("intiface")]
    [TestCase("gamepad")]
    public async Task APageThatHangsCannotHoldUpAStop(string kind)
    {
        using var intiface = new FakeIntiface();
        var lovense = new FakeLovenseApp { Slow = true };
        var pads = new FakeGamepads(1);
        using VibratingDevice device = kind switch
        {
            "lovense" => new LovenseDevice(() => "127.0.0.1", lovense),
            "intiface" => new IntifaceDevice(() => intiface.Address),
            _ => new GamepadDevice(pads)
        };

        var page = new HangingPage();
        var limit = TimeSpan.FromSeconds(10);
        await FromAHangingPage(page, () => device.LookAsync(default)).WaitAsync(limit);
        await FromAHangingPage(page, () => device.RunAsync(DeviceAction.Vibrate, 50, TimeSpan.FromSeconds(30), default)).WaitAsync(limit);
        await FromAHangingPage(page, () => device.StopAsync(default)).WaitAsync(limit);
        Assert.That(page.Waiting, Is.Zero, "Nothing may go on there");
        Assert.That(kind switch
        {
            "lovense" => lovense.Actions.Last() == "Stop",
            "intiface" => intiface.Orders.Last().Kind == "StopCmd",
            _ => pads.Motors[0] == 0
        }, Is.True);
    }

    [Test]
    public void ClosingStopsADeviceWhileThePageWaits()
    {
        var path = Path.GetTempFileName();
        var page = new HangingPage();
        var usual = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(page);
        try
        {
            var app = new FakeLovenseApp { Slow = true };
            using var device = new LovenseDevice(() => "127.0.0.1", app);
            var settings = new DeviceSettings(path) { IsOn = true };
            settings.AllowAdultDevices(true);
            settings.SetLimits("lovense", DeviceAction.Vibrate, new DeviceLimits(50, 30, 0.5, 60));
            using var control = new DeviceControl(settings, [device], () => true);

            // "Try It", and Gantry is closed while the order is on its way.
            control.Try("lovense", DeviceAction.Vibrate, 100);
            Assert.That(control.StopForClosing(TimeSpan.FromSeconds(5)), Is.True);
            Assert.That(app.Actions.LastOrDefault() is null or "Stop", Is.True);
            Assert.That(page.Waiting, Is.Zero);
            settings.IsOn = false;
            settings.WaitUntilSaved(TimeSpan.FromSeconds(5));
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(usual);
            File.Delete(path);
            File.Delete(path + ".used");
        }
    }
    /// <summary>The real function of Windows, asked for nothing at all.</summary>
    [Test]
    [Platform(Include = "Win")]
    public void WindowsHasTheFunctionForGamepads()
    {
        Assert.That(() => new XInputGamepads().Rumble(0, 0), Throws.Nothing);
    }

    [Test]
    public void TheStopKeyAndTheLimitsHoldForAGamepad()
    {
        var path = Path.GetTempFileName();
        try
        {
            var now = DateTimeOffset.UnixEpoch;
            var key = true;
            var pads = new FakeGamepads(1);
            using var device = new GamepadDevice(pads);
            var settings = new DeviceSettings(path);
            settings.Load();
            using var control = new DeviceControl(settings, [device], () => key, () => now);
            settings.SetLimits("gamepad", DeviceAction.Vibrate, new DeviceLimits(30, 5, 0.5, 60));

            control.Try("gamepad", DeviceAction.Vibrate, 100);
            Assert.That(control.Notes[0].Answer, Is.EqualTo(DeviceAnswer.SwitchedOff));
            settings.IsOn = true;
            key = false;
            control.Try("gamepad", DeviceAction.Vibrate, 100);
            Assert.That(control.Notes[0].Answer, Is.EqualTo(DeviceAnswer.NoStopKey));
            Assert.That(pads.Orders, Is.Empty);

            key = true;
            control.Try("gamepad", DeviceAction.Vibrate, 100);
            Assert.That(() => pads.Orders.ToArray(), Is.EqualTo(new ushort[] { 19660 }).After(2000, 10));
            control.StopAll();
            Assert.That(() => pads.Orders.Last(), Is.Zero.After(2000, 10));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
