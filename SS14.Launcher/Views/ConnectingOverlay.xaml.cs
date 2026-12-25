using Avalonia.Controls;
using Avalonia.Threading;
using SS14.Launcher.ViewModels;

namespace SS14.Launcher.Views;

public partial class ConnectingOverlay : UserControl
{
    public ConnectingOverlay()
    {
        InitializeComponent();
        ConnectingViewModel.StartedConnecting += () => Dispatcher.UIThread.Post(() => CancelButton.Focus());

        // It comes up without the player doing anything. So the keyboard is on Cancel, or a key meant for something else could be a yes.
        DownloadQuestion.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && DownloadQuestion.IsVisible)
                Dispatcher.UIThread.Post(() => DenyButton.Focus());
        };
    }
}
