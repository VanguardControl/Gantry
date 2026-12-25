// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace SS14.Launcher.Views;

/// <summary>
/// Moves the keyboard into a message that opens over the window, keeps it out of the screens below,
/// and puts it back where it was afterwards.
/// </summary>
public static class OverlayFocus
{
    public static void Watch(Panel overlays, Control below)
    {
        IInputElement? before = null;

        foreach (var overlay in overlays.Children)
        {
            overlay.PropertyChanged += (_, change) =>
            {
                if (change.Property == Visual.IsVisibleProperty)
                    Dispatcher.UIThread.Post(Update);
            };
        }

        Update();

        void Update()
        {
            var open = overlays.Children.LastOrDefault(o => o.IsVisible);
            var focusManager = TopLevel.GetTopLevel(overlays)?.FocusManager;

            if (open == null)
            {
                KeyboardNavigation.SetTabNavigation(below, KeyboardNavigationMode.Continue);
                (before as InputElement)?.Focus();
                before = null;
                return;
            }

            // Focus that is already inside an overlay is lost with it, so only remember one from below.
            if (focusManager?.GetFocusedElement() is Visual focused && below.IsVisualAncestorOf(focused))
                before = (IInputElement) focused;

            KeyboardNavigation.SetTabNavigation(below, KeyboardNavigationMode.None);
            open.GetVisualDescendants()
                .OfType<InputElement>()
                .FirstOrDefault(e => e is Button { IsEffectivelyEnabled: true, IsEffectivelyVisible: true })
                ?.Focus();
        }
    }
}
