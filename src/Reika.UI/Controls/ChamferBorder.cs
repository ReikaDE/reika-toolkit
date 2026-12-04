// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Reika.UI.Controls;

/// <summary>Which corners a <see cref="ChamferBorder"/> cuts at 45°.</summary>
[Flags]
public enum ChamferCorners
{
    /// <summary>A plain rectangle.</summary>
    None = 0,
    /// <summary>The top-left corner.</summary>
    TopLeft = 1,
    /// <summary>The top-right corner (windows, launcher, the closed <c>Select</c>).</summary>
    TopRight = 2,
    /// <summary>The bottom-right corner.</summary>
    BottomRight = 4,
    /// <summary>The bottom-left corner.</summary>
    BottomLeft = 8,
    /// <summary>Top-right and bottom-left: buttons, popups, dialogs.</summary>
    Diagonal = TopRight | BottomLeft,
}

/// <summary>Which side of a <see cref="ChamferBorder"/> carries its accent.</summary>
public enum AccentSide
{
    /// <summary>No accent.</summary>
    None,
    /// <summary>Along the top (dialog tones).</summary>
    Top,
    /// <summary>Along the left (the hovered menu row).</summary>
    Left,
    /// <summary>Along the bottom (the chosen segment).</summary>
    Bottom,
    /// <summary>Along the right.</summary>
    Right,
}

/// <summary>
/// The design's square-cut shape: a surface with corners cut at 45°, a 1 px
/// edge inside it (CSS's <c>inset 0 0 0 1px</c>, or the frame around
/// <c>rk-inner</c>), and an optional accent line on one side, all on whole
/// device pixels. The child is clipped to the inner shape.
/// </summary>
public class ChamferBorder : Decorator
{
    /// <summary>The surface.</summary>
    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        Border.BackgroundProperty.AddOwner<ChamferBorder>();

    /// <summary>The edge's brush; none when null.</summary>
    public static readonly StyledProperty<IBrush?> EdgeBrushProperty =
        AvaloniaProperty.Register<ChamferBorder, IBrush?>(nameof(EdgeBrush));

    /// <summary>The edge's width in logical pixels (1); at least one device pixel.</summary>
    public static readonly StyledProperty<double> EdgeThicknessProperty =
        AvaloniaProperty.Register<ChamferBorder, double>(nameof(EdgeThickness), 1);

    /// <summary>The cut corners.</summary>
    public static readonly StyledProperty<ChamferCorners> CornersProperty =
        AvaloniaProperty.Register<ChamferBorder, ChamferCorners>(nameof(Corners));

    /// <summary>The cut's size (<c>chamfer</c> 10, <c>chamfer-sm</c> 6).</summary>
    public static readonly StyledProperty<double> ChamferProperty =
        AvaloniaProperty.Register<ChamferBorder, double>(nameof(Chamfer), 6);

    /// <summary>The accent's brush.</summary>
    public static readonly StyledProperty<IBrush?> AccentBrushProperty =
        AvaloniaProperty.Register<ChamferBorder, IBrush?>(nameof(AccentBrush));

    /// <summary>The accent's side.</summary>
    public static readonly StyledProperty<AccentSide> AccentSideProperty =
        AvaloniaProperty.Register<ChamferBorder, AccentSide>(nameof(AccentSide));

    /// <summary>The accent's width in logical pixels (2).</summary>
    public static readonly StyledProperty<double> AccentThicknessProperty =
        AvaloniaProperty.Register<ChamferBorder, double>(nameof(AccentThickness), 2);

    static ChamferBorder()
    {
        AffectsRender<ChamferBorder>(BackgroundProperty, EdgeBrushProperty, EdgeThicknessProperty, CornersProperty,
            ChamferProperty, AccentBrushProperty, AccentSideProperty, AccentThicknessProperty);
        AffectsMeasure<ChamferBorder>(EdgeThicknessProperty, EdgeBrushProperty);
    }

    /// <inheritdoc cref="BackgroundProperty"/>
    public IBrush? Background { get => GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }

    /// <inheritdoc cref="EdgeBrushProperty"/>
    public IBrush? EdgeBrush { get => GetValue(EdgeBrushProperty); set => SetValue(EdgeBrushProperty, value); }

    /// <inheritdoc cref="EdgeThicknessProperty"/>
    public double EdgeThickness { get => GetValue(EdgeThicknessProperty); set => SetValue(EdgeThicknessProperty, value); }

    /// <inheritdoc cref="CornersProperty"/>
    public ChamferCorners Corners { get => GetValue(CornersProperty); set => SetValue(CornersProperty, value); }

    /// <inheritdoc cref="ChamferProperty"/>
    public double Chamfer { get => GetValue(ChamferProperty); set => SetValue(ChamferProperty, value); }

    /// <inheritdoc cref="AccentBrushProperty"/>
    public IBrush? AccentBrush { get => GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }

    /// <inheritdoc cref="AccentSideProperty"/>
    public AccentSide AccentSide { get => GetValue(AccentSideProperty); set => SetValue(AccentSideProperty, value); }

