// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Text;

namespace Reika.Services;

/// <summary>Names that others chose: networks in range, Bluetooth devices.</summary>
static class Names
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
}
