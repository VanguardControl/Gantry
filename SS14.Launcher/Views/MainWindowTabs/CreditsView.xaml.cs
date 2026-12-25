// SPDX-License-Identifier: AGPL-3.0-or-later

using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace SS14.Launcher.Views.MainWindowTabs;

public sealed partial class CreditsView : UserControl
{
    public CreditsView()
    {
        InitializeComponent();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        // The button that opened this page is gone, so the keyboard has to go somewhere.
        if (change.Property == IsVisibleProperty && IsVisible)
            Dispatcher.UIThread.Post(() => BackButton.Focus());
    }
}
