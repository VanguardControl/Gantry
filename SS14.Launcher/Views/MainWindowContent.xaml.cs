using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using SS14.Launcher.ViewModels;

namespace SS14.Launcher.Views;

public sealed partial class MainWindowContent : UserControl
{
    public MainWindowContent()
    {
        InitializeComponent();

        OverlayFocus.Watch(Overlays, Screens);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape)
            e.Handled = (DataContext as MainWindowViewModel)?.EscapePressed() == true;
    }
}
