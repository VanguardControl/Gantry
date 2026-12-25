// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Serilog;
using SS14.Launcher.Utility;
using SS14.Launcher.ViewModels;

namespace SS14.Launcher.Views;

public sealed partial class ConnectionCheckView : UserControl
{
    public ConnectionCheckView()
    {
        InitializeComponent();

        // On its own page, the check always has the keyboard. Each of these buttons takes the place of the other.
        foreach (var (part, button) in new (Control, Button)[] { (CancelButton, CancelButton), (ResultButtons, BackButton) })
        {
            part.PropertyChanged += (_, e) =>
            {
                if (e.Property == IsVisibleProperty && part.IsVisible && DataContext is ConnectionCheckViewModel { HasBack: true })
                    Dispatcher.UIThread.Post(() => button.Focus());
            };
        }
    }

    private async void CopyPressed(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not ConnectionCheckViewModel check || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
            return;

        try
        {
            await clipboard.SetTextAsync(check.ReportText);
        }
        catch (Exception e)
        {
            // Another program can hold the clipboard. The text is on the screen and can be selected.
            Log.Warning(e, "Unable to copy the result of the connection check");
            return;
        }

        await CopyButton.DisplayDoneMessage();
    }
}
