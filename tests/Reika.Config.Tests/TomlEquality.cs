// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Tomlyn.Model;

namespace Reika.Config.Tests;

/// <summary>Compares TOML values as values: an array of tables equals an array holding the same tables.</summary>
static class TomlEquality
{
    public static bool Equal(object? a, object? b) => (Normalize(a), Normalize(b)) switch
    {
        (TomlTable x, TomlTable y) => x.Count == y.Count && x.All(kv => y.TryGetValue(kv.Key, out var v) && Equal(kv.Value, v)),
        (List<object?> x, List<object?> y) => x.Count == y.Count && x.Zip(y).All(p => Equal(p.First, p.Second)),
        var (x, y) => Equals(x, y),
    };

    static object? Normalize(object? value) => value switch
    {
        TomlTableArray ta => ta.Cast<object?>().ToList(),
        TomlArray a => a.ToList(),
        _ => value,
    };

    public static string Show(object? value, string indent = "") => Normalize(value) switch
    {
        TomlTable t => string.Join("\n", t.OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => $"{indent}{kv.Key} = {(Normalize(kv.Value) is TomlTable ? "\n" + Show(kv.Value, indent + "  ") : Show(kv.Value))}")),
        List<object?> l => "[" + string.Join(", ", l.Select(v => Show(v))) + "]",
        string s => $"\"{s}\"",
        var v => v?.ToString() ?? "null",
    };
}
