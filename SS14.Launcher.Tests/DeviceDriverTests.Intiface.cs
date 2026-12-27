// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using SS14.Launcher.Models.Devices;

namespace SS14.Launcher.Tests;

public sealed partial class DeviceDriverTests
{
    /// <summary>Speaks the Buttplug protocol, version 4, as far as its public description goes and as far as Gantry needs it.</summary>
    private sealed class FakeIntiface : IDisposable
    {
        private const string Devices =
            """
            "0": { "DeviceName": "Two Motors", "DeviceIndex": 0, "DeviceMessageTimingGap": 0, "DeviceFeatures": {
                "0": { "FeatureIndex": 0, "FeatureDescription": "", "Output": { "Vibrate": { "Value": [0, 20] } } },
                "1": { "FeatureIndex": 1, "FeatureDescription": "", "Output": { "Vibrate": { "Value": [0, 100] }, "Rotate": { "Value": [-20, 20] } } },
                "2": { "FeatureIndex": 2, "FeatureDescription": "Battery", "Input": { "Battery": { "Value": [[0, 100]], "Command": ["Read"] } } } } },
            "3": { "DeviceName": "x", "DeviceDisplayName": "Only Turns", "DeviceIndex": 3, "DeviceMessageTimingGap": 0, "DeviceFeatures": {
                "0": { "FeatureIndex": 0, "FeatureDescription": "", "Output": { "Rotate": { "Value": [-20, 20] } } } } }
            """;

        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private volatile WebSocket? _socket;

        public readonly ConcurrentQueue<(string Kind, JsonElement Fields)> Orders = new();
        public int Clients;
        public int MaxPing;
        public bool Refuses;
        public bool HasDevices = true;
        public string Address => $"127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

        public FakeIntiface()
        {
            _listener.Start();
            _ = Serve();
        }

        private async Task Serve()
        {
            try
            {
                while (true)
                {
                    using var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                    Interlocked.Increment(ref Clients);
                    try
                    {
                        await Talk(client.GetStream());
                    }
                    catch (Exception e) when (e is WebSocketException or IOException)
                    {
                    }

                    Interlocked.Decrement(ref Clients);
                }
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException)
            {
            }
        }

