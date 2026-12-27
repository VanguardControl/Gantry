// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SS14.Launcher.Models.Devices;

/// <summary>
/// Toys that are connected to the Lovense Remote app, on a phone in the same network or on this PC. Written from Lovense's public description of the
/// Standard API, "By local application". All toys that can vibrate get the same.
/// </summary>
public sealed class LovenseDevice : VibratingDevice
{
    /// <summary>The port of the app on a PC.</summary>
    public const int UsualPort = 30010;

    // The app wants more than one second. So if Gantry dies, a toy goes on for up to two seconds.
    private const int OrderSeconds = 2;

    // An order can take two seconds to arrive. After this many milliseconds the last one has ended.
    private const int OverForSure = 5000;
    private const int Steps = 20;
    private const string Domain = ".lovense.club";
    private const int MaxAnswer = 256 * 1024;
    private const int MaxToys = 20;
    private const int MaxName = 40;

    private readonly Func<string?> _address;
    private readonly Func<long> _clock;
    private readonly HttpClient _http;
    private readonly Lock _lock = new();
    private int _level;
    private long _ordered;

    // Where the last order went. A stop has to go there too, whatever was typed in since.
    private HomeAddress? _used;

    /// <param name="address">What the player typed in, asked each time.</param>
    /// <param name="handler">Tests answer in place of the app.</param>
    /// <param name="clock">Milliseconds. Tests have their own.</param>
    public LovenseDevice(Func<string?> address, HttpMessageHandler? handler = null, Func<long>? clock = null)
    {
        _address = address;
        _clock = clock ?? (() => Environment.TickCount64);
        // A client of its own, because the usual one writes to the log.
        _http = new HttpClient(handler ?? MakeHandler())
        {
            Timeout = TimeSpan.FromSeconds(5), MaxResponseContentBufferSize = MaxAnswer
        };
        // The app shows this name.
        _http.DefaultRequestHeaders.Add("X-platform", "Gantry");
    }

    public override string Id => "lovense";
    public override bool IsAdult => true;

    private static SocketsHttpHandler MakeHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ConnectCallback = async (context, cancel) =>
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(GetTarget(context.DnsEndPoint), cancel);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
    };

    /// <summary>
    /// Back from the name in the certificate to the address that the player typed in. No DNS server is asked, so none can lead somewhere else.
    /// </summary>
    internal static IPEndPoint GetTarget(DnsEndPoint name)
    {
        var address = name.Host.EndsWith(Domain, StringComparison.Ordinal) ? name.Host[..^Domain.Length].Replace('-', '.') : null;
        return HomeAddress.Read(address, name.Port) is { } home
            ? new IPEndPoint(home.Ip, home.Port)
            : throw new DeviceMissingException("Not an address at home");
    }

    /// <summary>
    /// The app's certificate is for names like 192-168-1-20.lovense.club. The connection goes to the address itself, see <see cref="GetTarget"/>.
    /// </summary>
    internal static Uri GetUrl(HomeAddress address) => new($"https://{address.Ip.ToString().Replace('.', '-')}{Domain}:{address.Port}/command");

    protected override async Task<IReadOnlyList<string>> FindAsync(CancellationToken cancel)
    {
        using var answer = await SendAsync(GetAddress(), new { command = "GetToys" }, cancel);

        // The list is a text with JSON of its own in it.
        if (!answer.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
            || !data.TryGetProperty("toys", out var toys) || toys.ValueKind != JsonValueKind.String)
        {
            throw new DeviceMissingException("No list of toys");
        }

        using var list = JsonDocument.Parse(toys.GetString()!);
        if (list.RootElement.ValueKind != JsonValueKind.Object)
            throw new DeviceMissingException("No list of toys");

        return list.RootElement.EnumerateObject()
            .Where(t => t.Value.ValueKind == JsonValueKind.Object && IsConnected(t.Value))
            .Take(MaxToys)
            .Select(t => NameOf(t.Value))
            .ToList();
    }

    private static bool IsConnected(JsonElement toy) => toy.TryGetProperty("status", out var status) && status.ToString() == "1";

    private static string NameOf(JsonElement toy)
    {
        var name = toy.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : "?";
        return name.Length > MaxName ? name[..MaxName] : name;
    }

    protected override async Task VibrateAsync(int strength, TimeSpan length, CancellationToken cancel)
    {
        var level = ToSteps(strength, Steps);
        var now = _clock();
        if (level == 0)
        {
            await StopToysAsync(now, cancel);
            return;
        }

        var address = GetAddress();
        lock (_lock)
        {
            // The last order is still good for this part. Each new one would interrupt the toy for a moment.
            if (level == _level && address == _used && _ordered + OrderSeconds * 1000 >= now + length.TotalMilliseconds)
                return;

            (_level, _ordered, _used) = (level, now, address);
        }

        try
        {
            using var answer = await SendAsync(
                address, new { command = "Function", action = $"Vibrate:{level}", timeSec = OrderSeconds, apiVer = 1 }, cancel);
        }
        catch
        {
            lock (_lock)
            {
                _level = 0;
            }

            throw;
        }
    }

    private async Task StopToysAsync(long now, CancellationToken cancel)
    {
        HomeAddress? address;
        long ordered;
        lock (_lock)
        {
            _level = 0;
            (address, ordered) = (_used, _ordered);
        }

        // No toy was ever told to do something.
        if (address == null)
            return;

        try
        {
            using var answer = await SendAsync(address, new { command = "Function", action = "Stop", timeSec = 0, apiVer = 1 }, cancel);
        }
        catch (Exception) when (now - ordered > OverForSure)
        {
            // Every order ends by itself, so the last one is over even if the app is gone.
        }

        lock (_lock)
        {
            if (_level == 0)
                _used = null;
        }
    }

    private HomeAddress GetAddress() => HomeAddress.Read(_address(), UsualPort) ?? throw new DeviceMissingException("No address");

    private async Task<JsonDocument> SendAsync(HomeAddress address, object order, CancellationToken cancel)
    {
        try
        {
            // Not chunked, because small web servers don't always understand that.
            using var content = new StringContent(JsonSerializer.Serialize(order), null, "application/json");
            using var response = await _http.PostAsync(GetUrl(address), content, cancel);
            response.EnsureSuccessStatusCode();
            var answer = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancel));
            if (answer.RootElement.ValueKind == JsonValueKind.Object && answer.RootElement.TryGetProperty("code", out var code)
                && code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out var number) && number == 200)
            {
                return answer;
            }

            answer.Dispose();
            throw new DeviceMissingException("The app refused");
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or IOException or SocketException)
        {
            throw new DeviceMissingException("The app didn't answer");
        }
    }

    public override void Dispose()
    {
        base.Dispose();
        _http.Dispose();
    }
}
