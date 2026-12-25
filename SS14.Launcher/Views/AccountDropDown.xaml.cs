using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace SS14.Launcher.Views;

public partial class AccountDropDown : UserControl
{
    public AccountDropDown()
    {
        InitializeComponent();
    }

    private void Open(object? sender, RoutedEventArgs e)
    {
        Menu.IsOpen = !Menu.IsOpen;
    }

    private void MenuOpened(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() => MenuContent.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(b => b.IsEffectivelyVisible)
            ?.Focus());
    }

    private void MenuKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
            return;

        Menu.IsOpen = false;
        OpenButton.Focus();
        e.Handled = true;
    }
}
