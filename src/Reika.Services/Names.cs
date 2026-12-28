// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Text;
using System.Text.RegularExpressions;

namespace Reika.Services;

/// <summary>Names that others chose: networks in range, Bluetooth devices.</summary>
static partial class Names
{
    /// <summary>A name to show, without characters that would break the text around it.</summary>
    public static string Clean(string text)
    {
        var shown = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            // Format characters can turn the direction of the text after them.
            if (Rune.IsControl(rune) || Rune.GetUnicodeCategory(rune) is System.Globalization.UnicodeCategory.Format
                or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator)
                shown.Append('\uFFFD');
            else
                shown.Append(rune.ToString());
        }
        return shown.ToString();
    }

    /// <summary>
    /// A text for logs without hardware addresses. They come in errors that
    /// others write, and in names made from them: BlueZ's paths (<c>_</c>),
    /// UPower's (<c>o</c>), and PipeWire's devices (<c>_</c> or <c>:</c>).
    /// </summary>
    public static string WithoutAddresses(string text) => Address().Replace(text, "(address)");

    [GeneratedRegex(@"(?<![0-9A-Za-z])[0-9A-Fa-f]{2}([:_.o-])(?:[0-9A-Fa-f]{2}\1){4}[0-9A-Fa-f]{2}(?![0-9A-Za-z])", RegexOptions.CultureInvariant)]
    private static partial Regex Address();
}
