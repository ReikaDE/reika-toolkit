// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text;

namespace Reika.Services.Notifications;

/// <summary>A piece of a notification's body with one style.</summary>
public readonly record struct MarkupRun(string Text, bool Bold = false, bool Italic = false, bool Underline = false);

/// <summary>
/// The body's markup, as the specification allows it: <c>b</c>, <c>i</c>,
/// <c>u</c>, <c>a</c> (shown as underlined text, not followed), <c>img</c>
/// (its <c>alt</c> text), and entities. Programs also send <c>br</c> and
/// <c>p</c>, which become line breaks. Anything else is dropped and its text
/// kept; a stray <c>&amp;</c> or <c>&lt;</c> stays as it is. Never an error.
/// </summary>
public static class NotificationMarkup
{
    /// <summary>The longest body read; the rest is cut off.</summary>
    public const int MaxLength = 4096;

    /// <summary>The body as styled runs, with neighbors of the same style joined.</summary>
    public static IReadOnlyList<MarkupRun> Parse(string body)
    {
        var runs = new List<MarkupRun>();
        var text = new StringBuilder();
        int bold = 0, italic = 0, underline = 0;
        if (body.Length > MaxLength)
            body = body[..MaxLength];

        void Flush()
        {
            if (text.Length == 0)
                return;
            var run = new MarkupRun(text.ToString(), bold > 0, italic > 0, underline > 0);
            text.Clear();
            if (runs.Count > 0 && runs[^1] with { Text = "" } == run with { Text = "" })
                runs[^1] = runs[^1] with { Text = runs[^1].Text + run.Text };
            else
                runs.Add(run);
        }

        void Style(ref int depth, bool closing)
        {
            Flush();
            depth = closing ? Math.Max(0, depth - 1) : depth + 1;
        }

        for (var i = 0; i < body.Length;)
        {
            var c = body[i];
            if (c == '&' && Entity(body, i, out var decoded, out var length))
            {
                text.Append(decoded);
                i += length;
                continue;
            }
            if (c == '<' && Tag(body, i) is { } tag)
            {
                switch (tag.Name)
                {
                    case "b" or "strong":
                        Style(ref bold, tag.Closing);
                        break;
                    case "i" or "em":
                        Style(ref italic, tag.Closing);
                        break;
                    case "u" or "a":
                        Style(ref underline, tag.Closing);
                        break;
                    case "br":
                        text.Append('\n');
                        break;
                    case "p" when tag.Closing:
                        text.Append('\n');
                        break;
                    case "img" when !tag.Closing:
                        text.Append(tag.Alt);
                        break;
                }
                i = tag.End;
                continue;
            }
            text.Append(c);
            i++;
        }
        Flush();
        // Trailing line breaks from </p> or <br>.
        if (runs.Count > 0)
        {
            var last = runs[^1] with { Text = runs[^1].Text.TrimEnd('\n') };
            if (last.Text.Length > 0)
                runs[^1] = last;
            else
                runs.RemoveAt(runs.Count - 1);
        }
        return runs;
    }

    /// <summary>The body as plain text.</summary>
    public static string ToPlainText(string body) => string.Concat(Parse(body).Select(r => r.Text));

    readonly record struct TagInfo(string Name, bool Closing, int End, string Alt);

    /// <summary>A tag starting at <paramref name="at"/>, or null when the <c>&lt;</c> is plain text.</summary>
    static TagInfo? Tag(string body, int at)
    {
        var end = body.IndexOf('>', at + 1);
        if (end < 0)
            return null;
        var inside = body.AsSpan(at + 1, end - at - 1).Trim();
        var closing = inside.StartsWith("/");
        if (closing)
            inside = inside[1..].TrimStart();
        if (inside.EndsWith("/"))
            inside = inside[..^1].TrimEnd();
        var nameLength = 0;
        if (inside.Length == 0 || !char.IsAsciiLetter(inside[0]))
            return null;
        while (nameLength < inside.Length && char.IsAsciiLetterOrDigit(inside[nameLength]))
            nameLength++;
        // "a < b" or "<3": not a tag.
        if (nameLength == 0 || (nameLength < inside.Length && !char.IsWhiteSpace(inside[nameLength])))
            return null;
        var name = inside[..nameLength].ToString().ToLowerInvariant();
        var alt = name == "img" ? Attribute(inside[nameLength..].ToString(), "alt") : "";
        return new TagInfo(name, closing, end + 1, alt);
    }

    static string Attribute(string attributes, string name)
    {
        var at = attributes.IndexOf(name + "=", StringComparison.OrdinalIgnoreCase);
        if (at < 0)
            return "";
        var start = at + name.Length + 1;
        if (start >= attributes.Length)
            return "";
        var quote = attributes[start];
        if (quote is not ('"' or '\''))
            return "";
        var end = attributes.IndexOf(quote, start + 1);
        return end < 0 ? "" : ToPlainText(attributes[(start + 1)..end]);
    }

    static bool Entity(string body, int at, out string decoded, out int length)
    {
        decoded = "";
        length = 0;
        var end = body.IndexOf(';', at + 1);
        if (end < 0 || end - at > 10)
            return false;
        var name = body.AsSpan(at + 1, end - at - 1);
        int code;
        switch (name)
        {
            case "amp":
                decoded = "&";
                break;
            case "lt":
                decoded = "<";
                break;
            case "gt":
                decoded = ">";
                break;
            case "quot":
                decoded = "\"";
                break;
            case "apos":
                decoded = "'";
                break;
            case "nbsp":
                decoded = " ";
                break;
            default:
                if (name.StartsWith("#x") || name.StartsWith("#X"))
                {
                    if (!int.TryParse(name[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code))
                        return false;
                }
                else if (name.StartsWith("#"))
                {
                    if (!int.TryParse(name[1..], NumberStyles.None, CultureInfo.InvariantCulture, out code))
                        return false;
                }
                else
                    return false;
                // No control characters but line breaks, and no surrogates.
                if (code is < 0x20 and not 0x0a || code is >= 0xd800 and <= 0xdfff || code > 0x10ffff)
                    return false;
                decoded = char.ConvertFromUtf32(code);
                break;
        }
        length = end - at + 1;
        return true;
    }
}
