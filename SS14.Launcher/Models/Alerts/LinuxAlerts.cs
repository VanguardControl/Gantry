// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using Serilog;

namespace SS14.Launcher.Models.Alerts;

/// <summary>
/// Uses <c>notify-send</c>, which most desktops have. Without it there are no alerts.
/// </summary>
[SupportedOSPlatform("linux")]
public sealed class LinuxAlerts : IDesktopAlerts
{
    private const string Program = "notify-send";

    private readonly string? _path = (Environment.GetEnvironmentVariable("PATH") ?? "")
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
        .Select(folder => Path.Combine(folder, Program))
        .FirstOrDefault(File.Exists);

    public bool IsSupported => _path != null;

    /// <summary>The desktops don't tell. They hold messages back themselves while something fills the screen.</summary>
    public bool IsScreenTaken => false;

    public void Show(IntPtr window, string title, string text)
    {
        if (_path == null)
            return;

        try
        {
            using var process = Process.Start(new ProcessStartInfo(_path, MakeArguments(title, text)) { UseShellExecute = false });
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            Log.Warning(e, "Unable to show an alert");
        }
    }

    internal static string[] MakeArguments(string title, string text)
    {
        return
        [
            "--app-name=Gantry",
            "--hint=boolean:suppress-sound:true",
            // What follows are never options, whatever a server calls itself.
            "--",
            DesktopAlerts.Clean(title, 100),
            // The text may hold markup, the title may not.
            DesktopAlerts.Clean(text, 250).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
        ];
    }
}
