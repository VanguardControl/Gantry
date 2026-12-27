// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SS14.Launcher.Models.Devices;

/// <summary>
/// Devices of many brands through Intiface Central, a free program that the player installs and starts. Written from the public description of the
/// Buttplug protocol, version 4. Every motor of every device in its list gets the same.
/// </summary>
public sealed class IntifaceDevice(Func<string?> address) : VibratingDevice
{
    /// <summary>The port that Intiface Central has at first.</summary>
    public const int UsualPort = 12345;

    private const int MaxMessage = 512 * 1024;
    private const int MaxMotors = 50;
    private const int MaxName = 40;
    private static readonly TimeSpan SearchTime = TimeSpan.FromSeconds(4);

    private readonly SemaphoreSlim _connecting = new(1);
    private Connection? _connection;

    public override string Id => "intiface";
    public override bool IsAdult => true;

    internal sealed record Motor(string Device, uint DeviceIndex, uint FeatureIndex, int Steps);

    public override async Task<IReadOnlyList<string>> LookAsync(CancellationToken cancel)
    {
        var connection = await ConnectAsync(cancel);
        await connection.AskAsync("StartScanning", null, cancel);

        // New devices are announced as they are found.
        await Task.Delay(SearchTime, cancel);
        await connection.AskAsync("StopScanning", null, cancel);
        await connection.AskAsync("RequestDeviceList", null, cancel);
        return connection.Motors.DistinctBy(m => m.DeviceIndex).Select(m => m.Device).ToList();
    }

    protected override async Task VibrateAsync(int strength, TimeSpan length, CancellationToken cancel)
    {
        if (strength == 0)
        {
            // If the connection is gone, Intiface has stopped everything by itself.
            if (Volatile.Read(ref _connection) is { IsOpen: true } open)
                await open.AskAsync("StopCmd", null, cancel);
            return;
        }

        var connection = await ConnectAsync(cancel);
        var motors = connection.Motors;
        if (motors.Count == 0)
            throw new DeviceMissingException("No device that can vibrate");

        await Task.WhenAll(motors.Select(m => connection.AskAsync("OutputCmd", new Dictionary<string, object>
        {
            ["DeviceIndex"] = m.DeviceIndex,
            ["FeatureIndex"] = m.FeatureIndex,
            ["Command"] = new { Vibrate = new { Value = ToSteps(strength, m.Steps) } }
        }, cancel)));
    }

    private async Task<Connection> ConnectAsync(CancellationToken cancel)
    {
        await _connecting.WaitAsync(cancel);
        try
        {
            if (_connection is { IsOpen: true } open)
                return open;

            _connection?.Dispose();
            _connection = null;
            if (HomeAddress.Read(address(), UsualPort) is not { } home)
                throw new DeviceMissingException("No address");

            var connection = new Connection();
            try
            {
                await connection.OpenAsync(new Uri($"ws://{home}"), cancel);
            }
            catch (Exception e)
            {
                connection.Dispose();
                if (e is WebSocketException or HttpRequestException or IOException)
                    throw new DeviceMissingException("Intiface didn't answer");
                throw;
            }

            return _connection = connection;
        }
        finally
        {
            _connecting.Release();
        }
    }

    /// <summary>Ends the connection. Intiface then stops every device that it drove for us.</summary>
    public override void LetGo() => Interlocked.Exchange(ref _connection, null)?.Dispose();

    public override void Dispose()
    {
        base.Dispose();
        LetGo();
    }

    private sealed class Connection : IDisposable
    {
        private readonly ClientWebSocket _socket = new();
        private readonly CancellationTokenSource _closed = new();
        private readonly SemaphoreSlim _sending = new(1);
        private readonly ConcurrentDictionary<uint, TaskCompletionSource> _waiting = new();
        private volatile IReadOnlyList<Motor> _motors = [];
        private Timer? _ping;
        private int _number;

        public IReadOnlyList<Motor> Motors => _motors;
        public bool IsOpen => _socket.State == WebSocketState.Open && !_closed.IsCancellationRequested;

        public async Task OpenAsync(Uri url, CancellationToken cancel)
        {
            _socket.Options.Proxy = null;
            await _socket.ConnectAsync(url, cancel);
            _ = ReceiveAsync();
            await AskAsync("RequestServerInfo", new Dictionary<string, object>
            {
                ["ClientName"] = "Gantry", ["ProtocolVersionMajor"] = 4, ["ProtocolVersionMinor"] = 0
            }, cancel);
            await AskAsync("RequestDeviceList", null, cancel);
        }

