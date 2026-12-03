// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia.Wayland;

namespace Reika.UI.Tests;

public sealed class CompositorLossTests
{
    [Fact]
    public void ALostConnectionIsTheCompositorGoing() =>
        Assert.True(CompositorLoss.IsCompositorGone(new AvaloniaWaylandException("Connection lost")));

    [Fact]
    public void AProtocolErrorIsAFailure() =>
        Assert.False(CompositorLoss.IsCompositorGone(new AvaloniaWaylandProtocolErrorException()));

    [Fact]
    public void AReadErrorIsAFailure() =>
        Assert.False(CompositorLoss.IsCompositorGone(new AvaloniaWaylandPollException()));

    [Fact]
    public void OtherExceptionsAreFailures() =>
        Assert.False(CompositorLoss.IsCompositorGone(new InvalidOperationException()));
}
