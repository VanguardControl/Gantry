// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Security.Cryptography;

namespace SS14.Launcher.Models.Reports;

/// <summary>
/// A random number for one try to join. It is in the history on this PC and in every report about that try, so a player and the staff can
/// tell which one they are talking about. It says nothing about the player.
/// </summary>
public static class JoinNumber
{
    // Without the letters and digits that are easily mixed up when somebody reads them out.
    internal const string Letters = "23456789ABCDEFGHJKMNPQRSTVWXYZ";

    public static string Create()
        => $"{RandomNumberGenerator.GetString(Letters, 4)}-{RandomNumberGenerator.GetString(Letters, 4)}";
}
