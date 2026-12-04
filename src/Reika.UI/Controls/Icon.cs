// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Reika.UI.Controls;

/// <summary>
/// One of Reika's line glyphs (<see cref="IconGlyphs"/>) in the text color
/// around it (CSS's <c>currentColor</c>), at <c>icon-sm</c> 16,
/// <c>icon-md</c> 22, or <c>icon-lg</c> 40. Decorative unless
/// <see cref="Label"/> is set.
/// </summary>
public class Icon : Control
{
    static readonly ConcurrentDictionary<string, (Geometry Stroke, Geometry? Fill)?> Geometries = new(StringComparer.Ordinal);

    /// <summary>The glyph's name (<c>close</c>, <c>search</c>, …).</summary>
    public static readonly StyledProperty<string?> GlyphProperty =
        AvaloniaProperty.Register<Icon, string?>(nameof(Glyph));

    /// <summary>The size in logical pixels (16).</summary>
    public static readonly StyledProperty<double> SizeProperty =
        AvaloniaProperty.Register<Icon, double>(nameof(Size), 16);

    /// <summary>The color; the surrounding text's by default.</summary>
    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<Icon>();

    /// <summary>What the icon means, for assistive technology, when it stands alone.</summary>
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<Icon, string?>(nameof(Label));

    static Icon()
    {
        AffectsRender<Icon>(GlyphProperty, SizeProperty, ForegroundProperty);
        AffectsMeasure<Icon>(SizeProperty);
        LabelProperty.Changed.AddClassHandler<Icon>((icon, e) =>
        {
            Avalonia.Automation.AutomationProperties.SetName(icon, e.NewValue as string);
            Avalonia.Automation.AutomationProperties.SetAccessibilityView(icon, e.NewValue is null
                ? Avalonia.Automation.AccessibilityView.Raw : Avalonia.Automation.AccessibilityView.Content);
        });
    }

    /// <summary>Creates an icon, hidden from assistive technology until it has a label.</summary>
    public Icon() => Avalonia.Automation.AutomationProperties.SetAccessibilityView(this, Avalonia.Automation.AccessibilityView.Raw);

    /// <inheritdoc cref="GlyphProperty"/>
    public string? Glyph { get => GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }

    /// <inheritdoc cref="SizeProperty"/>
    public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    /// <inheritdoc cref="ForegroundProperty"/>
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    /// <inheritdoc cref="LabelProperty"/>
    public string? Label { get => GetValue(LabelProperty); set => SetValue(LabelProperty, value); }

    /// <summary>Whether a glyph of this name exists.</summary>
    public static bool Exists(string name) => IconGlyphs.Paths.ContainsKey(name);

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        if (Glyph is not { } name || Foreground is not { } brush || Lookup(name) is not { } g)
            return;
        var size = Size;
        var scale = size / 24;
        // The 1.5-unit stroke scales with the glyph: 1 px at 16, as the design's SVG does.
        var pen = new Pen(brush, 1.5, lineCap: PenLineCap.Square, lineJoin: PenLineJoin.Miter);
        var offset = new Point((Bounds.Width - size) / 2, (Bounds.Height - size) / 2);
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offset.X, offset.Y)))
        {
            context.DrawGeometry(null, pen, g.Stroke);
            if (g.Fill is { } fill)
                context.DrawGeometry(brush, null, fill);
        }
    }

    static (Geometry Stroke, Geometry? Fill)? Lookup(string name) => Geometries.GetOrAdd(name, n =>
        IconGlyphs.Paths.TryGetValue(n, out var p)
            ? (Geometry.Parse(p.Stroke), p.Fill is null ? null : Geometry.Parse(p.Fill))
            : null);
}
