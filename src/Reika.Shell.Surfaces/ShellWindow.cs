// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Wayland;

namespace Reika.Shell.Surfaces;

/// <summary>The stacking layer of a shell surface, from the wallpaper up.</summary>
public enum ShellLayer
{
    /// <summary>Under everything: wallpapers.</summary>
    Background,

    /// <summary>Under windows: desktop widgets.</summary>
    Bottom,

    /// <summary>Over windows: panels.</summary>
    Top,

    /// <summary>Over everything, fullscreen windows too: launchers, notifications.</summary>
    Overlay,
}

/// <summary>The output edges a shell surface sticks to.</summary>
[Flags]
public enum ShellEdges
{
    /// <summary>Centered.</summary>
    None = 0,

    /// <summary>The top edge.</summary>
    Top = 1,

    /// <summary>The bottom edge.</summary>
    Bottom = 2,

    /// <summary>The left edge.</summary>
    Left = 4,

    /// <summary>The right edge.</summary>
    Right = 8,
}

/// <summary>When a shell surface gets the keyboard.</summary>
public enum ShellKeyboard
{
    /// <summary>Never: notifications, panels without fields.</summary>
    None,

    /// <summary>Always while shown: a launcher.</summary>
    Exclusive,

    /// <summary>When clicked, like a window: a panel with a search field.</summary>
    OnDemand,
}

/// <summary>Where and how a shell surface is shown.</summary>
public sealed record ShellSurfaceOptions
{
    /// <summary>The layer; panels go on <see cref="ShellLayer.Top"/>.</summary>
    public ShellLayer Layer { get; init; } = ShellLayer.Top;

    /// <summary>The edges it sticks to; two opposite edges with a size of 0 stretch it between them.</summary>
    public ShellEdges Edges { get; init; } = ShellEdges.Bottom | ShellEdges.Left | ShellEdges.Right;

    /// <summary>Width in logical pixels; 0 to stretch between the left and right edges.</summary>
    public double Width { get; init; }

    /// <summary>Height in logical pixels; 0 to stretch between the top and bottom edges.</summary>
    public double Height { get; init; }

    /// <summary>The space windows keep away from its edge: the panel's height, 0 for none, -1 to ignore other panels.</summary>
    public int ExclusiveZone { get; init; }

    /// <summary>Space between the surface and its edges.</summary>
    public Thickness Margin { get; init; }

    /// <summary>When it gets the keyboard.</summary>
    public ShellKeyboard Keyboard { get; init; } = ShellKeyboard.None;

    /// <summary>What it is, for the compositor's rules (<c>reika-panel</c>, <c>reika-launcher</c>, …).</summary>
    public string Namespace { get; init; } = "reika";

    /// <summary>The output by name (<see cref="ShellOutput.Name"/>); null for the one the compositor picks.</summary>
    public string? Output { get; init; }

    internal LayerShellOptions ToLayerShell() => new()
    {
        Layer = (LayerShellLayer)Layer,
        Anchor = (LayerShellAnchor)Edges,
        Width = Width,
        Height = Height,
        ExclusiveZone = ExclusiveZone,
        Margin = Margin,
        KeyboardInteractivity = (LayerShellKeyboardInteractivity)Keyboard,
        Namespace = Namespace,
        OutputName = Output,
    };
}

/// <summary>
/// A shell surface (a panel, launcher, notification, or wallpaper) as an
/// Avalonia window: anchored to output edges, outside the window stack,
/// without decorations or a taskbar entry. Its popups (menus, tooltips,
/// the select list) and text input work as in any window. It closes by
/// itself when the compositor takes it away, as when its output is
/// unplugged; <see cref="PerOutput{T}"/> makes it again where needed.
/// </summary>
public class ShellWindow : Window
{
    readonly IWindowImpl _impl;

    /// <summary>Creates the surface; it shows with <see cref="Window.Show()"/>.</summary>
    /// <exception cref="ArgumentException">The options are not valid (see <see cref="ShellSurfaceOptions"/>).</exception>
    /// <exception cref="InvalidOperationException">The compositor offers no layer shell.</exception>
    public ShellWindow(ShellSurfaceOptions options)
        : this(options, Create(options))
    {
    }

    ShellWindow(ShellSurfaceOptions options, IWindowImpl impl)
        : base(impl)
    {
        _impl = impl;
        Options = options;
    }

    /// <summary>Whether the compositor offers shell surfaces (<c>zwlr_layer_shell_v1</c>).</summary>
    public static bool IsSupported => WaylandLayerShell.IsSupported;

    /// <summary>The options as they are now, with the changes made since.</summary>
    public ShellSurfaceOptions Options { get; private set; }

    /// <inheritdoc/>
    protected override Type StyleKeyOverride => typeof(Window);

    LayerShellSurface Surface => WaylandLayerShell.GetSurface(_impl)
        ?? throw new InvalidOperationException("Not a layer surface.");

    /// <summary>Changes the space windows keep away from its edge (an auto-hiding panel sets 0).</summary>
    public void SetExclusiveZone(int zone)
    {
        Surface.SetExclusiveZone(zone);
        Options = Options with { ExclusiveZone = zone };
    }

    /// <summary>Changes the space between it and its edges (a negative margin slides it out of view).</summary>
    public void SetMargin(Thickness margin)
    {
        Surface.SetMargin(margin);
        Options = Options with { Margin = margin };
    }

    /// <summary>Moves it to other edges (the panel's position setting).</summary>
    public void SetEdges(ShellEdges edges)
    {
        Surface.SetAnchor((LayerShellAnchor)edges);
        Options = Options with { Edges = edges };
    }

    /// <summary>Changes when it gets the keyboard (a panel takes it while its search is open).</summary>
    public void SetKeyboard(ShellKeyboard keyboard)
    {
        Surface.SetKeyboardInteractivity((LayerShellKeyboardInteractivity)keyboard);
        Options = Options with { Keyboard = keyboard };
    }

    static IWindowImpl Create(ShellSurfaceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!WaylandLayerShell.IsSupported)
            throw new InvalidOperationException("The compositor offers no layer shell (zwlr_layer_shell_v1).");
        return WaylandLayerShell.CreateWindowImpl(options.ToLayerShell());
    }
}
