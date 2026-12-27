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
        public volatile int Count = count;

        /// <summary>The last strength that a gamepad got.</summary>
        public volatile int Reached;

        public readonly ConcurrentQueue<ushort> Orders = new();

        public int Rumble(ushort strength)
        {
            Orders.Enqueue(strength);
            if (Count > 0)
                Reached = strength;
            return Count;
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
        Assert.That(await two.LookAsync(default), Has.Count.EqualTo(2));
        Assert.That(two.IsReal, Is.True);
        Assert.That(two.IsAdult, Is.False);

        using var none = new GamepadDevice(new FakeGamepads(0));
        Assert.That(await none.LookAsync(default), Is.Empty);
        Assert.That(() => none.RunAsync(DeviceAction.Vibrate, 50, Part, default), Throws.TypeOf<DeviceMissingException>());
        Assert.That(() => none.StopAsync(default), Throws.TypeOf<DeviceMissingException>(), "It has stopped none, so somebody has to try again");
    }

    [Test]
    public async Task AFailedStopIsRepeatedByTheDeviceItself()
    {
        var pads = new FakeGamepads(1);
        using var device = new GamepadDevice(pads);
        await device.RunAsync(DeviceAction.Vibrate, 40, TimeSpan.FromSeconds(0.05), default);
        pads.Count = 0;
        await WaitUntil(() => pads.Orders.Count >= 3, "It gave up");
        pads.Count = 1;
        await WaitUntil(() => pads.Reached == 0, "It never stopped");
        var count = pads.Orders.Count;
        await Task.Delay(1500);
        Assert.That(pads.Orders, Has.Count.EqualTo(count), "Once is enough when it worked");
    }

    /// <summary>The real function of Windows, asked for nothing at all.</summary>
    [Test]
    [Platform(Include = "Win")]
    public void WindowsHasTheFunctionForGamepads()
    {
        Assert.That(new XInputGamepads().Rumble(0), Is.InRange(0, 4));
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
