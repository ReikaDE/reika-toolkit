// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text;
using Tomlyn.Parsing;
using Tomlyn.Syntax;

namespace Reika.Config;

/// <summary>
/// Changes one key of a settings file and keeps everything else as it was:
/// comments, blank lines, order, and keys it does not know. What a settings
/// program writes into the user's own file.
/// <list type="bullet">
/// <item>A file with a mistake is never changed: <see cref="ConfigException"/>
/// with its line and column.</item>
/// <item>A key that is set replaces its value where it is, even a value over
/// several lines, or a key written as a dotted key above its table.</item>
/// <item>A new key goes after the last key of its table; a new table goes
/// at the end of the file. A new file starts with <c>version = 1</c>.</item>
/// <item>A key inside an inline table, or in an array of tables, is not
/// changed: the exception says so, and the file is the place to change it.</item>
/// </list>
/// Values are TOML text: use <see cref="String"/>, <see cref="Array"/>,
/// <see cref="Bool"/>, <see cref="Integer"/>, and <see cref="Float"/>.
/// <see cref="Set"/> and <see cref="Remove"/> change a file; <see cref="With"/>
/// and <see cref="Without"/> change text.
/// </summary>
public static class ConfigEditor
{
    /// <summary>
    /// Reads the file (none is an empty one), changes it, and writes it with
    /// <see cref="ConfigFiles.WriteAtomic"/> only if the text changed.
    /// </summary>
    /// <exception cref="ConfigException">The file has a mistake, or the key cannot be changed here.</exception>
    /// <exception cref="IOException">The file cannot be read or written.</exception>
    public static void Edit(string path, Func<string, string> change)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(change);
        var text = File.Exists(path) ? File.ReadAllText(path) : "";
        var changed = change(text);
        if (changed != text)
            ConfigFiles.WriteAtomic(path, changed);
    }

    /// <summary>Sets <c>key = value</c> in the file at <paramref name="path"/>.</summary>
    /// <inheritdoc cref="Edit"/>
    public static void Set(string path, string table, string key, string value)
        => Edit(path, text => With(text, table, key, value, path));

    /// <summary>Removes the key from the file at <paramref name="path"/>, so the layers below apply.</summary>
    /// <inheritdoc cref="Edit"/>
    public static void Remove(string path, string table, string key)
        => Edit(path, text => Without(text, table, key, path));

    /// <summary>
    /// The text with <c>key = value</c> in <paramref name="table"/> (a dotted
    /// name such as <c>tray.visibility</c>; empty for the top of the file).
    /// </summary>
    /// <param name="text">The file's text.</param>
    /// <param name="table">The table's dotted name; empty for the top.</param>
    /// <param name="key">The key in the table.</param>
    /// <param name="value">The value as TOML text, such as <c>"shown"</c> or <c>["a", "b"]</c>.</param>
    /// <param name="name">The file, for errors.</param>
    /// <exception cref="ConfigException">The text has a mistake, or the key cannot be changed here.</exception>
    /// <exception cref="ArgumentException">The value is not one TOML value.</exception>
    public static string With(string text, string table, string key, string value, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);
        CheckValue(value);
        var document = Parse(text, name);
        var full = Join(table, key);
        string result;
        if (Find(document, full, name) is { } kv)
        {
            var span = kv.Value!.Span;
            result = text[..span.Offset] + value + text[(span.Offset + span.Length)..];
        }
        else
            result = Add(text, document, table, key, value);
        // What was written must read back, as one more check against a file
        // made worse.
        Parse(result, name);
        return result;
    }

    /// <summary>The text without the key, so the layers below apply; the same text if it is not set.</summary>
    /// <inheritdoc cref="With" path="/param"/>
    /// <exception cref="ConfigException">The text has a mistake, or the key cannot be changed here.</exception>
    public static string Without(string text, string table, string key, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(key);
        var document = Parse(text, name);
        if (Find(document, Join(table, key), name) is not { } kv)
            return text;
        // The key's whole lines: from the start of its first line to the end
        // of the line its value (and a comment after it) ends on.
        var start = LineStart(text, kv.Span.Offset);
        var end = LineEnd(text, kv.Value!.Span.Offset + kv.Value.Span.Length);
        var result = text[..start] + text[end..];
        Parse(result, name);
        return result;
    }

    /// <summary>A TOML key: bare when it can be, else a basic string.</summary>
    public static string Key(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key.Length > 0 && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ? key : String(key);
    }

    /// <summary>A TOML basic string.</summary>
    public static string String(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var b = new StringBuilder("\"");
        foreach (var c in value)
        {
            b.Append(c switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                '\t' => "\\t",
                _ when char.IsControl(c) => $"\\u{(int)c:X4}",
                _ => c.ToString(),
            });
        }
        return b.Append('"').ToString();
    }

    /// <summary>A TOML array of basic strings, on one line.</summary>
    public static string Array(IEnumerable<string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return "[" + string.Join(", ", values.Select(String)) + "]";
    }

    /// <summary>A TOML boolean.</summary>
    public static string Bool(bool value) => value ? "true" : "false";

    /// <summary>A TOML integer.</summary>
    public static string Integer(long value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>A TOML float: always with a point, so it reads back as a float.</summary>
    public static string Float(double value)
    {
        if (!double.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value), "a setting is a finite number");
        var s = value.ToString("R", CultureInfo.InvariantCulture);
        return s.Contains('.', StringComparison.Ordinal) || s.Contains('E', StringComparison.Ordinal) ? s : s + ".0";
    }

    static DocumentSyntax Parse(string text, string? name)
    {
        var document = SyntaxParser.Parse(text, name ?? "settings", validate: true);
        foreach (var d in document.Diagnostics)
        {
            if (d.Kind == DiagnosticMessageKind.Error)
                throw new ConfigException(name, d.Span.Start.Line + 1, d.Span.Start.Column + 1, d.Message);
        }
        return document;
    }

    static void CheckValue(string value)
    {
        // One value on one line, and nothing after it (not even a comment).
        var document = value.Contains('\n', StringComparison.Ordinal) ? null : SyntaxParser.Parse($"v = {value}\n", "value", validate: true);
        if (document is null || document.HasErrors || document.KeyValues.ChildrenCount != 1 || document.Tables.ChildrenCount != 0
            || document.KeyValues.GetChild(0)?.Value is not { } parsed || parsed.Span.Offset != 4 || parsed.Span.Length != value.Length)
            throw new ArgumentException($"not one TOML value: {value}", nameof(value));
    }

    static string Join(string table, string key) => table.Length == 0 ? key : $"{table}.{key}";

    /// <summary>Where the key is set: a key/value whose whole dotted name is <paramref name="full"/>.</summary>
    static KeyValueSyntax? Find(DocumentSyntax document, string full, string? name)
    {
        var found = Search(document.KeyValues, "", full, name);
        foreach (var t in document.Tables)
        {
            if (found is not null)
                break;
            if (t.Name is null)
                continue;
            var tableName = Text(t.Name);
            if (t is TableArraySyntax)
            {
                if (full.StartsWith(tableName + ".", StringComparison.Ordinal))
                    throw Unchangeable(name, t, $"{full} is in an array of tables ([[{tableName}]])");
                continue;
            }
            found = Search(t.Items, tableName, full, name);
        }
        return found;
    }

    static KeyValueSyntax? Search(IEnumerable<SyntaxNode> items, string prefix, string full, string? name)
    {
        foreach (var item in items)
        {
            if (item is not KeyValueSyntax { Key: not null, Value: not null } kv)
                continue;
            var key = Join(prefix, Text(kv.Key));
            if (key == full)
                return kv;
            if (full.StartsWith(key + ".", StringComparison.Ordinal) && kv.Value is InlineTableSyntax)
                throw Unchangeable(name, kv, $"{full} is in an inline table ({key} = {{ … }})");
        }
        return null;
    }

    static ConfigException Unchangeable(string? name, SyntaxNode at, string what)
        => new(name, at.Span.Start.Line + 1, at.Span.Start.Column + 1, $"{what}; change it in the file");

    /// <summary>The text with a new key: after its table's last key, or in a new table at the end.</summary>
    static string Add(string text, DocumentSyntax document, string table, string key, string value)
    {
        var line = $"{Key(key)} = {value}";
        var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        if (text.Trim().Length == 0)
            text = "version = 1" + newline;
        else if (!text.EndsWith('\n'))
            text += newline;

        IEnumerable<SyntaxNode>? items = null;
        SyntaxNode? header = null;
        if (table.Length == 0)
            items = document.KeyValues;
        else
        {
            foreach (var t in document.Tables)
            {
                if (t is TableSyntax && t.Name is not null && Text(t.Name) == table)
                {
                    items = t.Items;
                    header = t.Name;
                }
            }
        }
        if (items is null)
        {
            // A new table at the end, after a blank line.
            var gap = text.EndsWith(newline + newline, StringComparison.Ordinal) ? "" : newline;
            return text + gap + $"[{string.Join('.', table.Split('.').Select(Key))}]" + newline + line + newline;
        }
        var last = items.OfType<KeyValueSyntax>().LastOrDefault(kv => kv.Value is not null);
        int at;
        if (last is not null)
            at = LineEnd(text, last.Value!.Span.Offset + last.Value.Span.Length);
        else if (header is not null)
            at = LineEnd(text, header.Span.Offset + header.Span.Length);
        else
        {
            // No key at the top yet: before the first table, or at the end.
            var first = document.Tables.FirstOrDefault();
            at = first is null ? text.Length : LineStart(text, FirstOffset(first));
        }
        return text[..at] + line + newline + text[at..];
    }

    /// <summary>Where a table starts, comments above it included.</summary>
    static int FirstOffset(SyntaxNode node)
    {
        var offset = node.Span.Offset;
        if (node.LeadingTrivia is { Count: > 0 } trivia)
            offset = Math.Min(offset, trivia[0].Span.Offset);
        return offset;
    }

    static int LineStart(string text, int offset)
    {
        var i = Math.Min(offset, text.Length);
        while (i > 0 && text[i - 1] != '\n')
            i--;
        return i;
    }

    /// <summary>Just past the newline that ends the line holding <paramref name="offset"/>.</summary>
    static int LineEnd(string text, int offset)
    {
        var i = text.IndexOf('\n', Math.Min(offset, text.Length));
        return i < 0 ? text.Length : i + 1;
    }

    static string Text(KeySyntax key)
    {
        var parts = new List<string> { Part(key.Key) };
        foreach (var dot in key.DotKeys)
            parts.Add(Part(dot.Key));
        return string.Join('.', parts);
    }

    static string Part(BareKeyOrStringValueSyntax? part) => part switch
    {
        BareKeySyntax bare => bare.Key?.Text ?? "",
        StringValueSyntax quoted => quoted.Value ?? "",
        _ => "",
    };
}
