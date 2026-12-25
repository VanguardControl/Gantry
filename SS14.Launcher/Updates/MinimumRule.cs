// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;

namespace SS14.Launcher.Updates;

/// <summary>
/// A minimum version locks out everybody below it, so there has to be a way up for every player. The release tool and the
/// workflows check this. The launcher itself doesn't need it.
/// </summary>
public static class MinimumRule
{
    /// <summary>The platforms on which Gantry updates itself.</summary>
    public static readonly IReadOnlyList<LauncherPlatform> Platforms =
    [
        new("win-x64", "bin_x64/Gantry.exe"),
        new("linux-x64", "bin_x64/Gantry"),
        new("linux-arm64", "bin_arm64/Gantry")
    ];

    /// <summary>The minimum of a list that doesn't have one yet.</summary>
    public const string None = "0.0.0";

    /// <returns>What is wrong, or null if everybody can get to the minimum version.</returns>
    public static string? FindProblem(LauncherInfo info, UpdateRings? rings)
    {
        if (info.Minimum == None)
            return null;

        foreach (var platform in Platforms)
        {
            var isOpen = info.Versions.Any(v =>
                !VersionFolder.IsNewer(info.Minimum, v.Key)
                && v.Value.Packages!.ContainsKey(platform.Name)
                && rings?.Allows(v.Key, UpdateRing.Everyone) == true);

            if (!isOpen)
            {
                return $"The minimum is {info.Minimum}, but on {platform.Name} no version from {info.Minimum} on is open to everyone. "
                       + "Players below it could neither update nor join.";
            }
        }

        return null;
    }
}
