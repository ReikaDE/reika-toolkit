// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;

namespace Reika.Shell.Surfaces;

/// <summary>A window's states, as the window list has them.</summary>
[Flags]
public enum ShellWindowStates
{
    /// <summary>None.</summary>
    None = 0,
    /// <summary>Maximized.</summary>
    Maximized = 1,
    /// <summary>Minimized.</summary>
    Minimized = 2,
    /// <summary>The active window: it has the keyboard.</summary>
    Activated = 4,
    /// <summary>Fullscreen.</summary>
    Fullscreen = 8,
}

/// <summary>Where a window is on a screen.</summary>
/// <param name="Output">The screen that has the window's middle, by its output's name.</param>
/// <param name="Frame">The window's frame, from the screen's top left corner; parts of it can be outside.</param>
/// <param name="Screen">The screen's size.</param>
public sealed record ShellPlace(string Output, Rect Frame, Size Screen);

/// <summary>
/// A window of any program, as the window list
/// (<c>zwlr_foreign_toplevel_management_v1</c>) and its Reika extras
/// (<c>reika_shell_window_v1</c>) describe it. A new record comes with every
/// change; <see cref="Id"/> stays.
/// </summary>
/// <param name="Id">The same for the window's whole life, in this connection.</param>
/// <param name="Title">The title.</param>
/// <param name="AppId">The Wayland app ID or X11 class: how to find its desktop entry.</param>
/// <param name="States">Maximized, minimized, activated, fullscreen.</param>
/// <param name="Outputs">The outputs it is on, by name.</param>
/// <param name="Parent">The window it is a dialog of, if any.</param>
/// <param name="Attention">It asks for attention (the extras; false without them).</param>
/// <param name="Desktop">Its desktop, from 1; 0 when unknown (no extras).</param>
/// <param name="Icon">An icon theme name it chose, or empty: then its desktop entry's icon.</param>
/// <param name="Identifier">Its name on every connection, for a <see cref="WindowPreview"/>; empty when unknown.</param>
/// <param name="Place">
/// Where it is, or will show again; null when unknown. A minimized window
/// has its last one. It does not count for equality: a window that only
/// moved is the same, and <see cref="ShellWindows.PlacesChanged"/> tells of it.
/// </param>
public sealed record ShellToplevel(
    long Id,
    string Title,
    string AppId,
    ShellWindowStates States,
    IReadOnlyList<string> Outputs,
    long? Parent,
    bool Attention,
    int Desktop,
    string Icon,
    string Identifier = "",
    ShellPlace? Place = null)
{
    /// <summary>Whether it is the active window.</summary>
    public bool IsActive => States.HasFlag(ShellWindowStates.Activated);

    /// <summary>Whether it is minimized.</summary>
    public bool IsMinimized => States.HasFlag(ShellWindowStates.Minimized);

    /// <inheritdoc />
    public bool Equals(ShellToplevel? other)
        => other is not null && Id == other.Id && Title == other.Title && AppId == other.AppId
            && States == other.States && Outputs.SequenceEqual(other.Outputs) && Parent == other.Parent
            && Attention == other.Attention && Desktop == other.Desktop && Icon == other.Icon
            && Identifier == other.Identifier;

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Id, Title, AppId, States, Desktop);
}

/// <summary>A virtual desktop, from <c>ext-workspace-v1</c>.</summary>
/// <param name="Id">The compositor's stable ID.</param>
/// <param name="Name">Its name, for people.</param>
/// <param name="Number">Its place, from 1, as window extras count.</param>
/// <param name="Active">The desktop shown.</param>
/// <param name="Urgent">A window on it asks for attention.</param>
public sealed record ShellDesktop(string Id, string Name, int Number, bool Active, bool Urgent);
