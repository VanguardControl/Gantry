// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace SS14.Launcher.Views;

/// <summary>
/// The menu on the left side of the window with the selected tab next to it.
/// Around the menu entries there is room for the logo, the Play button and the account.
/// </summary>
public sealed class NavTabs : TabControl
{
    public static readonly StyledProperty<object?> HeaderProperty =
        AvaloniaProperty.Register<NavTabs, object?>(nameof(Header));

    /// <summary>Comes right after the menu entries.</summary>
    public static readonly StyledProperty<object?> ExtraProperty =
        AvaloniaProperty.Register<NavTabs, object?>(nameof(Extra));

    /// <summary>Stays at the bottom.</summary>
    public static readonly StyledProperty<object?> FooterProperty =
        AvaloniaProperty.Register<NavTabs, object?>(nameof(Footer));

    public static readonly StyledProperty<bool> ShowContentProperty =
        AvaloniaProperty.Register<NavTabs, bool>(nameof(ShowContent), true);

    protected override Type StyleKeyOverride => typeof(TabControl);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        // Any control in here that gets the focus becomes the one Tab stops at instead of the menu entries.
        // For the Play button that means Tab goes in a circle, so point it back at the selected entry.
        if (change.Property == KeyboardNavigation.TabOnceActiveElementProperty && change.NewValue is not (null or TabItem))
            KeyboardNavigation.SetTabOnceActiveElement(this, ContainerFromIndex(SelectedIndex));
    }

    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public object? Extra
    {
        get => GetValue(ExtraProperty);
        set => SetValue(ExtraProperty, value);
    }

    public object? Footer
    {
        get => GetValue(FooterProperty);
        set => SetValue(FooterProperty, value);
    }

    public bool ShowContent
    {
        get => GetValue(ShowContentProperty);
        set => SetValue(ShowContentProperty, value);
    }
}
