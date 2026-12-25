using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Serilog;
using SS14.Launcher.Localization;
using SS14.Launcher.ViewModels;
using SS14.Launcher.ViewModels.MainWindowTabs;

namespace SS14.Launcher.Views.MainWindowTabs;

public partial class ServerListTabView : UserControl
{
    private ServerListTabViewModel? _viewModel;

    public ServerListTabView()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        if (_viewModel != null)
        {
            _viewModel.FavoritesTab.Control = null;
        }

        _viewModel = DataContext as ServerListTabViewModel;

        if (_viewModel != null)
        {
            _viewModel.FavoritesTab.Control = this;
        }

        base.OnDataContextChanged(e);
    }

    private async void OpenReplayClicked(object? sender, RoutedEventArgs e)
    {
        if (_viewModel?.FavoritesTab.MainWindowViewModel is not { } mainVm)
            return;

        if (TopLevel.GetTopLevel(this) is not Window window)
        {
            Log.Error("Visual root isn't a window!");
            return;
        }

        var result = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = LocalizationManager.Instance.GetString("gantry-servers-pick-file"),
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType(LocalizationManager.Instance.GetString("gantry-servers-file-type"))
                {
                    Patterns = ["*.zip"],
                    MimeTypes = ["application/zip"],
                    AppleUniformTypeIdentifiers = ["zip"]
                }
            ]
        });

        if (result.Count == 0) // Cancelled
            return;

        using var file = result[0];
        if (!mainVm.IsContentBundleDropValid(file))
        {
            // TODO: Report this nicely.
            return;
        }

        ConnectingViewModel.StartContentBundle(mainVm, file);
    }
}
