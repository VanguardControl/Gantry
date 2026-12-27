// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Net;
using System.Net.Sockets;

namespace SS14.Launcher.Models.Devices;

/// <summary>
/// An address that the player typed in for a program that drives devices. Only this PC and the home network are allowed, so nothing about a device can
/// go out to the internet.
/// </summary>
public sealed record HomeAddress(IPAddress Ip, int Port)
{
    /// <returns>Null if it isn't an address of this PC or the home network.</returns>
    public static HomeAddress? Read(string? text, int usualPort)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text))
            return null;

        var parts = text.Split(':');
        var port = usualPort;
        if (parts.Length > 2 || (parts.Length == 2 && (!int.TryParse(parts[1], out port) || port is < 1 or > 65535)))
            return null;

        // Four numbers. .NET would also take a single one for an address.
        if (parts[0].Split('.').Length != 4 || !IPAddress.TryParse(parts[0], out var ip) || ip.AddressFamily != AddressFamily.InterNetwork)
            return null;

        var b = ip.GetAddressBytes();
        var isHome = b[0] is 10 or 127 || (b[0] == 172 && b[1] is >= 16 and < 32) || (b[0] == 192 && b[1] == 168);
        return isHome ? new HomeAddress(ip, port) : null;
    }

    public override string ToString() => $"{Ip}:{Port}";
}
