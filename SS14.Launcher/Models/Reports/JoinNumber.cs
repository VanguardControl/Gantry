// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Security.Cryptography;
using System.Text;

namespace SS14.Launcher.Models.Reports;

/// <summary>
/// A random number for one try to join. It is in the history on this PC and in every report about that try, so a player and the staff can
/// tell which one they are talking about. It says nothing about the player. "The number" in CONNECTION_CHECK.md says how it gets to the server.
/// </summary>
public static class JoinNumber
{
    // Without the letters and digits that are easily mixed up when somebody reads them out.
    internal const string Letters = "23456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>The game finds the number of its try in this environment variable.</summary>
    public const string Variable = "GANTRY_JOIN_NUMBER";

    /// <summary>
    /// The number as the eight bytes that the first packet to a server has for an identifier. Usually that is a hash of the network card.
    /// </summary>
    public static byte[] ToIdentifier(string number)
    {
        var letters = Encoding.ASCII.GetBytes(number.Replace("-", ""));
        return letters.Length == 8 ? letters : throw new ArgumentException("Not a number of a try", nameof(number));
    }

    public static string Create()
        => $"{RandomNumberGenerator.GetString(Letters, 4)}-{RandomNumberGenerator.GetString(Letters, 4)}";
}
