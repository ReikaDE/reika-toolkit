// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;

namespace Reika.Shell.Surfaces;

/// <summary>
/// The menu of snap layouts at a window's maximize button, as the
/// compositor has it. The compositor opens it when the pointer rests on the
/// button, or for a key, closes it, and places the window; the shell shows
/// it (<see cref="ShellWindows.ShowSnapMenu"/>) on the overlay layer.
/// </summary>
/// <param name="Serial">Names it, from when it opens until it is over.</param>
/// <param name="ByKey">Whether a key opened it. Only then may it take the keyboard.</param>
/// <param name="Window">The window's <see cref="ShellToplevel.Identifier"/>.</param>
/// <param name="Output">The output to show it on (<see cref="ShellOutput.Name"/>).</param>
/// <param name="Button">
/// The maximize button on that output, in logical pixels; about where it
/// would be, for a window that draws its own title bar. It may be partly
/// outside of the output.
/// </param>
public sealed record ShellSnapMenu(uint Serial, bool ByKey, string Window, string Output, Rect Button);

/// <summary>
/// A part of a screen's usable area for a window to go to, by its edges, in
/// units of 1/<see cref="Whole"/> of the area's width and height. Halves to
/// tenths are whole numbers of it. Zones that meet have the same number for
/// the edge between them.
/// </summary>
/// <param name="Left">The left edge, from the area's left edge.</param>
/// <param name="Top">The top edge, from the area's top edge.</param>
/// <param name="Right">The right edge, from the area's left edge.</param>
/// <param name="Bottom">The bottom edge, from the area's top edge.</param>
public readonly record struct ShellZone(int Left, int Top, int Right, int Bottom)
{
    /// <summary>The area's whole width or height.</summary>
    public const int Whole = 25200;

    /// <summary>The whole area: the window is maximized.</summary>
    public static ShellZone All => new(0, 0, Whole, Whole);

    /// <summary>Whether it is not empty, and within the area.</summary>
    public bool IsValid => Left >= 0 && Top >= 0 && Left < Right && Top < Bottom && Right <= Whole && Bottom <= Whole;
}
