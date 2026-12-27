// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using SS14.Launcher.Errors;

namespace SS14.Launcher.Models.Checks;

/// <summary>
/// The result as text for the player to copy. Always in English, because staff read it. It is built only from the measured values, so no
/// address, name or token of the player can get into it.
/// </summary>
public static class CheckReport
{
    public static string Write(
        CheckResult result, CheckVerdict verdict, Uri server, ErrorCode? failure, DateTimeOffset time, string? number = null, string? compared = null)
    {
        var text = new StringBuilder();
        Line($"Gantry {LauncherVersion.Version?.ToString(3)} connection check, {time.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC");
        if (number != null)
            Line($"Number: {number}");
        Line($"System: {GetSystem()}");
        Line($"Server: {GetServer(server)}");
        if (failure != null)
            Line($"Failed join: {failure}");

        Line($"Result: {verdict}");
        var places = CheckPlaces.Look(result);
        Line($"Where: home {places.Home}, way {places.Way}, server {places.Server}");
        if (compared != null)
            Line(compared);
        Line("");
        Line($"Network: {(result.Network is { } n ? $"{(n.IsConnected ? "connected" : "not connected")}{n.IsWifi switch { true => " over Wi-Fi", false => " by cable", _ => "" }}, VPN {(n.HasVpn ? "yes" : "no")}" : NotTested)}");
        Line($"Router: {(result.Router is { } r ? r.HasAnswer
            ? $"{r.Count - r.Lost} of {r.Count} answered, median {r.MedianMilliseconds} ms, slowest {r.SlowestMilliseconds} ms"
            : "no answer" : NotTested)}");
        Line($"Server name: {(result.Name is { } name ? $"{name.State}{(name.HasIPv4 ? ", IPv4" : "")}{(name.HasIPv6 ? ", IPv6" : "")}" : NotTested)}");
        Line($"Account service: {Describe(result.Account)}");
        Line($"Server list: {Describe(result.Hub)}");
        Line($"Server web port: {Describe(result.Server)}");
        Line($"Game port: {Describe(result.Port)}");
        Line($"File channel: {(result.Files is { } f ? $"{f.State}{Status(f.HttpStatus)}, at the usual address" : NotTested)}");
        Line($"Line: {(result.Line is { } l
            ? $"{l.Count - l.Lost} of {l.Count} answered through the {(l.ThroughGamePort ? "game port" : "web port")}, median {l.MedianMilliseconds} ms, slowest {l.SlowestMilliseconds} ms"
            : NotTested)}");
        if (result.ClockOff is { } off && off.Duration() > TimeSpan.FromMinutes(1))
            Line($"Clock: off by {(int)off.TotalMinutes} min");

        return text.ToString().TrimEnd();

        void Line(string line) => text.Append(line).Append('\n');
    }

    private const string NotTested = "not tested";

    private static string Status(int status) => status == 0 ? "" : $" (HTTP {status})";

    private static string Describe(WebResult? web)
        => web == null ? NotTested : $"{web.State}{Status(web.HttpStatus)}{(web.HasAnswer ? $", {web.Milliseconds} ms" : "")}";

    private static string Describe(PortResult? port)
    {
        if (port == null)
            return NotTested;

        var text = $"{port.State}, {port.Questions} {(port.Questions == 1 ? "question" : "questions")}";
        if (port.WaitMinutes > 0)
            text += $", told to wait {port.WaitMinutes} min";
        if (port.SecondPort is { } second)
            text += $", second port {(second ? "answered" : "silent")}";
        if (port.BusySeconds is { } busy)
            text += string.Create(CultureInfo.InvariantCulture, $", main thread {busy:0.0} s behind");
        return text;
    }

    internal static string GetSystem()
    {
        var name = OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : "Linux";
        return $"{name} {Environment.OSVersion.Version.ToString(3)} {RuntimeInformation.OSArchitecture}";
    }

    /// <summary>
    /// A server's public name. A number or a name inside a home network could be the player's own address, so those stay out.
    /// </summary>
    internal static string GetServer(Uri server)
    {
        var host = server.DnsSafeHost;
        if (IPAddress.TryParse(host, out _))
            return "given as a number";

        var end = host[(host.LastIndexOf('.') + 1)..].ToLowerInvariant();
        return end == host.ToLowerInvariant() || end is "local" or "lan" or "home" or "internal" or "arpa" or "localdomain"
            ? "in a local network"
            : $"{server.Scheme}://{host}{(server.IsDefaultPort ? "" : $":{server.Port}")}";
    }
}
