// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Tomlyn.Model;

namespace Reika.Config;

/// <summary>Merged settings, and the warnings found while loading them.</summary>
public sealed class ConfigSettings
{
    internal ConfigSettings(TomlTable table, IReadOnlyList<ConfigWarning> warnings)
    {
        Table = table;
        Warnings = warnings;
    }

    /// <summary>Every setting, merged.</summary>
    public TomlTable Table { get; }

    /// <summary>What was used anyway: unknown keys, old versions.</summary>
    public IReadOnlyList<ConfigWarning> Warnings { get; }

    /// <summary>
    /// The value at a dotted path (<c>look.theme</c>). Every key of the
    /// defaults is there with the defaults' type, so a missing key or another
    /// type is a mistake in the program. An integer is read as a float.
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such key, or another type.</exception>
    public T Get<T>(string dotted) =>
        TryGet<T>(dotted, out var value) ? value : throw new KeyNotFoundException($"No setting `{dotted}` of type {typeof(T).Name}.");

    /// <summary>The value at a dotted path, if it is there with that type.</summary>
    public bool TryGet<T>(string dotted, out T value)
    {
        ArgumentNullException.ThrowIfNull(dotted);
        object? current = Table;
        foreach (var part in dotted.Split('.'))
        {
            if (current is not TomlTable table || !table.TryGetValue(part, out current))
            {
                value = default!;
                return false;
            }
        }
        if (current is T t)
        {
            value = t;
            return true;
        }
        if (typeof(T) == typeof(double) && current is long l)
        {
            value = (T)(object)(double)l;
            return true;
        }
        value = default!;
        return false;
    }
}
