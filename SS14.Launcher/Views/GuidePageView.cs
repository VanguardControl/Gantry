// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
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

    // A small file can unpack into a picture that fills the memory, and a page can have many of them.
    private const int MaxPixels = 16 * 1024 * 1024;

    /// <summary>For all pictures of a page together.</summary>
    internal static long MaxPagePixels { get; set; } = 64 * 1024 * 1024;

    private const int WidestPicture = 640;
    private const int SmallPicture = 128;

    private readonly List<Bitmap> _bitmaps = [];
    private Dictionary<(string, string?), List<Image>> _pictures = [];
    private CancellationTokenSource? _loading;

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

        _loading?.Cancel();
        Children.Clear();
        foreach (var bitmap in _bitmaps)
        {
            bitmap.Dispose();
        }

        _bitmaps.Clear();
        _pictures = [];
        foreach (var block in Page?.Blocks ?? [])
        {
            if (Make(block) is { } control)
                Children.Add(control);
        }

        if (_pictures.Count > 0 && (DataContext as GuidesTabViewModel)?.Library is { } library)
        {
            _loading = new CancellationTokenSource();
            LoadPictures(library, _pictures, _loading.Token);
        }
    }

    /// <summary>Unpacks each picture once, however often it is on the page, and stops when the page has had its share of memory.</summary>
    private async void LoadPictures(GuideLibrary library, Dictionary<(string Path, string? State), List<Image>> pictures, CancellationToken cancel)
    {
        var left = MaxPagePixels;
        foreach (var ((path, state), images) in pictures)
        {
            var loaded = await Task.Run(() => Load(library, new GuidePicture(path, state, ""), left), CancellationToken.None);
            if (cancel.IsCancellationRequested)
            {
                loaded?.Bitmap.Dispose();
                return;
            }

            if (loaded is not var (bitmap, frame))
                continue;

            left -= (long)bitmap.PixelSize.Width * bitmap.PixelSize.Height;
            _bitmaps.Add(bitmap);
            IImage source = frame == bitmap.PixelSize ? bitmap : new CroppedBitmap(bitmap, new PixelRect(frame));
            foreach (var image in images)
            {
                Show(image, source, frame);
            }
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

    // Hidden until its picture is there, which it may never be.
    private Control MakePicture(GuidePicture picture)
    {
        var image = new Image { IsVisible = false, HorizontalAlignment = HorizontalAlignment.Left, Stretch = Stretch.Uniform };
        AutomationProperties.SetName(image, picture.Caption);
        if (!_pictures.TryGetValue((picture.Path, picture.State), out var images))
            _pictures[(picture.Path, picture.State)] = images = [];
        images.Add(image);

        return picture.Caption.Length == 0 ? image : new StackPanel { Spacing = 4, Children = { image, MakeCaption(picture.Caption) } };
    }

    private static void Show(Image image, IImage source, PixelSize size)
    {
        var factor = size.Width <= SmallPicture ? 2 : 1;
        if (factor > 1)
            RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.None);

        image.MaxWidth = Math.Min(size.Width * factor, WidestPicture);
        image.Source = source;
        image.IsVisible = true;
    }

    private static TextBlock MakeCaption(string text)
    {
        var caption = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        caption.Classes.Add("Muted");
        return caption;
    }

    /// <returns>The picture, and the size of its first frame.</returns>
    private static (Bitmap Bitmap, PixelSize Frame)? Load(GuideLibrary library, GuidePicture picture, long maxPixels)
    {
        try
        {
            if (library.ReadPicture(picture) is not var (data, width, height)
                || GetPngSize(data) is not { } size
                || (long)size.Width * size.Height > Math.Min(MaxPixels, maxPixels))
            {
                return null;
            }

            var bitmap = new Bitmap(new MemoryStream(data));
            size = bitmap.PixelSize;
            var hasFrames = width is > 0 && height is > 0 && width <= size.Width && height <= size.Height;
            return (bitmap, hasFrames ? new PixelSize(width!.Value, height!.Value) : size);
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
