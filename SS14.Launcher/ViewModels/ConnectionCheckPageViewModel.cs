// SPDX-License-Identifier: AGPL-3.0-or-later

namespace SS14.Launcher.ViewModels;

/// <summary>
/// The page for a connection check that the player asked for, in place of the selected tab.
/// </summary>
public sealed class ConnectionCheckPageViewModel(MainWindowViewModel window, ConnectionCheckViewModel check) : ViewModelBase
{
    public ConnectionCheckViewModel Check => check;

    public void Back() => window.ConnectionCheck = null;
}
