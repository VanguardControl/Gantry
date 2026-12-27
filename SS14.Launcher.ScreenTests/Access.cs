// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NUnit.Framework;
using SS14.Launcher.Views;

namespace SS14.Launcher.ScreenTests;

/// <summary>
/// What every screen has to keep to, so that it can be used with a screen reader and without a mouse. <see cref="ScreenTests.Check"/> looks at each
/// screen that is drawn, so a new screen is covered as soon as a test shows it.
/// </summary>
internal static class Access
{
    private const int MostStops = 150;

    public static void Check(Window window, string screen)
    {
        CheckNames(window, screen);
        CheckPictures(window, screen);
        CheckHeadings(window, screen);
        CheckKeyboard(window, screen);
    }

    /// <summary>Everything that Tab has to come to.</summary>
    public static bool IsStop(Control control) =>
        control is { Focusable: true, IsEffectivelyVisible: true, IsEffectivelyEnabled: true }
            and (Button or TextBox or ComboBox or TabItem or RangeBase or ListBoxItem or Expander or MenuItem)
        && KeyboardNavigation.GetIsTabStop(control)
        && control is not ScrollBar
        && control.FindAncestorOfType<ScrollBar>() == null;

    public static string Describe(Control control) =>
        $"{control.GetType().Name} {control.Name} in {control.FindAncestorOfType<UserControl>()?.GetType().Name}: {(control as ContentControl)?.Content}";

    private static IEnumerable<Control> Controls(Window window) => window.GetVisualDescendants().OfType<Control>();

    private static void CheckNames(Window window, string screen)
    {
        var nameless = Controls(window)
            .Where(IsStop)
            .Where(c => GetName(c) is var name && (string.IsNullOrWhiteSpace(name) || name.StartsWith("SS14.") || name.StartsWith("Avalonia.")))
            .Select(Describe);

        Assert.That(nameless, Is.Empty, $"Controls without a name on {screen}");
    }

    private static string? GetName(Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetName();

    /// <summary>A picture either has a name, or is marked as one that says nothing.</summary>
    private static void CheckPictures(Window window, string screen)
    {
        var nameless = Controls(window)
            .Where(c => c is Image or ProgressBar && c.IsEffectivelyVisible)
            // Inside a button, the button has the name.
            .Where(c => c.FindAncestorOfType<Button>() == null)
            .Where(c => AutomationProperties.GetAccessibilityView(c) != AccessibilityView.Raw && string.IsNullOrWhiteSpace(AutomationProperties.GetName(c)))
            .Select(Describe);

        Assert.That(nameless, Is.Empty, $"Pictures without a name on {screen}");
    }

    /// <summary>Screen readers jump from heading to heading, so each screen needs one.</summary>
    private static void CheckHeadings(Window window, string screen)
    {
        // The system reads out the title of a dialog.
        if (window is not MainWindow && !string.IsNullOrWhiteSpace(window.Title))
            return;

        var headings = Controls(window).OfType<TextBlock>().Where(b => b.IsEffectivelyVisible && AutomationProperties.GetHeadingLevel(b) > 0).ToList();
        Assert.That(headings, Is.Not.Empty, $"No heading on {screen}");
        Assert.That(headings.Where(h => string.IsNullOrWhiteSpace(h.Text)), Is.Empty, $"An empty heading on {screen}");
    }

    /// <summary>Goes around once with Tab, and puts everything back as it was.</summary>
    private static void CheckKeyboard(Window window, string screen)
    {
        var before = window.FocusManager?.GetFocusedElement();
        var scrolled = Controls(window).OfType<ScrollViewer>().Select(s => (Viewer: s, s.Offset)).ToList();

        // An open menu or message keeps the keyboard, so only what is in it counts.
        Visual? only = Controls(window).OfType<Popup>().FirstOrDefault(p => p.IsOpen)?.Child
                       ?? Controls(window).OfType<Panel>().FirstOrDefault(p => p.Name == "Overlays")?.Children.LastOrDefault(c => c.IsVisible);
        var stops = Controls(window).Where(c => IsStop(c) && c is not TabItem && (only == null || only.IsVisualAncestorOf(c))).ToList();
        var reached = new HashSet<object?>();
        for (var i = 0; i < MostStops && !stops.All(reached.Contains); i++)
        {
            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            reached.Add(window.FocusManager?.GetFocusedElement());
        }

        var missed = stops.Where(s => !reached.Contains(s)).Select(Describe).ToList();
        var seen = string.Join(", ", reached.Select(r => r is Control c ? Describe(c) : "nothing"));
        if (before is InputElement element)
            element.Focus();
        else
            window.FocusManager?.Focus(null);
        Dispatcher.UIThread.RunJobs();
        foreach (var (viewer, offset) in scrolled)
        {
            viewer.Offset = offset;
        }

        Assert.That(missed, Is.Empty, $"Tab doesn't come to these on {screen}. It came to: {seen}");
    }
}
