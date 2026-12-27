// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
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

    [Test]
    public Task ThePage([ValueSource(nameof(TextScales))] double scale) => Run(async () =>
    {
        SignIn();
        var (window, viewModel) = OpenWindow(scale);
        window.Height = 1100;
        var path = Path.GetTempFileName();
        var now = new DateTimeOffset(2026, 12, 27, 18, 0, 0, TimeSpan.Zero);
        var settings = new DeviceSettings(path);
        settings.Load();
        var devices = new DevicesViewModel(settings, _ => null, () => now);
        viewModel.OptionsTab.Devices = devices;
        viewModel.SelectedIndex = viewModel.Tabs.ToList().IndexOf(viewModel.OptionsTab);
        viewModel.OptionsTab.OpenDevices();
        await Check(window, "devices-off", scale);
        Assert.That(devices.IsOn, Is.False);

        devices.IsOn = true;
        devices.TryIt();
        await Settle();
        Assert.That(devices.Notes[0], Does.EndWith("Vibration: A limit is zero."));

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
