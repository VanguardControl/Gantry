// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SS14.Launcher.Models.Guides;
using SS14.Launcher.ViewModels.MainWindowTabs;

namespace SS14.Launcher.Views.MainWindowTabs;

public sealed partial class GuidesTabView : UserControl
{
    private GuidesTabViewModel? _tab;
    private GuidePage? _page;

    public GuidesTabView()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_tab != null)
            _tab.PropertyChanged -= OnChanged;

        _tab = DataContext as GuidesTabViewModel;
        if (_tab != null)
            _tab.PropertyChanged += OnChanged;
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_tab == null || _page == _tab.Page)
            return;

        // The link that was pressed is gone with its page, so the keyboard goes to the start of the new one.
        _page = _tab.Page;
        Dispatcher.UIThread.Post(() =>
        {
            PageScroll.Offset = default;
            if (_page != null)
                BackButton.Focus();
        });
    }

    private void EntryPressed(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is GuideListEntry entry)
            _tab?.OpenEntry(entry.Id);
    }
}
