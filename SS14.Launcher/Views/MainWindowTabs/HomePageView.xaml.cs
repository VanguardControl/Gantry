using Avalonia.Controls;
using Avalonia.Interactivity;
using SS14.Launcher.Models;
using SS14.Launcher.ViewModels.MainWindowTabs;

namespace SS14.Launcher.Views.MainWindowTabs;

public partial class HomePageView : UserControl
{
    public HomePageView()
    {
        InitializeComponent();
    }

    private void LinkPressed(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is ServerInfoLink link)
            (DataContext as HomePageViewModel)?.MainWindowViewModel.AskToOpen(link.Url);
    }
}
