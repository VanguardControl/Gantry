// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Linq;

namespace SS14.Launcher.Models.Alerts;

/// <summary>
/// Shows a short message with the system's own means. Always without a sound, and never by flashing something.
/// </summary>
public interface IDesktopAlerts
{
    /// <summary>Whether this system can show one.</summary>
    bool IsSupported { get; }

    /// <summary>Whether something fills the screen that shouldn't be disturbed, as far as the system tells.</summary>
    bool IsScreenTaken { get; }

    /// <param name="window">The launcher's window, which Windows wants to know.</param>
    void Show(IntPtr window, string title, string text);
}

public static class DesktopAlerts
{
    public static IDesktopAlerts Create()
    {
        return OperatingSystem.IsWindows() ? new WindowsAlerts()
            : OperatingSystem.IsLinux() ? new LinuxAlerts()
            : new NoAlerts();
    }

    /// <summary>
    /// Makes one short line. The name of a server comes from the server, so it can hold anything.
    /// </summary>
    public static string Clean(string text, int length)
    {
        var line = string.Concat(text.Select(c => char.IsControl(c) ? ' ' : c)).Trim();
        if (line.Length <= length)
            return line;

        // Not between the two halves of a character.
        var end = char.IsHighSurrogate(line[length - 2]) ? length - 2 : length - 1;
        return line[..end] + "…";
    }
}

/// <summary>For macOS, where nobody could test it.</summary>
public sealed class NoAlerts : IDesktopAlerts
{
    public bool IsSupported => false;
    public bool IsScreenTaken => false;

    public void Show(IntPtr window, string title, string text)
    {
    }
}