        /// <summary>Sends an order and waits until it is confirmed.</summary>
        public async Task AskAsync(string kind, Dictionary<string, object>? fields, CancellationToken cancel)
        {
            var id = (uint)Interlocked.Increment(ref _number);
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _waiting[id] = done;
            try
            {
                if (_closed.IsCancellationRequested)
                    throw new DeviceMissingException("Intiface is gone");

                fields ??= [];
                fields["Id"] = id;
                var text = JsonSerializer.SerializeToUtf8Bytes(new[] { new Dictionary<string, object> { [kind] = fields } });
                using var either = CancellationTokenSource.CreateLinkedTokenSource(cancel, _closed.Token);

                // Only one may send at a time. A send that is broken off breaks the connection too, which is right here.
                await _sending.WaitAsync(either.Token);
                try
                {
                    await _socket.SendAsync(text, WebSocketMessageType.Text, true, either.Token);
                }
                finally
                {
                    _sending.Release();
                }

                await done.Task.WaitAsync(either.Token);
            }
            finally
            {
                _waiting.TryRemove(id, out _);
            }
        }

        private async Task ReceiveAsync()
        {
            var buffer = new byte[16 * 1024];
            using var message = new MemoryStream();
            try
            {
                while (true)
                {
                    var part = await _socket.ReceiveAsync(buffer.AsMemory(), _closed.Token);
                    if (part.MessageType == WebSocketMessageType.Close || message.Length + part.Count > MaxMessage)
                        break;

                    message.Write(buffer, 0, part.Count);
                    if (!part.EndOfMessage)
                        continue;

                    using (var json = JsonDocument.Parse(message.GetBuffer().AsMemory(0, (int)message.Length)))
                    {
                        Read(json.RootElement);
                    }

                    message.SetLength(0);
                }
            }
            catch (Exception)
            {
                // Whatever it is, this connection can't be trusted any more.
            }

            Dispose();
        }

        private void Read(JsonElement messages)
        {
            if (messages.ValueKind != JsonValueKind.Array)
                return;

            foreach (var message in messages.EnumerateArray().Where(m => m.ValueKind == JsonValueKind.Object))
            {
                foreach (var kind in message.EnumerateObject().Where(k => k.Value.ValueKind == JsonValueKind.Object))
                {
                    if (kind.Name == "DeviceList")
                        _motors = ReadMotors(kind.Value);
                    else if (kind.Name == "ServerInfo")
                        StartPing(GetNumber(kind.Value, "MaxPingTime") ?? 0);

                    // Number 0 is for messages that nobody asked for.
                    if (GetNumber(kind.Value, "Id") is not (> 0 and <= uint.MaxValue and var id) || !_waiting.TryGetValue((uint)id, out var waiting))
                        continue;

                    if (kind.Name == "Error")
                        waiting.TrySetException(new DeviceMissingException("Intiface refused"));
                    else
                        waiting.TrySetResult();
                }
            }
        }

        // If the pings stay out, Intiface stops everything.
        private void StartPing(long most)
        {
            if (most <= 0 || _ping != null)
                return;

            var time = TimeSpan.FromMilliseconds(Math.Clamp(most / 2, 10, 60_000));
            _ping = new Timer(_ => Ping(), null, time, time);
        }

        private async void Ping()
        {
            try
            {
                await AskAsync("Ping", null, _closed.Token);
            }
            catch (Exception)
            {
                // The connection ends by itself then.
            }
        }

        internal static IReadOnlyList<Motor> ReadMotors(JsonElement list)
        {
            var motors = new List<Motor>();
            foreach (var device in Items(list, "Devices"))
            {
                if (GetNumber(device, "DeviceIndex") is not (>= 0 and <= uint.MaxValue and var index))
                    continue;

                var name = GetText(device, "DeviceDisplayName") ?? GetText(device, "DeviceName") ?? "?";
                foreach (var feature in Items(device, "DeviceFeatures"))
                {
                    if (GetNumber(feature, "FeatureIndex") is not (>= 0 and <= uint.MaxValue and var number)
                        || !feature.TryGetProperty("Output", out var output) || output.ValueKind != JsonValueKind.Object
                        || !output.TryGetProperty("Vibrate", out var vibrate) || vibrate.ValueKind != JsonValueKind.Object
                        || !vibrate.TryGetProperty("Value", out var range) || range.ValueKind != JsonValueKind.Array || range.GetArrayLength() != 2
                        || !range[0].TryGetInt32(out var least) || !range[1].TryGetInt32(out var most) || least != 0 || most <= 0)
                    {
                        continue;
                    }

                    motors.Add(new Motor(name.Length > MaxName ? name[..MaxName] : name, (uint)index, (uint)number, most));
                }
            }

            return motors.Take(MaxMotors).ToList();
        }

        private static IEnumerable<JsonElement> Items(JsonElement parent, string name)
            => parent.TryGetProperty(name, out var items) && items.ValueKind == JsonValueKind.Object
                ? items.EnumerateObject().Select(i => i.Value).Where(v => v.ValueKind == JsonValueKind.Object)
                : [];

        private static string? GetText(JsonElement parent, string name)
            => parent.TryGetProperty(name, out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null;

        private static long? GetNumber(JsonElement parent, string name)
            => parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : null;

        public void Dispose()
        {
            // The socket can still be in use on another thread, which then ends with an exception.
            _closed.Cancel();
            _ping?.Dispose();
            _socket.Dispose();
            foreach (var waiting in _waiting.Values)
            {
                waiting.TrySetException(new DeviceMissingException("Intiface is gone"));
            }
        }
    }
}
