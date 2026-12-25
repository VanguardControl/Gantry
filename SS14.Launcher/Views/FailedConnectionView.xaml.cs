// SPDX-License-Identifier: AGPL-3.0-or-later

using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace SS14.Launcher.Views;

public sealed partial class FailedConnectionView : UserControl
{
    public FailedConnectionView()
    {
        InitializeComponent();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        // The Cancel button had the keyboard until now, and it is gone.
        if (change.Property == IsVisibleProperty && IsVisible)
            Dispatcher.UIThread.Post(() => (RetryButton.IsVisible ? RetryButton : BackButton).Focus());
    }
}
