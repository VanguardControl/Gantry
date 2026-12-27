// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Serilog;
using SS14.Launcher.Utility;

namespace SS14.Launcher.Views;

/// <summary>A report that the player reads before copying it. Copying takes exactly what is shown.</summary>
public sealed partial class ReportBox : UserControl
{
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<ReportBox, string?>(nameof(Title));
    public static readonly StyledProperty<string?> DescriptionProperty = AvaloniaProperty.Register<ReportBox, string?>(nameof(Description));
    public static readonly StyledProperty<string?> ReportProperty = AvaloniaProperty.Register<ReportBox, string?>(nameof(Report));

    public ReportBox()
    {
        InitializeComponent();
    }

    /// <summary>What a screen reader calls the text.</summary>
    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>What is in it, what isn't, and what happens to it.</summary>
    public string? Description
    {
        get => GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public string? Report
    {
        get => GetValue(ReportProperty);
        set => SetValue(ReportProperty, value);
    }

    private async void CopyPressed(object? sender, RoutedEventArgs args)
    {
        if (Report is not { } report || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
            return;

        try
        {
            await clipboard.SetTextAsync(report);
        }
        catch (Exception e)
        {
            // Another program can hold the clipboard. The text is on the screen and can be selected.
            Log.Warning(e, "Unable to copy a report");
            return;
        }

        await CopyButton.DisplayDoneMessage();
    }
}
