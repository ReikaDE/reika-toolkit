// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Config;

/// <summary>What a warning is about.</summary>
public enum ConfigWarningKind
{
    /// <summary>A key the defaults do not have (outside free tables); it is still merged.</summary>
    UnknownKey,

    /// <summary>A file written for an older settings version; it is still used.</summary>
    OldVersion,
}

/// <summary>Something in a layer that was used anyway.</summary>
/// <param name="Kind">What it is about.</param>
/// <param name="FilePath">The layer's file.</param>
/// <param name="Key">The dotted path, for <see cref="ConfigWarningKind.UnknownKey"/>.</param>
/// <param name="FileVersion">The file's version, for <see cref="ConfigWarningKind.OldVersion"/>.</param>
/// <param name="CurrentVersion">The component's version, for <see cref="ConfigWarningKind.OldVersion"/>.</param>
public sealed record ConfigWarning(ConfigWarningKind Kind, string FilePath, string? Key = null, long? FileVersion = null, long? CurrentVersion = null)
{
    /// <summary>The warning as the compositor writes it.</summary>
    public override string ToString() => Kind switch
    {
        ConfigWarningKind.UnknownKey => $"{FilePath}: unknown setting `{Key}`, ignored",
        _ => $"{FilePath}: written for settings version {FileVersion} (current {CurrentVersion}); check it against the defaults",
    };
}
