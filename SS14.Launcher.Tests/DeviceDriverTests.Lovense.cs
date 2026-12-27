// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using SS14.Launcher.Models.Devices;

namespace SS14.Launcher.Tests;

public sealed partial class DeviceDriverTests
{
    /// <summary>Answers as the app does by its public description.</summary>
    private sealed class FakeLovenseApp : HttpMessageHandler
    {
        public readonly List<(Uri Url, string? Platform, JsonElement Order)> Orders = [];
        public Func<HttpResponseMessage>? Broken;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var order = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancel)).RootElement;
            Orders.Add((request.RequestUri!, request.Headers.TryGetValues("X-platform", out var p) ? p.Single() : null, order));
            if (Broken != null)
                return Broken();

            const string toys = """{ "f082c00246fa": { "id": "f082c00246fa", "status": "1", "name": "lush", "battery": 60 }, "e1": { "id": "e1", "status": "0", "name": "nora" } }""";
            return Json(order.GetProperty("command").GetString() == "GetToys"
                ? JsonSerializer.Serialize(new { code = 200, type = "OK", data = new { toys, platform = "ios", appType = "remote" } })
                : """{ "code": 200, "type": "ok" }""");
        }

        public static HttpResponseMessage Json(string text, HttpStatusCode code = HttpStatusCode.OK)
            => new(code) { Content = new StringContent(text, Encoding.UTF8, "application/json") };

        public IEnumerable<string?> Actions => Orders.Select(o => o.Order.TryGetProperty("action", out var a) ? a.GetString() : null);
    }

    [Test]
    public async Task LovenseGetsWhatTheDescriptionSays()
    {
        var app = new FakeLovenseApp();
        using var device = new LovenseDevice(() => "192.168.1.20", app, () => 0);
        Assert.That(await device.LookAsync(default), Is.EqualTo(new[] { "lush" }), "Only what is connected");
        await device.RunAsync(DeviceAction.Vibrate, 42, Part, default);
        await device.StopAsync(default);

        Assert.That(app.Orders.Select(o => o.Url.ToString()), Is.All.EqualTo("https://192-168-1-20.lovense.club:30010/command"));
        Assert.That(app.Orders.Select(o => o.Platform), Is.All.EqualTo("Gantry"));
        Assert.That(app.Orders.Select(o => o.Order.ToString()), Is.EqualTo(new[]
        {
            """{"command":"GetToys"}""",
            """{"command":"Function","action":"Vibrate:8","timeSec":2,"apiVer":1}""",
            """{"command":"Function","action":"Stop","timeSec":0,"apiVer":1}"""
        }));
    }

    [Test]
    public async Task LovenseIsOnlyAskedAgainWhenItHasTo()
    {
        var app = new FakeLovenseApp();
        var now = 0L;
        using var device = new LovenseDevice(() => "127.0.0.1", app, () => now);
        for (; now <= 2800; now += 400)
        {
            await device.RunAsync(DeviceAction.Vibrate, 50, Part, default);
        }

        // At 0, and at 1600, because the first order would end within the next part.
        Assert.That(app.Actions, Is.EqualTo(new[] { "Vibrate:10", "Vibrate:10" }));

        await device.RunAsync(DeviceAction.Vibrate, 25, Part, default);
        await device.StopAsync(default);
        await device.RunAsync(DeviceAction.Vibrate, 25, Part, default);
        Assert.That(app.Actions.Skip(2), Is.EqualTo(new[] { "Vibrate:5", "Stop", "Vibrate:5" }));
    }

    [Test]
    public void ABrokenAppIsAnError()
    {
        foreach (var broken in new Func<HttpResponseMessage>[]
        {
            () => throw new HttpRequestException(),
            () => FakeLovenseApp.Json("{}", HttpStatusCode.NotFound),
            () => FakeLovenseApp.Json("not json"),
            () => FakeLovenseApp.Json("[]"),
            () => FakeLovenseApp.Json("""{ "code": 402, "type": "error" }"""),
            () => FakeLovenseApp.Json("""{ "code": "200" }""")
        })
        {
            using var device = new LovenseDevice(() => "127.0.0.1", new FakeLovenseApp { Broken = broken }, () => 0);
            Assert.That(() => device.RunAsync(DeviceAction.Vibrate, 50, Part, default), Throws.TypeOf<DeviceMissingException>());
            Assert.That(() => device.LookAsync(default), Throws.TypeOf<DeviceMissingException>());
        }

        using var strange = new LovenseDevice(() => "127.0.0.1", new FakeLovenseApp { Broken = () => FakeLovenseApp.Json("""{ "code": 200, "data": { "toys": "[]" } }""") }, () => 0);
        Assert.That(() => strange.LookAsync(default), Throws.TypeOf<DeviceMissingException>());
    }

    [TestCase("192.168.1.20", "192.168.1.20:30010")]
    [TestCase(" 10.0.0.7:34568 ", "10.0.0.7:34568")]
    [TestCase("172.31.0.1", "172.31.0.1:30010")]
    [TestCase("127.0.0.1", "127.0.0.1:30010")]
    [TestCase("172.32.0.1", null)]
    [TestCase("8.8.8.8", null, Description = "The internet")]
    [TestCase("192.168.1.20.evil.test", null)]
    [TestCase("192.168.1.20@evil.test", null)]
    [TestCase("example.org", null)]
    [TestCase("3232235796", null)]
    [TestCase("192.168.1.20:0", null)]
    [TestCase("192.168.1.20:80:80", null)]
    [TestCase("::1", null)]
    [TestCase("", null)]
    [TestCase(null, null)]
    public void OnlyAddressesAtHomeAreUsed(string? text, string? expected)
    {
        Assert.That(HomeAddress.Read(text, 30010)?.ToString(), Is.EqualTo(expected));
    }

    [Test]
    public void NobodyIsAskedWithoutAnAddress()
    {
        var app = new FakeLovenseApp();
        using var device = new LovenseDevice(() => "8.8.8.8", app, () => 0);
        Assert.That(() => device.RunAsync(DeviceAction.Vibrate, 50, Part, default), Throws.TypeOf<DeviceMissingException>());
        Assert.That(app.Orders, Is.Empty);
    }

    [Test]
    public void DevicesForAdultsHaveASwitchOfTheirOwn()
    {
        var path = Path.GetTempFileName();
        try
        {
            var app = new FakeLovenseApp();
            using var device = new LovenseDevice(() => "127.0.0.1", app, () => 0);
            var settings = new DeviceSettings(path);
            settings.Load();
            Assert.That(settings.AdultDevices, Is.False);
            var now = DateTimeOffset.UnixEpoch;
            using var control = new DeviceControl(settings, [device], () => true, () => now);
            settings.IsOn = true;
            settings.SetLimits("lovense", DeviceAction.Vibrate, new DeviceLimits(50, 5, 0.5, 60));

            control.Try("lovense", DeviceAction.Vibrate, 100);
            Assert.That(control.Notes[0].Answer, Is.EqualTo(DeviceAnswer.SwitchedOff));
            Assert.That(app.Orders, Is.Empty);

            settings.AllowAdultDevices(true);
            control.Try("lovense", DeviceAction.Vibrate, 100);
            Assert.That(() => app.Actions.ToArray(), Is.EqualTo(new[] { "Vibrate:10" }).After(2000, 10));

            // Switched off while it runs.
            settings.AllowAdultDevices(false);
            now += TimeSpan.FromSeconds(0.1);
            control.Tick();
            Assert.That(() => app.Actions.Last(), Is.EqualTo("Stop").After(2000, 10));
            Assert.That(control.IsAnythingRunning, Is.False);

            var again = new DeviceSettings(path);
            settings.SetAddress("lovense", "192.168.1.20");
            again.Load();
            Assert.That(again.GetAddress("lovense"), Is.EqualTo("192.168.1.20"));
            Assert.That(again.GetAddress("intiface"), Is.Null);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
