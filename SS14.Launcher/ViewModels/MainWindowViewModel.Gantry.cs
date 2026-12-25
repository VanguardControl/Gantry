// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using Microsoft.Toolkit.Mvvm.ComponentModel;
using SS14.Launcher.Errors;

namespace SS14.Launcher.ViewModels;

// The Play button and the screens for starting the game. They take the place of the selected tab.
public sealed partial class MainWindowViewModel
{
    private HomeServerViewModel? _homeServer;

    [ObservableProperty] private FailedConnectionViewModel? _failedConnection;

    public HomeServerViewModel HomeServer => _homeServer ??= new HomeServerViewModel(
        ConfigConstants.HomeServerAddress,
        () => LoggedIn && HomeTab.IsSelected && ConnectingVM == null);

    public bool IsConnecting => ConnectingVM != null;
    public bool IsNotConnecting => ConnectingVM == null;
    public bool ShowTab => ConnectingVM == null && FailedConnection == null;
    public bool CanPlay => IsNotConnecting && HomeServer.IsSet;

    public string PlayText => _loc.GetString(IsConnecting ? "gantry-play-busy" : "gantry-play");

    private void InitializeGantry()
    {
        PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(ConnectingVM):
                    if (ConnectingVM != null)
                        FailedConnection = null;

                    OnPropertyChanged(nameof(IsConnecting));
                    OnPropertyChanged(nameof(IsNotConnecting));
                    OnPropertyChanged(nameof(ShowTab));
                    OnPropertyChanged(nameof(CanPlay));
                    OnPropertyChanged(nameof(PlayText));
                    break;

                case nameof(FailedConnection):
                    OnPropertyChanged(nameof(ShowTab));
                    break;

                case nameof(SelectedIndex):
                case nameof(LoggedIn):
                    FailedConnection = null;
                    break;
            }
        };

        HomeServer.PropertyChanged += (_, _) => OnPropertyChanged(nameof(CanPlay));
    }

    public void PlayPressed()
    {
        if (CanPlay)
            ConnectingViewModel.StartConnect(this, HomeServer.Address);
    }

    /// <summary>
    /// Shows why the game didn't start, in place of the selected tab.
    /// </summary>
    /// <param name="retry">Starts the same thing again. Null if that isn't possible.</param>
    public void ShowFailedConnection(string title, string message, ErrorCode code, string codeText, Action? retry)
    {
        FailedConnection = new FailedConnectionViewModel(this, title, message, code, codeText, retry);
    }
}
