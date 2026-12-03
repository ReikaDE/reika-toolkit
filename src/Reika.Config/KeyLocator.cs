// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Tomlyn.Syntax;

namespace Reika.Config;

/// <summary>Finds where a dotted key is set in a TOML file, for error messages.</summary>
internal static class KeyLocator
{
    /// <summary>The 1-based line and column of the value set for <paramref name="dotted"/>, or of the table that holds it.</summary>
    public static (int Line, int Column)? Find(DocumentSyntax document, string dotted)
    {
        foreach (var kv in document.KeyValues)
        {
            if (Match(kv, "", dotted) is { } at)
                return at;
        }
        foreach (var table in document.Tables)
        {
            if (table is not TableSyntax || table.Name is null)
                continue;
            var name = Text(table.Name);
            if (name == dotted)
                return Position(table);
            foreach (var item in table.Items)
            {
                if (item is KeyValueSyntax kv && Match(kv, name, dotted) is { } at)
                    return at;
            }
        }
        return null;
    }

    static (int, int)? Match(KeyValueSyntax kv, string prefix, string dotted)
    {
        if (kv.Key is null)
            return null;
        var key = Text(kv.Key);
        var full = prefix.Length == 0 ? key : $"{prefix}.{key}";
        if (full == dotted)
            return Position(kv.Value ?? (SyntaxNode)kv);
        // Inside an inline table, or below a dotted key.
        if (dotted.StartsWith(full + ".", StringComparison.Ordinal))
            return Position(kv);
        return null;
    }

    static (int, int) Position(SyntaxNode node) => (node.Span.Start.Line + 1, node.Span.Start.Column + 1);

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