        private async Task Talk(NetworkStream stream)
        {
            var head = "";
            var buffer = new byte[4096];
            while (!head.Contains("\r\n\r\n"))
            {
                head += Encoding.ASCII.GetString(buffer, 0, await stream.ReadAsync(buffer, _stop.Token));
            }

            // The handshake of every web socket.
            var key = Regex.Match(head, "Sec-WebSocket-Key: (.*)\r\n").Groups[1].Value;
            var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            await stream.WriteAsync(Encoding.ASCII.GetBytes(
                $"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"), _stop.Token);

            using var socket = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true });
            _socket = socket;
            while (true)
            {
                var got = await socket.ReceiveAsync(buffer, _stop.Token);
                if (got.MessageType == WebSocketMessageType.Close)
                    return;

                foreach (var message in JsonDocument.Parse(buffer[..got.Count]).RootElement.EnumerateArray().SelectMany(m => m.EnumerateObject()))
                {
                    Orders.Enqueue((message.Name, message.Value));
                    var id = message.Value.GetProperty("Id").GetUInt32();
                    await Send(message.Name switch
                    {
                        _ when Refuses => $$"""{ "Error": { "Id": {{id}}, "ErrorMessage": "No", "ErrorCode": 1 } }""",
                        "RequestServerInfo" => $$"""{ "ServerInfo": { "Id": {{id}}, "ServerName": "Fake", "MaxPingTime": {{MaxPing}}, "ProtocolVersionMajor": 4, "ProtocolVersionMinor": 0 } }""",
                        "RequestDeviceList" => $$"""{ "DeviceList": { "Id": {{id}}, "Devices": { {{(HasDevices ? Devices : "")}} } } }""",
                        _ => $$"""{ "Ok": { "Id": {{id}} } }"""
                    });
                }
            }
        }

        public Task Send(string message) => _socket!.SendAsync(Encoding.UTF8.GetBytes($"[{message}]"), WebSocketMessageType.Text, true, _stop.Token);

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
            _socket?.Dispose();
        }
    }

    [Test]
    public async Task IntifaceGetsWhatTheDescriptionSays()
    {
        using var app = new FakeIntiface();
        using var device = new IntifaceDevice(() => app.Address);
        await device.RunAsync(DeviceAction.Vibrate, 42, Part, default);
        await device.StopAsync(default);

        var orders = app.Orders.ToArray();
        Assert.That(orders.Select(o => o.Kind), Is.EqualTo(new[] { "RequestServerInfo", "RequestDeviceList", "OutputCmd", "OutputCmd", "StopCmd" }));
        Assert.That(orders[0].Fields.GetProperty("ClientName").GetString(), Is.EqualTo("Gantry"));
        Assert.That(orders[0].Fields.GetProperty("ProtocolVersionMajor").GetInt32(), Is.EqualTo(4));
        Assert.That(orders.Where(o => o.Kind == "OutputCmd").Select(o => (
            o.Fields.GetProperty("DeviceIndex").GetInt32(), o.Fields.GetProperty("FeatureIndex").GetInt32(),
            o.Fields.GetProperty("Command").GetProperty("Vibrate").GetProperty("Value").GetInt32())),
            Is.EquivalentTo(new[] { (0, 0, 8), (0, 1, 42) }), "Each motor has its own steps, and what only turns is left alone");
        Assert.That(orders[^1].Fields.TryGetProperty("DeviceIndex", out _), Is.False, "Stops all of them");
    }

    [Test]
    public async Task IntifaceStopsWhenGantryLetsGo()
    {
        using var app = new FakeIntiface();
        using var device = new IntifaceDevice(() => app.Address);
        await device.RunAsync(DeviceAction.Vibrate, 42, TimeSpan.FromSeconds(30), default);
        Assert.That(app.Clients, Is.EqualTo(1));

        // Without a connection Intiface stops everything, by its description. So an end without a word is enough.
        device.LetGo();
        await WaitUntil(() => app.Clients == 0, "Still connected");
        Assert.That(() => device.StopAsync(default), Throws.Nothing);

        // And it comes back when it is needed.
        await device.RunAsync(DeviceAction.Vibrate, 42, Part, default);
        Assert.That(app.Clients, Is.EqualTo(1));
    }

    [Test]
    public async Task IntifaceIsPingedIfItWantsThat()
    {
        using var app = new FakeIntiface { MaxPing = 100 };
        using var device = new IntifaceDevice(() => app.Address);
        await device.RunAsync(DeviceAction.Vibrate, 10, TimeSpan.FromSeconds(5), default);
        await WaitUntil(() => app.Orders.Count(o => o.Kind == "Ping") >= 3, "No pings");
    }

    [Test]
    public async Task ANewListOfDevicesCounts()
    {
        using var app = new FakeIntiface { HasDevices = false };
        using var device = new IntifaceDevice(() => app.Address);
        Assert.That(() => device.RunAsync(DeviceAction.Vibrate, 50, Part, default), Throws.TypeOf<DeviceMissingException>());

        await app.Send("""{ "DeviceList": { "Id": 0, "Devices": { "7": { "DeviceName": "New", "DeviceIndex": 7, "DeviceFeatures": { "0": { "FeatureIndex": 0, "Output": { "Vibrate": { "Value": [0, 10] } } } } } } } }""");
        await WaitUntil(() =>
        {
            try
            {
                device.RunAsync(DeviceAction.Vibrate, 50, Part, default).GetAwaiter().GetResult();
                return true;
            }
            catch (DeviceMissingException)
            {
                return false;
            }
        }, "The new device wasn't noticed");
        Assert.That(app.Orders.Last(o => o.Kind == "OutputCmd").Fields.GetProperty("DeviceIndex").GetInt32(), Is.EqualTo(7));
    }

    [Test]
    public async Task IntifaceLooksForDevices()
    {
        using var app = new FakeIntiface();
        using var device = new IntifaceDevice(() => app.Address);
        Assert.That(await device.LookAsync(default), Is.EqualTo(new[] { "Two Motors" }));
        Assert.That(app.Orders.Select(o => o.Kind), Does.Contain("StartScanning").And.Contain("StopScanning"));
    }

    [Test]
    public async Task ABrokenIntifaceIsAnError()
    {
        using var refuses = new FakeIntiface { Refuses = true };
        using var refused = new IntifaceDevice(() => refuses.Address);
        Assert.That(() => refused.RunAsync(DeviceAction.Vibrate, 50, Part, default), Throws.TypeOf<DeviceMissingException>());

        using var nobody = new IntifaceDevice(() => "127.0.0.1:1");
        Assert.That(() => nobody.RunAsync(DeviceAction.Vibrate, 50, Part, default), Throws.TypeOf<DeviceMissingException>());

        using var internet = new IntifaceDevice(() => "8.8.8.8");
        Assert.That(() => internet.LookAsync(default), Throws.TypeOf<DeviceMissingException>());

        // Nonsense ends the connection, and the next order makes a new one.
        using var app = new FakeIntiface();
        using var device = new IntifaceDevice(() => app.Address);
        await device.RunAsync(DeviceAction.Vibrate, 50, Part, default);
        await app.Send("nonsense");
        await WaitUntil(() => app.Clients == 0, "Still connected");
        await device.RunAsync(DeviceAction.Vibrate, 50, Part, default);
        Assert.That(app.Orders.Count(o => o.Kind == "RequestServerInfo"), Is.EqualTo(2));
    }
}
