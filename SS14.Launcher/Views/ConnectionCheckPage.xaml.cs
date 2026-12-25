// SPDX-License-Identifier: AGPL-3.0-or-later

using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace SS14.Launcher.Views;

public sealed partial class ConnectionCheckPage : UserControl
{
    public ConnectionCheckPage()
    {
        InitializeComponent();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        // The button that opened this had the keyboard, and it is gone.
        if (change.Property == IsVisibleProperty && IsVisible)
            Dispatcher.UIThread.Post(() => BackButton.Focus());
    }
}
