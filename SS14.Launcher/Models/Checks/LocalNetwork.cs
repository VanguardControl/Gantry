// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Linq;
using System.Net.NetworkInformation;

namespace SS14.Launcher.Models.Checks;

/// <summary>What the system knows about this PC's network. Nothing is sent for it.</summary>
public static class LocalNetwork
{
    private static readonly string[] VpnWords = ["vpn", "wireguard", "wintun", "tap-windows", "openvpn", "nordlynx", "tailscale", "zerotier"];

    public static NetworkResult Look()
    {
        try
        {
            var hasVpn = NetworkInterface.GetAllNetworkInterfaces()
                .Any(a => a.OperationalStatus == OperationalStatus.Up && LooksLikeVpn(a.NetworkInterfaceType, a.Name, a.Description));

            return new NetworkResult(NetworkInterface.GetIsNetworkAvailable(), hasVpn);
        }
        catch (NetworkInformationException)
        {
            // Then the tests have to tell.
            return new NetworkResult(true, false);
        }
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