    /// <inheritdoc cref="AccentThicknessProperty"/>
    public double AccentThickness { get => GetValue(AccentThicknessProperty); set => SetValue(AccentThicknessProperty, value); }

    double Scale => Pixels.ScaleOf(this);

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Pixels.FollowScale(this);
    }

    double Edge => EdgeBrush is null ? 0 : Pixels.Line(EdgeThickness, Scale);

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var edge = Edge;
        var inset = Padding + new Thickness(edge);
        if (Child is null)
            return new Size(inset.Left + inset.Right, inset.Top + inset.Bottom);
        Child.Measure(availableSize.Deflate(inset));
        return Child.DesiredSize.Inflate(inset);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var edge = Edge;
        Child?.Arrange(new Rect(finalSize).Deflate(Padding + new Thickness(edge)));
        UpdateClip(finalSize, edge);
        return finalSize;
    }

    void UpdateClip(Size size, double edge)
    {
        if (Child is null)
            return;
        // The child's clip, in its own coordinates.
        var inner = Shape(new Rect(size).Deflate(edge), CutFor(edge));
        var offset = Child.Bounds.Position;
        inner.Transform = new TranslateTransform(-offset.X, -offset.Y);
        Child.Clip = Corners == ChamferCorners.None ? null : inner;
    }

    double CutFor(double inset)
    {
        var scale = Scale;
        // The inner cut is shorter by the inset times (√2 − 1), so the edge is
        // as thick along the diagonal as along the sides.
        return Math.Max(0, Pixels.Snap(Chamfer, scale) - inset * (Math.Sqrt(2) - 1));
    }

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;
        var scale = Scale;
        var edge = Edge;
        var inner = bounds.Deflate(edge);
        // The edge is a ring, so a see-through background (cyan-haze) does not
        // show the edge's color through it.
        if (edge > 0 && EdgeBrush is { } edgeBrush)
            context.DrawGeometry(edgeBrush, null, Ring(bounds, Pixels.Snap(Chamfer, scale), inner, CutFor(edge), Corners));
        if (Background is { } background && inner.Width > 0 && inner.Height > 0)
            context.DrawGeometry(background, null, Shape(inner, CutFor(edge)));
        if (AccentBrush is { } accent && AccentSide != AccentSide.None)
        {
            var t = Pixels.Line(AccentThickness, scale);
            var line = AccentSide switch
            {
                AccentSide.Top => new Rect(inner.X, inner.Y, inner.Width, t),
                AccentSide.Bottom => new Rect(inner.X, inner.Bottom - t, inner.Width, t),
                AccentSide.Left => new Rect(inner.X, inner.Y, t, inner.Height),
                _ => new Rect(inner.Right - t, inner.Y, t, inner.Height),
            };
            using (context.PushGeometryClip(Shape(inner, CutFor(edge))))
                context.FillRectangle(accent, line);
        }
    }

    /// <summary>The cut shape of a rectangle.</summary>
    public StreamGeometry Shape(Rect r, double cut) => Shape(r, cut, Corners);

    /// <summary>The cut shape of a rectangle with the given corners cut.</summary>
    public static StreamGeometry Shape(Rect r, double cut, ChamferCorners corners)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
            Figure(ctx, r, cut, corners);
        return g;
    }

    /// <summary>The band between an outer and an inner cut shape.</summary>
    public static StreamGeometry Ring(Rect outer, double outerCut, Rect inner, double innerCut, ChamferCorners corners)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.SetFillRule(FillRule.EvenOdd);
            Figure(ctx, outer, outerCut, corners);
            if (inner.Width > 0 && inner.Height > 0)
                Figure(ctx, inner, innerCut, corners);
        }
        return g;
    }

    static void Figure(StreamGeometryContext ctx, Rect r, double cut, ChamferCorners corners)
    {
        cut = Math.Min(cut, Math.Min(r.Width, r.Height) / 2);
        double Cut(ChamferCorners c) => (corners & c) != 0 ? cut : 0;
        var tl = Cut(ChamferCorners.TopLeft);
        var tr = Cut(ChamferCorners.TopRight);
        var br = Cut(ChamferCorners.BottomRight);
        var bl = Cut(ChamferCorners.BottomLeft);
        ctx.BeginFigure(new Point(r.Left + tl, r.Top), true);
        ctx.LineTo(new Point(r.Right - tr, r.Top));
        if (tr > 0)
            ctx.LineTo(new Point(r.Right, r.Top + tr));
        ctx.LineTo(new Point(r.Right, r.Bottom - br));
        if (br > 0)
            ctx.LineTo(new Point(r.Right - br, r.Bottom));
        ctx.LineTo(new Point(r.Left + bl, r.Bottom));
        if (bl > 0)
            ctx.LineTo(new Point(r.Left, r.Bottom - bl));
        ctx.LineTo(new Point(r.Left, r.Top + tl));
        ctx.EndFigure(true);
    }
}
