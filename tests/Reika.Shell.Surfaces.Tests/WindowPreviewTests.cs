// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;
using Placement = Reika.Shell.Surfaces.WindowPreview.Placement;

namespace Reika.Shell.Surfaces.Tests;

/// <summary>The regions of previews that are partly out of view.</summary>
public sealed class WindowPreviewTests
{
    static readonly Rect Area = new(10.5, 20.5, 100, 50);

    [Fact]
    public void APreviewInFullViewNeedsNoRegion()
        => Assert.Equal(new Placement(Area, null, null), Placement.Of(Area, new Rect(0, 0, 400, 300), null));

    [Fact]
    public void ClippedEdgesRoundInwardAndOthersOutward()
        => Assert.Equal(new PixelRect(10, 31, 101, 40),
            Placement.Of(Area, new Rect(0, 30.2, 400, 300), null).Visible);

    [Fact]
    public void APreviewOutOfViewIsNotDrawn()
    {
        Assert.Equal(default, Placement.Of(Area, new Rect(0, 0, 400, 20), null));
        Assert.Equal(default, Placement.Of(Area, new Rect(0, 70.2, 400, 100), null));
    }
}
