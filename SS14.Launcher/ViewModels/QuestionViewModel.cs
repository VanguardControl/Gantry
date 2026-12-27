// SPDX-License-Identifier: AGPL-3.0-or-later

using System;

namespace SS14.Launcher.ViewModels;

/// <summary>A question over the window with a yes and a no.</summary>
public sealed class QuestionViewModel(MainWindowViewModel window, string title, string text, string yesText, Action yes) : ViewModelBase
{
    public string Title => title;
    public string Text => text;
    public string YesText => yesText;

    public void Cancel() => window.OverlayOk();

    public void Yes()
    {
        window.OverlayOk();
        yes();
    }
}
