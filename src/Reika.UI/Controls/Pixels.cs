// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;

namespace Reika.UI.Controls;

/// <summary>
/// Lengths on whole device pixels, so a 1 px line stays one sharp line at
/// 150 % (two device pixels there, never a blurred one and a half).
/// </summary>
public static class Pixels
{
    /// <summary>The device scale a visual is drawn at (1 before it is shown).</summary>
    public static double ScaleOf(Visual visual) =>
        (visual ?? throw new ArgumentNullException(nameof(visual))).GetVisualRootScaling();

    /// <summary>A line width of at least one device pixel, rounded to whole device pixels.</summary>
    public static double Line(double logical, double scale) =>
        logical <= 0 ? 0 : Math.Max(1, Math.Round(logical * scale)) / scale;

    /// <summary>A length rounded to whole device pixels.</summary>
    public static double Snap(double logical, double scale) => Math.Round(logical * scale) / scale;

    /// <summary>
    /// Measures and draws a control again when its window moves to an
    /// output of another scale (call when it is attached).
    /// </summary>
    public static void FollowScale(Avalonia.Controls.Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        if (Avalonia.Controls.TopLevel.GetTopLevel(control) is not { } top)
            return;
        void Changed(object? sender, EventArgs e)
        {
            control.InvalidateMeasure();
            control.InvalidateVisual();
        }
        top.ScalingChanged += Changed;
        control.DetachedFromVisualTree += (_, _) => top.ScalingChanged -= Changed;
        control.InvalidateMeasure();
    }

    static double GetVisualRootScaling(this Visual visual) =>
        Avalonia.Controls.TopLevel.GetTopLevel(visual)?.RenderScaling ?? 1;
}
