// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Config;

/// <summary>What a component's settings look like.</summary>
/// <param name="Defaults">
/// The built-in defaults: a commented TOML file compiled into the component,
/// so the documentation of every setting cannot drift from the code.
/// </param>
/// <param name="Version">The current settings version.</param>
/// <param name="FreeTables">Tables whose keys are free (key bindings, for example), by dotted path.</param>
public sealed record ConfigSchema(string Defaults, long Version, IReadOnlyList<string> FreeTables)
{
    /// <summary>
    /// Whether every layer's values must have the type of the default they
    /// replace (an integer is accepted for a float). On by default; the
    /// shared cases with <c>reika-config</c> turn it off, as the Rust crate
    /// leaves types to each component.
    /// </summary>
    public bool CheckTypes { get; init; } = true;
}
