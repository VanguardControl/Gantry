// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using Avalonia;
using Avalonia.Controls;
using SS14.Launcher.Localization;

namespace SS14.Launcher.Views;

/// <summary>A check box that says On or Off next to its square.</summary>
public sealed class OnOffBox : CheckBox
{
    public OnOffBox()
    {
        UpdateText();
    }

    protected override Type StyleKeyOverride => typeof(CheckBox);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsCheckedProperty)
            UpdateText();
    }

    private void UpdateText()
    {
        Content = LocalizationManager.Instance.GetString(IsChecked == true ? "gantry-settings-on" : "gantry-settings-off");
    }
}
