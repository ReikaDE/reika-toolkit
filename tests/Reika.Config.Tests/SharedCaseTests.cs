// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Reflection;
using Tomlyn.Model;

namespace Reika.Config.Tests;

/// <summary>
/// The settings cases shared with <c>reika-config</c> (Rust), from
/// <c>reika-epoch/tests/config</c> (its README has the format). CI checks
/// reika-epoch out as <c>.reika-epoch</c>; locally it is the checkout beside
/// this one, or <c>REIKA_EPOCH</c>.
/// </summary>
public sealed class SharedCaseTests
{
    static string? CasesDirectory()
    {
        var root = typeof(SharedCaseTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "RepositoryRoot").Value!;
        string?[] candidates =
        [
            Environment.GetEnvironmentVariable("REIKA_EPOCH"),
            Path.Combine(root, ".reika-epoch"),
            Path.Combine(root, "..", "reika-epoch"),
        ];
        return candidates.OfType<string>()
            .Select(c => Path.GetFullPath(Path.Combine(c, "tests", "config")))
            .FirstOrDefault(Directory.Exists);
    }

    public static TheoryData<string> Cases()
    {
        var data = new TheoryData<string>();
        var dir = CasesDirectory();
        if (dir is null)
        {
            // Never silently in CI.
            if (Environment.GetEnvironmentVariable("CI") is not null)
                throw new InvalidOperationException("reika-epoch/tests/config not found; CI must check reika-epoch out as .reika-epoch.");
            data.Add("");
            return data;
        }
        foreach (var c in Directory.GetDirectories(dir).Where(d => File.Exists(Path.Combine(d, "case.toml"))).Order())
            data.Add(Path.GetFileName(c));
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Case(string name)
    {
        Assert.SkipWhen(name.Length == 0, "No reika-epoch checkout: set REIKA_EPOCH.");
        var dir = Path.Combine(CasesDirectory()!, name);
        var (spec, _) = ConfigLoader.Parse(null, File.ReadAllText(Path.Combine(dir, "case.toml")));
        var schema = new ConfigSchema(
            File.ReadAllText(Path.Combine(dir, "defaults.toml")),
            (long)spec["version"],
            Strings(spec, "free-tables"))
        { CheckTypes = false };
        var layers = new ConfigLayers(Strings(spec, "layers").Select(l => Path.Combine(dir, l)));

        if (spec.TryGetValue("error", out var e) && e is TomlTable error)
        {
            var thrown = Assert.Throws<ConfigException>(() => ConfigLoader.Load(schema, layers));
            var layer = (string)error["layer"];
            Assert.Equal(layer == "defaults" ? null : Path.Combine(dir, layer), thrown.FilePath);
            if (error.TryGetValue("line", out var line))
                Assert.True((long)line == thrown.Line, $"line {thrown.Line}, expected {line}: {thrown.Message}");
            return;
        }

        var loaded = ConfigLoader.Load(schema, layers);
        var (expected, _) = ConfigLoader.Parse(null, File.ReadAllText(Path.Combine(dir, (string)spec["expected"])));
        Assert.True(TomlEquality.Equal(expected, loaded.Table),
            $"merged settings differ:\n{TomlEquality.Show(loaded.Table)}\nexpected:\n{TomlEquality.Show(expected)}");

        var want = new List<ConfigWarning>();
        if (spec.TryGetValue("warnings", out var ws))
        {
            foreach (var w in Tables(ws))
            {
                var path = Path.Combine(dir, (string)w["layer"]);
                want.Add((string)w["kind"] switch
                {
                    "unknown-key" => new ConfigWarning(ConfigWarningKind.UnknownKey, path, Key: (string)w["key"]),
                    "old-version" => new ConfigWarning(ConfigWarningKind.OldVersion, path, FileVersion: (long)w["version"], CurrentVersion: schema.Version),
                    var other => throw new InvalidOperationException($"Unknown warning kind {other}."),
                });
            }
        }
        Assert.Equal(want.OrderBy(w => w.ToString()), loaded.Warnings.OrderBy(w => w.ToString()));
    }

    static string[] Strings(TomlTable table, string key) =>
        table.TryGetValue(key, out var v) && v is TomlArray a ? [.. a.Cast<string>()] : [];

    static IEnumerable<TomlTable> Tables(object value) => value switch
    {
        TomlTableArray ta => ta,
        TomlArray a => a.Cast<TomlTable>(),
        _ => [],
    };
}
