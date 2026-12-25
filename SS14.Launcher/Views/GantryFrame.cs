// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace SS14.Launcher.Views;

/// <summary>
/// The window frame of the game's Wolfgate Retro skin, drawn as a shape so it stays sharp at any scale:
/// a thin border whose top left and bottom right corners are cut off, with an accent line for title bars.
/// </summary>
public sealed class GantryFrame : Decorator
{
    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        AvaloniaProperty.Register<GantryFrame, IBrush?>(nameof(Background));

    public static readonly StyledProperty<IBrush?> BorderBrushProperty =
        AvaloniaProperty.Register<GantryFrame, IBrush?>(nameof(BorderBrush));

    /// <summary>Color of the lines along the left and bottom edge. There are none if it isn't set.</summary>
    public static readonly StyledProperty<IBrush?> AccentProperty =
        AvaloniaProperty.Register<GantryFrame, IBrush?>(nameof(Accent));

    public static readonly StyledProperty<IBrush?> AccentTopProperty =
        AvaloniaProperty.Register<GantryFrame, IBrush?>(nameof(AccentTop));

    public static readonly StyledProperty<double> CutTopLeftProperty =
        AvaloniaProperty.Register<GantryFrame, double>(nameof(CutTopLeft), 5);

    public static readonly StyledProperty<double> CutBottomRightProperty =
        AvaloniaProperty.Register<GantryFrame, double>(nameof(CutBottomRight), 5);

    static GantryFrame()
    {
        AffectsRender<GantryFrame>(BackgroundProperty, BorderBrushProperty, AccentProperty, AccentTopProperty,
            CutTopLeftProperty, CutBottomRightProperty);
    }

    public IBrush? Background
    {
        get => GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    public IBrush? BorderBrush
    {
        get => GetValue(BorderBrushProperty);
        set => SetValue(BorderBrushProperty, value);
    }

    public IBrush? Accent
    {
        get => GetValue(AccentProperty);
        set => SetValue(AccentProperty, value);
    }

    public IBrush? AccentTop
    {
        get => GetValue(AccentTopProperty);
        set => SetValue(AccentTopProperty, value);
    }

    public double CutTopLeft
    {
        get => GetValue(CutTopLeftProperty);
        set => SetValue(CutTopLeftProperty, value);
    }

    public double CutBottomRight
    {
        get => GetValue(CutBottomRightProperty);
        set => SetValue(CutBottomRightProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        if (size.Width < 2 || size.Height < 2)
            return;

        // Half a pixel in, so the one pixel border doesn't blur over two.
        var shape = CreateShape(new Rect(size).Deflate(0.5));
        context.DrawGeometry(Background, null, shape);

        if (Accent is { } accent)
        {
            using (context.PushGeometryClip(shape))
            {
                if (AccentTop is { } top)
                    context.FillRectangle(top, new Rect(0, 1, size.Width, 1));

                context.FillRectangle(accent, new Rect(1, 1, 3, size.Height - 2));
                context.FillRectangle(accent, new Rect(1, size.Height - 3, size.Width - 2, 2));
            }
        }

        if (BorderBrush is { } border)
            context.DrawGeometry(null, new Pen(border), shape);
    }

    private StreamGeometry CreateShape(Rect rect)
    {
        var limit = Math.Min(rect.Width, rect.Height) / 2;
        var first = Math.Min(CutTopLeft, limit);
        var last = Math.Min(CutBottomRight, limit);

        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        context.BeginFigure(new Point(rect.Left + first, rect.Top), true);
        context.LineTo(rect.TopRight);
        context.LineTo(new Point(rect.Right, rect.Bottom - last));
        context.LineTo(new Point(rect.Right - last, rect.Bottom));
        context.LineTo(rect.BottomLeft);
        context.LineTo(new Point(rect.Left, rect.Top + first));
        context.EndFigure(true);
        return geometry;
    }
}
