// SPDX-License-Identifier: AGPL-3.0-or-later

using System;

namespace SS14.Launcher.ViewModels;

/// <summary>Asks before a website is opened that somebody else put into a text.</summary>
public sealed class OpenLinkViewModel(MainWindowViewModel window, Uri address) : ViewModelBase
{
    // As it really is: letters of other alphabets that look like ours show up in here.
    public string Address { get; } = new UriBuilder(address) { Host = address.IdnHost }.Uri.AbsoluteUri;
    public string Host => address.IdnHost;

    public void Cancel() => window.OverlayOk();

    public void Open()
    {
        window.OverlayOk();
        // Exactly what the question showed. A Uri as text has some of its characters unescaped.
        Helpers.OpenUri(Address);
    }
}
