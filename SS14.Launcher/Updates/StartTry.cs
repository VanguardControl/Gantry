// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.IO;
using SS14.Launcher.Errors;

namespace SS14.Launcher.Updates;

/// <summary>
/// This start, as the starter counts it. After two starts without a window it goes back to the previous version, so a start that
/// ends early for another reason has to be taken back. UPDATES.md says which ones those are.
/// </summary>
public sealed class StartTry(VersionFolder folder, string? name)
{
    public static StartTry Read()
    {
        var name = Environment.GetEnvironmentVariable(StarterVariables.Try);

        // Only meant for this start, and not for programs that we start.
        Environment.SetEnvironmentVariable(StarterVariables.Try, null);
        return new StartTry(new VersionFolder(LauncherPaths.DirVersions), name);
    }

    public void TakeBack()
    {
        try
        {
            if (!string.IsNullOrEmpty(name))
                folder.TakeBackTry(name);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"Unable to take back the start: {e}");
        }
    }

    /// <summary>
    /// Takes the start back if the error would have hit every other version just as well.
    /// </summary>
    public void Failed(ErrorCode code)
    {
        if (!MayBeFaultOfVersion(code, HasDisplay()))
            TakeBack();
    }

    internal static bool MayBeFaultOfVersion(ErrorCode code, bool hasDisplay)
    {
        // Full disks, missing rights, damaged or locked files.
        if (code.Area == ErrorCodes.IoOther.Area
            || code == ErrorCodes.DbOpenSettings
            || code == ErrorCodes.DbOpenContent
            || code == ErrorCodes.DbBusy
            || code == ErrorCodes.DbFull
            || code == ErrorCodes.DbCorrupt
            || code == ErrorCodes.DbCannotOpen
            || code == ErrorCodes.DbIoError
            || code == ErrorCodes.GenMissingRuntime)
        {
            return false;
        }

        return code != ErrorCodes.GenNoGraphics || hasDisplay;
    }

    private static bool HasDisplay()
    {
        return !OperatingSystem.IsLinux()
               || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))
               || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));
    }
}
