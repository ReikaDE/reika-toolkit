// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Tomlyn;
using Tomlyn.Model;
using Tomlyn.Parsing;
using Tomlyn.Syntax;

namespace Reika.Config;

/// <summary>
/// Loads layered settings the way <c>reika-config</c> (Rust) does, so the
/// compositor and the shell read the same files alike: the built-in
/// defaults, then each layer, merged key by key through tables; any other
/// value, arrays included, replaces the one below. The cases in
/// <c>reika-epoch/tests/config</c> hold both to that.
/// </summary>
public static class ConfigLoader
{
    /// <summary>Loads the settings from the defaults and every layer.</summary>
    /// <exception cref="ConfigException">A layer, or the defaults, cannot be used.</exception>
    public static ConfigSettings Load(ConfigSchema schema, ConfigLayers layers)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(layers);
        var (defaults, _) = Parse(null, schema.Defaults);
        var merged = Clone(defaults);
        var warnings = new List<ConfigWarning>();
        foreach (var path in layers.Paths)
        {
            string text;
            try
            {
                text = File.ReadAllText(path);
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                continue;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new ConfigException(path, null, null, e.Message);
            }
            var (table, document) = Parse(path, text);
            if (table.TryGetValue("version", out var v) && v is long version)
            {
                if (version > schema.Version)
                    throw new ConfigException(path, null, null,
                        $"written for settings version {version}; this version understands up to {schema.Version}");
                if (version < schema.Version)
                    warnings.Add(new ConfigWarning(ConfigWarningKind.OldVersion, path, FileVersion: version, CurrentVersion: schema.Version));
            }
            foreach (var key in UnknownKeys(table, defaults, "", schema.FreeTables))
                warnings.Add(new ConfigWarning(ConfigWarningKind.UnknownKey, path, Key: key));
            if (schema.CheckTypes)
                CheckTypes(path, document, table, defaults, "", schema.FreeTables);
            Merge(merged, table);
        }
        return new ConfigSettings(merged, warnings);
    }

    /// <summary>
    /// Reads one TOML file that is not layered (a theme, for example), with
    /// the same checks as settings. Errors carry the file, line, and column.
    /// </summary>
    public static TomlTable ReadFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ConfigException(path, null, null, e.Message);
        }
        return Parse(path, text).Table;
    }

    /// <summary>Parses TOML text, as <see cref="ReadFile"/> reads a file; <paramref name="name"/> names it in errors.</summary>
    public static TomlTable ParseText(string? name, string text) => Parse(name, text).Table;

    /// <summary>Parses one file; TOML errors carry their line and column.</summary>
    internal static (TomlTable Table, DocumentSyntax Document) Parse(string? path, string text)
    {
        // The validating parser rejects what TOML forbids (a key or table
        // defined twice), which Tomlyn's table reader lets through.
        var document = SyntaxParser.Parse(text, path ?? "defaults", validate: true);
        foreach (var d in document.Diagnostics)
        {
            if (d.Kind == DiagnosticMessageKind.Error)
                throw new ConfigException(path, d.Span.Start.Line + 1, d.Span.Start.Column + 1, d.Message);
        }
        try
        {
            return (TomlSerializer.Deserialize<TomlTable>(text, TomlContext.Default) ?? [], document);
        }
        catch (TomlException e)
        {
            var inner = e;
            while (inner.InnerException is TomlException next)
                inner = next;
            throw new ConfigException(path, inner.Line, inner.Column, FirstLine(inner.Message));
        }
    }

    static string FirstLine(string message)
    {
        var line = message.Split('\n')[0];
        // "(3,7) : error : Unexpected token" -> "Unexpected token"
        var marker = line.IndexOf(" : error : ", StringComparison.Ordinal);
        return marker >= 0 ? line[(marker + 11)..] : line;
    }

    /// <summary>Overrides <paramref name="target"/> with <paramref name="over"/>, key by key through tables.</summary>
    public static void Merge(TomlTable target, TomlTable over)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(over);
        foreach (var (key, value) in over)
        {
            if (target.TryGetValue(key, out var below) && below is TomlTable b && value is TomlTable o)
                Merge(b, o);
            else
                target[key] = Clone(value);
        }
    }

    /// <summary>Keys of <paramref name="layer"/> that the defaults do not have, outside free tables.</summary>
    static IEnumerable<string> UnknownKeys(TomlTable layer, TomlTable defaults, string prefix, IReadOnlyList<string> free)
    {
        foreach (var (key, value) in layer)
        {
            var path = prefix.Length == 0 ? key : $"{prefix}.{key}";
            if (!defaults.TryGetValue(key, out var d))
            {
                if (!(key == "version" && prefix.Length == 0))
                    yield return path;
            }
            else if (d is TomlTable dt && value is TomlTable lt && !free.Contains(path))
            {
                foreach (var inner in UnknownKeys(lt, dt, path, free))
                    yield return inner;
            }
        }
    }

    static void CheckTypes(string path, DocumentSyntax document, TomlTable layer, TomlTable defaults, string prefix, IReadOnlyList<string> free)
    {
        foreach (var (key, value) in layer)
        {
            var dotted = prefix.Length == 0 ? key : $"{prefix}.{key}";
            if (!defaults.TryGetValue(key, out var d) || free.Contains(dotted))
                continue;
            var want = KindOf(d);
            var have = KindOf(value);
            if (want != have && !(want == "float" && have == "integer"))
            {
                var at = KeyLocator.Find(document, dotted);
                throw new ConfigException(path, at?.Line, at?.Column, $"`{dotted}`: expected {Article(want)}, found {Article(have)}");
            }
            if (d is TomlTable dt && value is TomlTable lt)
                CheckTypes(path, document, lt, dt, dotted, free);
        }
    }

    static string KindOf(object? value) => value switch
    {
        string => "string",
        long => "integer",
        double => "float",
        bool => "boolean",
        TomlDateTime => "date",
        TomlTable => "table",
        TomlArray or TomlTableArray => "array",
        _ => "value",
    };

    static string Article(string kind) => kind is "integer" or "array" ? $"an {kind}" : $"a {kind}";

    internal static TomlTable Clone(TomlTable table)
    {
        var copy = new TomlTable();
        foreach (var (key, value) in table)
            copy[key] = Clone(value);
        return copy;
    }

    static object Clone(object value) => value switch
    {
        TomlTable t => Clone(t),
        TomlArray a => CloneArray(a),
        TomlTableArray ta => CloneTables(ta),
        _ => value,
    };

    static TomlArray CloneArray(TomlArray array)
    {
        var copy = new TomlArray(array.Count);
        foreach (var item in array)
            copy.Add(item is null ? null : Clone(item));
        return copy;
    }

    static TomlTableArray CloneTables(TomlTableArray tables)
    {
        var copy = new TomlTableArray();
        foreach (var t in tables)
            copy.Add(Clone(t));
        return copy;
    }
}
