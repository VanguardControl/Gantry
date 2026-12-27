// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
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
    private const int Steps = 20;
    private const int MaxAnswer = 256 * 1024;
    private const int MaxToys = 20;
    private const int MaxName = 40;

    private readonly Func<string?> _address;
    private readonly Func<long> _clock;
    private readonly HttpClient _http;
    private readonly Lock _lock = new();
    private int _level;
    private long _ordered;

    /// <param name="address">What the player typed in, asked each time.</param>
    /// <param name="handler">Tests answer in place of the app.</param>
    /// <param name="clock">Milliseconds. Tests have their own.</param>
    public LovenseDevice(Func<string?> address, HttpMessageHandler? handler = null, Func<long>? clock = null)
    {
        _address = address;
        _clock = clock ?? (() => Environment.TickCount64);
        // A client of its own, because the usual one writes to the log.
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false })
        {
            Timeout = TimeSpan.FromSeconds(5), MaxResponseContentBufferSize = MaxAnswer
        };
        // The app shows this name.
        _http.DefaultRequestHeaders.Add("X-platform", "Gantry");
    }

    public override string Id => "lovense";
    public override bool IsAdult => true;

    /// <summary>
    /// The app's certificate is for names like 192-168-1-20.lovense.club, which lead back to that address.
    /// </summary>
    internal static Uri GetUrl(HomeAddress address) => new($"https://{address.Ip.ToString().Replace('.', '-')}.lovense.club:{address.Port}/command");

    public override async Task<IReadOnlyList<string>> LookAsync(CancellationToken cancel)
    {
        using var answer = await SendAsync(new { command = "GetToys" }, cancel);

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
        lock (_lock)
        {
            // The last order is still good for this part. Each new one would interrupt the toy for a moment.
            if (level > 0 && level == _level && _ordered + OrderSeconds * 1000 >= now + length.TotalMilliseconds)
                return;

            (_level, _ordered) = (level, now);
        }

        try
        {
            using var answer = await SendAsync(
                level == 0
                    ? new { command = "Function", action = "Stop", timeSec = 0, apiVer = 1 }
                    : new { command = "Function", action = $"Vibrate:{level}", timeSec = OrderSeconds, apiVer = 1 }, cancel);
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

    private async Task<JsonDocument> SendAsync(object order, CancellationToken cancel)
    {
        if (HomeAddress.Read(_address(), UsualPort) is not { } address)
            throw new DeviceMissingException("No address");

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
        catch (Exception e) when (e is HttpRequestException or JsonException or IOException)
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
