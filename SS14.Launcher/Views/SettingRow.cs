// SPDX-License-Identifier: AGPL-3.0-or-later

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;

namespace SS14.Launcher.Views;

/// <summary>One line of the settings: a name, what it does, and the control to change it.</summary>
public sealed class SettingRow : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<SettingRow, string?>(nameof(Title));

    public static readonly StyledProperty<string?> DescriptionProperty =
        AvaloniaProperty.Register<SettingRow, string?>(nameof(Description));

    /// <summary>What a screen reader says for the control, if the title doesn't say what it does.</summary>
    public static readonly StyledProperty<string?> ControlNameProperty =
        AvaloniaProperty.Register<SettingRow, string?>(nameof(ControlName));

    public string? ControlName
    {
        get => GetValue(ControlNameProperty);
        set => SetValue(ControlNameProperty, value);
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Description
    {
        get => GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        // "On" or "Open" alone means nothing to somebody who can't see the row.
        if ((change.Property == ContentProperty || change.Property == TitleProperty || change.Property == DescriptionProperty
             || change.Property == ControlNameProperty)
            && Content is Control control)
        {
            if ((ControlName ?? Title) is { } title)
                AutomationProperties.SetName(control, title);

            if (Description is { } description)
                AutomationProperties.SetHelpText(control, description);
        }
    }
}
