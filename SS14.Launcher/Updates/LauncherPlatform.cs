// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.IO;
using System.Runtime.InteropServices;

namespace SS14.Launcher.Updates;

/// <param name="Name">The name in the signed file.</param>
/// <param name="Program">The path of the launcher inside a package.</param>
public sealed record LauncherPlatform(string Name, string Program)
{
    /// <summary>
    /// The platform of this program, or null if it can't update itself, such as on macOS.
    /// </summary>
    public static LauncherPlatform? Current { get; } = Find();

    private static LauncherPlatform? Find()
    {
        var architecture = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            _ => null
        };

        if (architecture == null)
            return null;

        if (OperatingSystem.IsWindows())
            return new LauncherPlatform($"win-{architecture}", Path.Combine($"bin_{architecture}", "Gantry.exe"));

        return OperatingSystem.IsLinux()
            ? new LauncherPlatform($"linux-{architecture}", Path.Combine($"bin_{architecture}", "Gantry"))
            : null;
    }
}
