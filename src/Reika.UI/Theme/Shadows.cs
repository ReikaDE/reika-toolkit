// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia.Media;

namespace Reika.UI.Theme;

/// <summary>
/// Shadow tokens as Avalonia values. Avalonia's Skia backend turns a blur
/// radius into a Gaussian as <c>0.288675 × radius + 0.5</c>, not as CSS's
/// <c>radius / 2</c>, so every blur here comes from the token's
/// <c>sigma</c>.
/// </summary>
public static class Shadows
{
    /// <summary>The Avalonia blur radius that draws a Gaussian of <paramref name="sigma"/>.</summary>
    public static double BlurFor(double sigma) => sigma <= 0 ? 0 : Math.Max(0, (sigma - 0.5) / 0.288675);

    /// <summary>A shadow token as box shadows (for rectangles).</summary>
    public static BoxShadows ToBoxShadows(IReadOnlyList<ShadowLayer> layers, bool inset = false)
    {
        if (layers.Count == 0)
            return default;
        var first = ToBoxShadow(layers[0], inset);
        return layers.Count == 1 ? new BoxShadows(first) : new BoxShadows(first, [.. layers.Skip(1).Select(l => ToBoxShadow(l, inset))]);
    }

    /// <summary>One layer as a box shadow.</summary>
    public static BoxShadow ToBoxShadow(ShadowLayer layer, bool inset = false) => new()
    {
        OffsetX = layer.X,
        OffsetY = layer.Y,
        Blur = BlurFor(layer.Sigma),
        Spread = layer.Spread,
        Color = layer.Color,
        IsInset = inset,
    };

    /// <summary>
    /// The blurred layer of a token as a drop shadow, which follows a
    /// control's drawn outline (a chamfer) where a box shadow cannot. Spread
    /// layers (a solid edge) are left to the control's own edge.
    /// </summary>
    public static DropShadowEffect? ToDropShadow(IReadOnlyList<ShadowLayer> layers)
    {
        var layer = layers.LastOrDefault(l => l.Sigma > 0);
        return layer is null ? null : new DropShadowEffect
        {
            OffsetX = layer.X,
            OffsetY = layer.Y,
            BlurRadius = BlurFor(layer.Sigma),
            Color = Color.FromRgb(layer.Color.R, layer.Color.G, layer.Color.B),
            Opacity = layer.Color.A / 255.0,
        };
    }
}
