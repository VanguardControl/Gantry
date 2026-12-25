// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Microsoft.Win32;
using Serilog;

namespace SS14.Launcher.Utility;

/// <summary>
/// All font sizes of the theme, enlarged by the text size set in Windows.
/// Avalonia follows the display scaling by itself, but not that setting.
/// </summary>
public static class TextScale
{
    // The screens are laid out for text up to this size. Beyond it, lines would no longer fit.
    private const double Largest = 1.5;

    private static readonly Dictionary<string, double> Sizes = new()
    {
        // The first three are the names Avalonia's own theme uses.
        ["FontSizeSmall"] = 14,
        ["FontSizeNormal"] = 16,
        ["FontSizeLarge"] = 20,
        ["GantryFontSizeButton"] = 17,
        ["GantryFontSizeHeading"] = 21,
        ["GantryFontSizeHeadline"] = 24,
        ["GantryFontSizePlay"] = 27,
        ["GantryFontSizePercent"] = 83
    };

    public static void Apply(IResourceDictionary resources, double scale)
    {
        foreach (var (name, size) in Sizes)
        {
            resources[name] = size * Math.Clamp(scale, 1, Largest);
        }
    }

    public static double ReadFromSystem()
    {
        if (!OperatingSystem.IsWindows())
            return 1;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility", false);
            return key?.GetValue("TextScaleFactor") is int percent ? percent / 100d : 1;
        }
        catch (Exception e)
        {
            Log.Warning(e, "Could not read the text size set in Windows");
            return 1;
        }
    }
}
