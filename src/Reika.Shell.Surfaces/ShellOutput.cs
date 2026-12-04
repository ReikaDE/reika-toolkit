// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Shell.Surfaces;

/// <summary>
/// An output as the compositor names it (<c>wl_output.name</c>: the
/// connector, such as <c>DP-1</c>). Surfaces are placed by this name, never
/// by an index or by <c>Screen.Bounds</c>.
/// </summary>
/// <param name="Name">The connector's name, stable while it is plugged in.</param>
/// <param name="Description">The compositor's description, for people.</param>
/// <param name="Make">The monitor's maker.</param>
/// <param name="Model">The monitor's model.</param>
/// <param name="PixelWidth">The current mode's width in pixels.</param>
/// <param name="PixelHeight">The current mode's height in pixels.</param>
public sealed record ShellOutput(string Name, string? Description, string? Make, string? Model, int PixelWidth, int PixelHeight);
