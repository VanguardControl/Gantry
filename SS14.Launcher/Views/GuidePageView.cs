// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Serilog;
using SS14.Launcher.Models.Guides;
using SS14.Launcher.ViewModels.MainWindowTabs;

namespace SS14.Launcher.Views;

/// <summary>Draws a guide page out of text blocks, buttons for the links, and pictures.</summary>
public sealed class GuidePageView : StackPanel
{
    public static readonly StyledProperty<GuidePage?> PageProperty = AvaloniaProperty.Register<GuidePageView, GuidePage?>(nameof(Page));

    // A small file can unpack into a picture that fills the memory.
    private const int MaxPixels = 16 * 1024 * 1024;
    private const int WidestPicture = 640;
    private const int SmallPicture = 128;

    public GuidePageView()
    {
        Spacing = 10;
    }

    public GuidePage? Page
    {
        get => GetValue(PageProperty);
        set => SetValue(PageProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != PageProperty)
            return;

        Children.Clear();
        foreach (var block in Page?.Blocks ?? [])
        {
            if (Make(block) is { } control)
                Children.Add(control);
        }
    }

    private Control? Make(GuideBlock block) => block switch
    {
        GuideHeading heading => MakeHeading(heading),
        GuideParagraph paragraph => MakeParagraph(paragraph),
        GuidePicture picture => MakePicture(picture),
        _ => null
    };

    private static Control MakeHeading(GuideHeading heading)
    {
        var block = new TextBlock { Text = heading.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, heading.Level == 1 ? 6 : 12, 0, 0) };
        block.Classes.Add(heading.Level == 1 ? "Headline" : heading.Level == 2 ? "Heading" : "Strong");

        // The title of the page is level 1.
        AutomationProperties.SetHeadingLevel(block, heading.Level + 1);
        return block;
    }

    private Control MakeParagraph(GuideParagraph paragraph)
    {
        // Text with buttons in it can't be selected.
        var text = paragraph.Texts.Any(t => t.Link != null) ? new TextBlock() : new SelectableTextBlock();
        text.TextWrapping = TextWrapping.Wrap;
        foreach (var piece in paragraph.Texts)
        {
            text.Inlines!.Add(piece.Link is { } link ? MakeLink(piece, link) : MakeRun(piece));
        }

        if (paragraph.Level > 0)
        {
            var item = new DockPanel { Margin = new Thickness((paragraph.Level - 1) * 20, -4, 0, 0) };
            var dot = new TextBlock { Text = "•", Margin = new Thickness(4, 0, 10, 0) };
            AutomationProperties.SetAccessibilityView(dot, AccessibilityView.Raw);
            DockPanel.SetDock(dot, Dock.Left);
            item.Children.Add(dot);
            item.Children.Add(text);
            return item;
        }

        if (paragraph.Kind == null)
            return text;

        var box = new Border { Child = text };
        box.Classes.Add("GuideCallout");
        box.Classes.Add(paragraph.Kind);
        return box;
    }

    private static Run MakeRun(GuideText piece)
    {
        var run = new Run(piece.Text);
        if (piece.IsBold)
            run.FontWeight = FontWeight.Bold;
        if (piece.IsItalic)
            run.FontStyle = FontStyle.Italic;
        if (piece.IsMono)
            run.Classes.Add("GuideMono");
        return run;
    }

    private InlineUIContainer MakeLink(GuideText piece, GuideLink link)
    {
        var button = new Button { Content = piece.Text };
        button.Classes.Add("Link");
        button.Classes.Add("Inline");
        button.Click += (_, _) => (DataContext as GuidesTabViewModel)?.Follow(link);
        return new InlineUIContainer(button) { BaselineAlignment = BaselineAlignment.TextBottom };
    }

    private Control? MakePicture(GuidePicture picture)
    {
        if ((DataContext as GuidesTabViewModel)?.Library?.ReadPicture(picture) is not var (data, width, height) || ReadBitmap(data) is not { } bitmap)
            return picture.Caption.Length == 0 ? null : MakeCaption(picture.Caption);

        IImage source = bitmap;
        var size = bitmap.PixelSize;
        if (width is > 0 and var w && height is > 0 and var h && w <= size.Width && h <= size.Height)
        {
            size = new PixelSize(w, h);
            source = new CroppedBitmap(bitmap, new PixelRect(size));
        }

        var factor = size.Width <= SmallPicture ? 2 : 1;
        var image = new Image
        {
            Source = source, MaxWidth = Math.Min(size.Width * factor, WidestPicture), HorizontalAlignment = HorizontalAlignment.Left,
            Stretch = Stretch.Uniform
        };
        AutomationProperties.SetName(image, picture.Caption);
        if (factor > 1)
            RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.None);

        return picture.Caption.Length == 0 ? image : new StackPanel { Spacing = 4, Children = { image, MakeCaption(picture.Caption) } };
    }

    private static TextBlock MakeCaption(string text)
    {
        var caption = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        caption.Classes.Add("Muted");
        return caption;
    }

    private static Bitmap? ReadBitmap(byte[] data)
    {
        if (GetPngSize(data) is not { } size || (long)size.Width * size.Height > MaxPixels)
            return null;

        try
        {
            return new Bitmap(new MemoryStream(data));
        }
        catch (Exception e)
        {
            // Avalonia throws different things for a damaged picture, and a page is still worth reading without it.
            Log.Debug("A picture of the guidebook can't be shown: {Reason}", e.Message);
            return null;
        }
    }

    /// <summary>Reads the size out of the first bytes of a PNG file. Null for everything else.</summary>
    internal static PixelSize? GetPngSize(ReadOnlySpan<byte> data)
    {
        if (data.Length < 24 || !data[..8].SequenceEqual((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
            return null;

        var width = BinaryPrimitives.ReadInt32BigEndian(data[16..]);
        var height = BinaryPrimitives.ReadInt32BigEndian(data[20..]);
        return width > 0 && height > 0 ? new PixelSize(width, height) : null;
    }
}
