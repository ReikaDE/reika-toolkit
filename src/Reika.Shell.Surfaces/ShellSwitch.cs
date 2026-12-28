// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Shell.Surfaces;

/// <summary>
/// The window switcher (Alt+Tab) as the compositor has it. The compositor
/// has the keys and the order, and switches when they are let go; the shell
/// shows it (<see cref="ShellWindows.ShowSwitcher"/>).
/// </summary>
/// <param name="Serial">Names it, from when it opens until it is over.</param>
/// <param name="Output">The output to show it on (<see cref="ShellOutput.Name"/>).</param>
/// <param name="Windows">The windows' <see cref="ShellToplevel.Identifier"/>s, most recently used first.</param>
/// <param name="Selected">The selected window's identifier.</param>
public sealed record ShellSwitch(uint Serial, string Output, IReadOnlyList<string> Windows, string Selected);
