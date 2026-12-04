// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Reika.UI.Controls;

/// <summary>A separator line (<c>line</c>, 1 px) on whole device pixels.</summary>
public class PixelLine : Control
{
    /// <summary>The line's brush.</summary>
    public static readonly StyledProperty<IBrush?> BrushProperty =
        AvaloniaProperty.Register<PixelLine, IBrush?>(nameof(Brush));

    /// <summary>The width in logical pixels (1).</summary>
    public static readonly StyledProperty<double> ThicknessProperty =
        AvaloniaProperty.Register<PixelLine, double>(nameof(Thickness), 1);

    /// <summary>Horizontal (default) or vertical.</summary>
    public static readonly StyledProperty<Orientation> OrientationProperty =
        AvaloniaProperty.Register<PixelLine, Orientation>(nameof(Orientation));

    static PixelLine()
    {
        AffectsRender<PixelLine>(BrushProperty, ThicknessProperty, OrientationProperty);
        AffectsMeasure<PixelLine>(ThicknessProperty, OrientationProperty);
    }

    /// <inheritdoc cref="BrushProperty"/>
    public IBrush? Brush { get => GetValue(BrushProperty); set => SetValue(BrushProperty, value); }

    /// <inheritdoc cref="ThicknessProperty"/>
    public double Thickness { get => GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }

    /// <inheritdoc cref="OrientationProperty"/>
    public Orientation Orientation { get => GetValue(OrientationProperty); set => SetValue(OrientationProperty, value); }

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Pixels.FollowScale(this);
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var t = Pixels.Line(Thickness, Pixels.ScaleOf(this));
        return Orientation == Orientation.Horizontal ? new Size(0, t) : new Size(t, 0);
    }

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        if (Brush is not { } brush)
            return;
        var t = Pixels.Line(Thickness, Pixels.ScaleOf(this));
        var b = Bounds.Size;
        context.FillRectangle(brush, Orientation == Orientation.Horizontal
            ? new Rect(0, Math.Floor((b.Height - t) / 2 * Pixels.ScaleOf(this)) / Pixels.ScaleOf(this), b.Width, t)
            : new Rect(Math.Floor((b.Width - t) / 2 * Pixels.ScaleOf(this)) / Pixels.ScaleOf(this), 0, t, b.Height));
    }
}
