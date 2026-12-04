// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Wayland;

namespace Reika.Shell.Surfaces.Tests;

/// <summary>The options reach the layer shell as given: the enums are cast, so their values must match.</summary>
public sealed class OptionsTests
{
    [Fact]
    public void EveryLayerMapsToTheSameName()
    {
        foreach (var layer in Enum.GetValues<ShellLayer>())
            Assert.Equal(layer.ToString(), new ShellSurfaceOptions { Layer = layer }.ToLayerShell().Layer.ToString());
    }

    [Fact]
    public void EveryEdgeMapsToTheSameName()
    {
        foreach (var edge in Enum.GetValues<ShellEdges>())
            Assert.Equal(edge.ToString(), new ShellSurfaceOptions { Edges = edge }.ToLayerShell().Anchor.ToString());
        Assert.Equal(LayerShellAnchor.Bottom | LayerShellAnchor.Left | LayerShellAnchor.Right, new ShellSurfaceOptions().ToLayerShell().Anchor);
    }

    [Fact]
    public void EveryKeyboardModeMapsToTheSameName()
    {
        foreach (var keyboard in Enum.GetValues<ShellKeyboard>())
            Assert.Equal(keyboard.ToString(), new ShellSurfaceOptions { Keyboard = keyboard }.ToLayerShell().KeyboardInteractivity.ToString());
    }

    [Fact]
    public void TheRestIsCopied()
    {
        var options = new ShellSurfaceOptions
        {
            Width = 0,
            Height = 44,
            ExclusiveZone = 44,
            Margin = new Thickness(1, 2, 3, 4),
            Namespace = "reika-panel",
            Output = "DP-1",
        }.ToLayerShell();
        Assert.Equal(0, options.Width);
        Assert.Equal(44, options.Height);
        Assert.Equal(44, options.ExclusiveZone);
        Assert.Equal(new Thickness(1, 2, 3, 4), options.Margin);
        Assert.Equal("reika-panel", options.Namespace);
        Assert.Equal("DP-1", options.OutputName);
    }
}
