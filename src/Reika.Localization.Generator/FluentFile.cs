// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Reika.Localization.Generator;

/// <summary>A message in a Fluent file, as far as the generator needs it.</summary>
internal sealed class FluentMessage
{
    public FluentMessage(string id, int line)
    {
        Id = id;
        Line = line;
    }

    public string Id { get; }

    /// <summary>0-based.</summary>
    public int Line { get; }

    /// <summary>Variables (<c>$name</c>) in the order they first appear, in the value and the attributes.</summary>
    public List<string> Variables { get; } = new List<string>();

    public List<string> Attributes { get; } = new List<string>();
}

/// <summary>A line that is not Fluent.</summary>
internal sealed class FluentSyntaxError
{
    public FluentSyntaxError(int line, string message)
    {
        Line = line;
        Message = message;
    }

    /// <summary>0-based.</summary>
    public int Line { get; }

    public string Message { get; }
}

/// <summary>
/// A line-based reader of Fluent's structure: entries (<c>id = …</c>, terms
/// <c>-id = …</c>), attributes (<c>.name = …</c>), comments, and indented
/// continuation lines, collecting the variables each message uses. It does
/// not check the inside of patterns; Linguini reports those at run time and
/// the tests load every catalog.
/// </summary>
internal static class FluentFile
{
    static readonly Regex Entry = new Regex(@"^(-?)([a-zA-Z][a-zA-Z0-9_-]*)\s*=(.*)$", RegexOptions.CultureInvariant);
    static readonly Regex Attribute = new Regex(@"^\s+\.([a-zA-Z][a-zA-Z0-9_-]*)\s*=(.*)$", RegexOptions.CultureInvariant);
    // A variable inside a placeable or a function call: { $name }, NUMBER($n, …).
    static readonly Regex Variable = new Regex(@"(?<=[{(,:]\s*)\$([a-zA-Z][a-zA-Z0-9_-]*)", RegexOptions.CultureInvariant);

    public static (List<FluentMessage> Messages, List<FluentSyntaxError> Errors) Parse(string text)
    {
        var messages = new List<FluentMessage>();
        var errors = new List<FluentSyntaxError>();
        FluentMessage? current = null;
        var inTerm = false;
        var lines = text.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.Trim().Length == 0 || line.StartsWith("#", System.StringComparison.Ordinal))
                continue;
            if (line[0] == ' ' || line[0] == '\t')
            {
                if (current is null && !inTerm)
                {
                    errors.Add(new FluentSyntaxError(i, "An indented line outside a message."));
                    continue;
                }
                var attribute = Attribute.Match(line);
                if (attribute.Success && current is not null)
                    current.Attributes.Add(attribute.Groups[1].Value);
                if (current is not null)
                    AddVariables(current, line);
                continue;
            }
            var entry = Entry.Match(line);
            if (!entry.Success)
            {
                errors.Add(new FluentSyntaxError(i, "Expected a message (`id = text`), a term (`-id = text`), or a comment (`# …`)."));
                current = null;
                inTerm = false;
                continue;
            }
            inTerm = entry.Groups[1].Value == "-";
            current = null;
            if (inTerm)
                continue;
            current = new FluentMessage(entry.Groups[2].Value, i);
            AddVariables(current, entry.Groups[3].Value);
            messages.Add(current);
        }
        return (messages, errors);
    }

    static void AddVariables(FluentMessage message, string text)
    {
        foreach (Match m in Variable.Matches(text))
        {
            if (!message.Variables.Contains(m.Groups[1].Value))
                message.Variables.Add(m.Groups[1].Value);
        }
    }
}
