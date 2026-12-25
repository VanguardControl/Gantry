// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using Serilog;
using SS14.Launcher.Models.Data;

namespace SS14.Launcher.Utility;

/// <summary>
/// Gives a window the class "ReducedMotion" while the system or the launcher's own setting asks for it.
/// Every animation in the theme is limited to windows without that class.
/// </summary>
public static class ReducedMotion
{
    public const string ClassName = "ReducedMotion";

    private static Task<bool>? _systemAsks;

    public static void Follow(Window window, DataManager cfg)
    {
        var systemAsks = false;

        void Update()
        {
            if (systemAsks || cfg.GetCVar(CVars.ReducedMotion))
                window.Classes.Add(ClassName);
            else
                window.Classes.Remove(ClassName);
        }

        cfg.GetCVarEntry(CVars.ReducedMotion).PropertyChanged += (_, _) => Update();
        Update();

        // Asking can mean starting another program, so the window doesn't wait for it.
        _systemAsks ??= Task.Run(ReadFromSystem);
        _systemAsks.ContinueWith(task => Dispatcher.UIThread.Post(() =>
        {
            systemAsks = task.Result;
            Update();
        }), TaskContinuationOptions.OnlyOnRanToCompletion);
    }

    private static bool ReadFromSystem()
    {
        try
        {
            if (OperatingSystem.IsWindows())
                return SystemParametersInfoW(SpiGetClientAreaAnimation, 0, out var animations, 0) && animations == 0;

            if (OperatingSystem.IsMacOS())
                return Ask("defaults", "read com.apple.universalaccess reduceMotion") == "1";

            if (OperatingSystem.IsLinux())
                return Ask("gsettings", "get org.gnome.desktop.interface enable-animations") == "false";
        }
        catch (Exception e)
        {
            // Other desktops don't have the program or the setting.
            Log.Debug(e, "Could not ask the system about reduced motion");
        }

        return false;
    }

    private static string Ask(string program, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        });

        if (process == null || !process.WaitForExit(TimeSpan.FromSeconds(2)))
            return "";

        return process.StandardOutput.ReadToEnd().Trim();
    }

    private const uint SpiGetClientAreaAnimation = 0x1042;

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool SystemParametersInfoW(uint action, uint param, out int value, uint update);
}
