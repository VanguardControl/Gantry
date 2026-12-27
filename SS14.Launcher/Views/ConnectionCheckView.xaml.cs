// SPDX-License-Identifier: AGPL-3.0-or-later

using Avalonia.Controls;
using Avalonia.Threading;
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
}
