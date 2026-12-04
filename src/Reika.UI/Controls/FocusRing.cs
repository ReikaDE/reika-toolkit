// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Reika.UI.Controls;

/// <summary>
/// The keyboard focus ring: 2 px of <c>cyan</c>, 2 px outside the control,
/// cut like the control it surrounds. Used as a control's focus adorner.
/// </summary>
public class FocusRing : Control
{
    /// <summary>The ring's brush.</summary>
    public static readonly StyledProperty<IBrush?> BrushProperty =
        AvaloniaProperty.Register<FocusRing, IBrush?>(nameof(Brush));

    /// <summary>The cut corners of the control it surrounds.</summary>
    public static readonly StyledProperty<ChamferCorners> CornersProperty =
        ChamferBorder.CornersProperty.AddOwner<FocusRing>();

    /// <summary>The cut's size of the control it surrounds.</summary>
    public static readonly StyledProperty<double> ChamferProperty =
        ChamferBorder.ChamferProperty.AddOwner<FocusRing>();

    /// <summary>Distance from the control (2; negative to draw inside it).</summary>
    public static readonly StyledProperty<double> OffsetProperty =
        AvaloniaProperty.Register<FocusRing, double>(nameof(Offset), 2);

    static FocusRing() => AffectsRender<FocusRing>(BrushProperty, CornersProperty, ChamferProperty, OffsetProperty);

    /// <inheritdoc cref="BrushProperty"/>
    public IBrush? Brush { get => GetValue(BrushProperty); set => SetValue(BrushProperty, value); }

    /// <inheritdoc cref="CornersProperty"/>
    public ChamferCorners Corners { get => GetValue(CornersProperty); set => SetValue(CornersProperty, value); }

    /// <inheritdoc cref="ChamferProperty"/>
    public double Chamfer { get => GetValue(ChamferProperty); set => SetValue(ChamferProperty, value); }

    /// <inheritdoc cref="OffsetProperty"/>
    public double Offset { get => GetValue(OffsetProperty); set => SetValue(OffsetProperty, value); }

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        if (Brush is not { } brush)
            return;
        var scale = Pixels.ScaleOf(this);
        var width = Pixels.Line(2, scale);
        var offset = Pixels.Snap(Offset, scale);
        // The ring's middle line: outside the control by the offset plus half the width.
        var mid = offset + width / 2;
        var rect = new Rect(Bounds.Size).Inflate(mid);
        var cut = Corners == ChamferCorners.None ? 0 : Chamfer + mid * (Math.Sqrt(2) - 1);
        context.DrawGeometry(null, new Pen(brush, width, lineJoin: PenLineJoin.Miter), ChamferBorder.Shape(rect, cut, Corners));
    }
}
