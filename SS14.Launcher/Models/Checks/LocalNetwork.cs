// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace SS14.Launcher.Models.Checks;

/// <summary>What the system knows about this PC's network, and the way to its own router.</summary>
public static class LocalNetwork
{
    private static readonly string[] VpnWords = ["vpn", "wireguard", "wintun", "tap-windows", "openvpn", "nordlynx", "tailscale", "zerotier"];

    public static NetworkResult Look()
    {
        try
        {
            var hasVpn = NetworkInterface.GetAllNetworkInterfaces()
                .Any(a => a.OperationalStatus == OperationalStatus.Up && LooksLikeVpn(a.NetworkInterfaceType, a.Name, a.Description));

            bool? isWifi = FindWayOut() is var (adapter, _) ? adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 : null;
            return new NetworkResult(NetworkInterface.GetIsNetworkAvailable(), hasVpn, isWifi);
        }
        catch (NetworkInformationException)
        {
            // Then the tests have to tell.
            return new NetworkResult(true, false);
        }
    }

    /// <summary>The adapter that leads to a router, and that router. A VPN lies on top of it, so it doesn't count.</summary>
    private static (NetworkInterface Adapter, IPAddress Router)? FindWayOut()
    {
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up
                || adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel
                || LooksLikeVpn(adapter.NetworkInterfaceType, adapter.Name, adapter.Description))
            {
                continue;
            }

            var router = adapter.GetIPProperties().GatewayAddresses
                .Select(g => g.Address)
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
            if (router != null)
                return (adapter, router);
        }

        return null;
    }

    private const int Pings = 10;
    private static readonly TimeSpan PingInterval = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan PingWait = TimeSpan.FromSeconds(1);

    /// <summary>Pings the player's own router for two seconds. Null if there is none, or the system doesn't let us.</summary>
    public static async Task<RouterResult?> AskRouterAsync(CancellationToken cancel)
    {
        try
        {
            if (FindWayOut() is not var (_, router))
                return null;

            var answers = new Task<int?>[Pings];
            for (var i = 0; i < Pings; i++)
            {
                answers[i] = PingAsync(router);
                await Task.Delay(PingInterval, cancel);
            }

            return Summarize(await Task.WhenAll(answers));
        }
        // Linux doesn't let everybody ping.
        catch (Exception e) when (e is NetworkInformationException or PingException or PlatformNotSupportedException or SocketException)
        {
            return null;
        }
    }

    private static async Task<int?> PingAsync(IPAddress router)
    {
        using var ping = new Ping();
        var reply = await ping.SendPingAsync(router, (int)PingWait.TotalMilliseconds);
        return reply.Status == IPStatus.Success ? (int)reply.RoundtripTime : null;
    }

    internal static RouterResult Summarize(IReadOnlyList<int?> answers)
    {
        var times = answers.OfType<int>().Order().ToList();
        return new RouterResult(answers.Count, answers.Count - times.Count,
            times.Count == 0 ? 0 : times[times.Count / 2], times.Count == 0 ? 0 : times[^1]);
    }

    internal static bool LooksLikeVpn(NetworkInterfaceType type, string name, string description)
    {
        // Windows has tunnels of its own for IPv6, which are no VPN.
        if (description.Contains("Teredo", StringComparison.OrdinalIgnoreCase) || description.Contains("ISATAP", StringComparison.OrdinalIgnoreCase))
            return false;

        return type == NetworkInterfaceType.Ppp
               || VpnWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase) || description.Contains(w, StringComparison.OrdinalIgnoreCase))
               || (OperatingSystem.IsLinux() && (name.StartsWith("tun", StringComparison.Ordinal) || name.StartsWith("wg", StringComparison.Ordinal)));
    }
}
