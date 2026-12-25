// SPDX-License-Identifier: AGPL-3.0-or-later

using SS14.Launcher.Models.Data;
using SS14.Launcher.Utility;

namespace SS14.Launcher.ViewModels.MainWindowTabs;

public partial class ServerListTabViewModel
{
    private static readonly ServerFilter Hide18 = new(ServerFilterCategory.EighteenPlus, ServerFilter.DataFalse);

    /// <summary>Upstream keeps the favorites, direct connect and replays in its home tab.</summary>
    public HomePageViewModel FavoritesTab => _windowVm.HomeTab;

    /// <summary>
    /// The one filter that is left. It is off in a fresh installation, so without it those servers could never be found.
    /// </summary>
    public bool Show18
    {
        get => !Filters.GetFilter(Hide18);
        set
        {
            Filters.SetFilter(Hide18, !value);
            OnPropertyChanged();
        }
    }
}
