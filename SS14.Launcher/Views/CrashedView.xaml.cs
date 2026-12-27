// SPDX-License-Identifier: AGPL-3.0-or-later

using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace SS14.Launcher.Views;

public sealed partial class CrashedView : UserControl
{
    public CrashedView()
    {
        InitializeComponent();

        // The button that stopped the countdown goes away with it.
        StopButton.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && !StopButton.IsVisible)
                FocusFirst();
        };
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsVisibleProperty || change.Property == DataContextProperty)
            FocusFirst();
    }

    // A stray key may stop the countdown, but it must not start a game.
    private void FocusFirst() => Dispatcher.UIThread.Post(() =>
    {
        if (IsVisible)
            (StopButton.IsVisible ? StopButton : CheckButton.IsVisible ? CheckButton : BackButton).Focus();
    });
}
