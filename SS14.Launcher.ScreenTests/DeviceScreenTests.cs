// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.VisualTree;
using NUnit.Framework;
using SS14.Launcher.Models.Devices;
using SS14.Launcher.ViewModels;
using static SS14.Launcher.ScreenTests.LauncherSession;
using static SS14.Launcher.ScreenTests.ScreenTests;

namespace SS14.Launcher.ScreenTests;

[TestFixture]
[NonParallelizable]
public sealed class DeviceScreenTests
{
    private static readonly double[] TextScales = [1, 1.25];

    private sealed class Gamepads : IGamepads
    {
        public int Places => 4;
        public bool Rumble(int place, ushort strength) => place == 0;
    }

    private sealed class DeadApp : System.Net.Http.HttpMessageHandler
    {
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, System.Threading.CancellationToken cancel)
            => throw new System.Net.Http.HttpRequestException();
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Settle();
            await Task.Delay(10);
        }
    }

    [Test]
    public Task ThePage([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale);
        window.Height = 1400;
        var path = Path.GetTempFileName();
        var keys = new List<StopKeyChoice>();
        var now = new DateTimeOffset(2026, 12, 27, 18, 0, 0, TimeSpan.Zero);
        var settings = new DeviceSettings(path);
        settings.Load();
        var devices = new DevicesViewModel(settings, (_, key) =>
        {
            keys.Add(key);
            return null;
        }, () => now, [new TestDevice(), new GamepadDevice(new Gamepads()), new LovenseDevice(() => settings.GetAddress("lovense"), new DeadApp())]);
        viewModel.OptionsTab.Devices = devices;
        viewModel.SelectedIndex = viewModel.Tabs.ToList().IndexOf(viewModel.OptionsTab);
        viewModel.OptionsTab.OpenDevices();
        await Check(window, "devices-off", scale);
        Assert.That(devices.IsOn, Is.False);

        devices.IsOn = true;
        devices.TryIt();
        await Settle();
        Assert.That(devices.Notes[0], Does.EndWith("Test Device, Vibration: A limit is zero."));

        devices.Strength = 40;
        devices.Seconds = 3;
        devices.PerHour = 120;
        now += TimeSpan.FromSeconds(5);
        devices.TryIt();
        await Check(window, "devices-on", scale);
        Assert.That(devices.Notes[0], Does.EndWith("Vibration: asked for 100%, got 40% for 3 s"));

        devices.Action = devices.Actions.Single(a => a.Action == DeviceAction.Shock);
        await Check(window, "devices-shock", scale);
        Assert.That(devices.ShocksAllowed, Is.False);
        Assert.That(settings.GetLimits("test", DeviceAction.Shock).IsOff, Is.True, "Each kind has limits of its own");
        Assert.That(settings.GetLimits("test", DeviceAction.Shock).Seconds, Is.Zero, "Picking another kind changes nothing");
        devices.Action = devices.Actions.Single(a => a.Action == DeviceAction.Vibrate);
        await Settle();
        Assert.That(settings.GetLimits("test", DeviceAction.Vibrate), Is.EqualTo(new DeviceLimits(40, 3, 0.5, 120)));

        // An event from the game goes the way that was connected on the page, and none before that.
        void Hit()
        {
            now += TimeSpan.FromSeconds(10);
            devices.Control.NoteAlive();
            devices.Control.Handle(new GameEvent("hull_hit", 100, EventCause.OwnCharacter));
        }

        var before = devices.Control.Notes.Count;
        Hit();
        Assert.That(devices.Control.Notes, Has.Count.EqualTo(before));
        Assert.That(devices.HasConnections, Is.False);
        devices.ChosenEvent = devices.Events.Single(e => e.Kind == "hull_hit");
        devices.Connect();
        devices.Connect();
        devices.ChosenEvent = devices.Events.Single(e => e.Kind == "electrocuted");
        devices.Action = devices.Actions.Single(a => a.Action == DeviceAction.Shock);
        devices.Connect();
        await Check(window, "devices-connections", scale);
        Assert.That(devices.Connections.Select(c => c.Text), Is.EqualTo(new[] { "Hull Hit: Test Device, Vibration", "Electrocuted: Test Device, Shock" }));
        Hit();
        Assert.That(devices.Control.Notes[0], Has.Property("Kind").EqualTo("hull_hit").And.Property("Answer").EqualTo(DeviceAnswer.Ran));

        devices.Connections[0].Disconnect();
        before = devices.Control.Notes.Count;
        Hit();
        Assert.That(devices.Control.Notes, Has.Count.EqualTo(before));

        // Another device has its own effects, limits and connections.
        devices.ChosenDevice = devices.Devices.Single(d => d.Device.Id == "gamepad");
        Assert.That(devices.Action!.Action, Is.EqualTo(DeviceAction.Vibrate));
        Assert.That(devices.Strength, Is.Zero);
        devices.Look();
        await WaitUntil(() => devices.FoundText.StartsWith("Found"));
        await Check(window, "devices-gamepad", scale);
        Assert.That(devices.FoundText, Is.EqualTo("Found: #1"));
        Assert.That(devices.Connections.Select(c => c.Text), Is.EqualTo(new[] { "Electrocuted: Test Device, Shock" }));

        // Those for adults only show up with their own switch.
        Assert.That(devices.Devices.Select(d => d.Device.Id), Is.EqualTo(new[] { "test", "gamepad" }));
        Assert.That(devices.HasAddress, Is.False);
        devices.AdultDevices = true;
        devices.ChosenDevice = devices.Devices.Single(d => d.Device.Id == "lovense");
        devices.Address = "8.8.8.8";
        Assert.That(devices.IsAddressWrong, Is.True);
        await Check(window, "devices-wrong-address", scale);
        // Half of an address stays in the box until it loses focus.
        var box = window.GetVisualDescendants().OfType<Avalonia.Controls.TextBox>().Single(b => b.Name == "AddressBox");
        box.Focus();
        box.Text = "192.168.1.2";
        await Settle();
        Assert.That(devices.Address, Is.EqualTo("8.8.8.8"));
        box.Text = "192.168.1.20";
        window.GetVisualDescendants().OfType<Avalonia.Controls.Button>().First(b => b.IsEffectivelyVisible && b.IsEffectivelyEnabled).Focus();
        await Settle();
        Assert.That(devices.Address, Is.EqualTo("192.168.1.20"));
        Assert.That(devices.IsAddressWrong, Is.False);
        devices.Look();
        await WaitUntil(() => devices.FoundText.StartsWith("The Lovense"));
        await Check(window, "devices-lovense", scale);
        Assert.That(devices.FoundText, Does.StartWith("The Lovense Remote app didn't answer."));
        devices.AdultDevices = false;
        Assert.That(devices.ChosenDevice!.Device.Id, Is.EqualTo("test"));

        // Another key stops everything, and is used from then on.
        devices.ChosenStopKey = devices.StopKeys.Single(k => k.Key == StopKeyChoice.F9);
        Assert.That(devices.IsStopped, Is.True);
        Assert.That(keys, Is.EqualTo(new[] { StopKeyChoice.Pause, StopKeyChoice.F9 }));
        Assert.That(devices.StopKeyText, Does.StartWith("The F9 key"));
        devices.Resume();

        // The page names the key that Windows was asked for, also if that couldn't be saved.
        Assert.That(devices.IsUnsaved, Is.False);
        Directory.CreateDirectory(path + ".new");
        devices.ChosenStopKey = devices.StopKeys.Single(k => k.Key == StopKeyChoice.F10);
        await Check(window, "devices-unsaved", scale);
        Assert.That(devices.IsUnsaved, Is.True);
        Assert.That(keys[^1], Is.EqualTo(StopKeyChoice.F10));
        Assert.That(devices.StopKeyText, Does.StartWith("The F10 key"));
        Directory.Delete(path + ".new");
        devices.Resume();

        devices.Stop();
        await Check(window, "devices-stopped", scale);
        Assert.That(devices.IsStopped, Is.True);

        // Off means that nothing is left over.
        devices.IsOn = false;
        Assert.That(devices.Control.IsAnythingRunning, Is.False);
        viewModel.EscapePressed();
        Assert.That(viewModel.OptionsTab.ShowSettings, Is.True);
        window.Close();
        File.Delete(path);
    });
}
