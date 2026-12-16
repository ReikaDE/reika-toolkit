// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Text;
using System.Text.RegularExpressions;

namespace Reika.Localization;

/// <summary>
/// The pseudo-locale's text: Latin letters with accents (still readable),
/// a third longer, in brackets. Text that shows plain was not translated;
/// text that is cut off does not leave room for longer languages.
/// </summary>
internal static partial class Pseudo
{
    const string Plain = "abcdeghiklnorstuyzABCDEGHIKLNORSTUYZ";
    const string Accented = "ȧƀƈḓḗɠħīķŀƞǿřşŧŭẏẑȦƁƇḒḖƓĦĪĶĿȠǾŘŞŦŬẎẐ";

    /// <summary>Accents the letters; <paramref name="keep"/> marks characters to leave as they are.</summary>
    public static string Accent(string text, Func<int, bool>? keep = null)
    {
        var b = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var at = Plain.IndexOf(text[i], StringComparison.Ordinal);
            b.Append(at < 0 || (keep?.Invoke(i) ?? false) ? text[i] : Accented[at]);
        }
        return b.ToString();
    }

    /// <summary>
    /// A .NET date or time pattern ("dddd, MMMM d, yyyy", "h:mm tt"), which
    /// stays as it is: accented, its letters would no longer be fields. Its
    /// brackets pass through the formatting as they are.
    /// </summary>
    public static bool IsDatePattern(string text) => DatePattern().IsMatch(text);

    /// <summary>Brackets, and a third more length.</summary>
    public static string Wrap(string text) =>
        $"[{text}{new string('·', Math.Max(1, (text.Length + 2) / 3))}]";

    // Only pattern letters and separators, with at least one field of two
    // or more letters (so that a word such as "ms" is not taken for one).
    [GeneratedRegex(@"^(?=.*(dd|MM|yy|HH|hh|mm|ss|tt))[dMyHhmsftz\s:.,/\-]+$")]
    private static partial Regex DatePattern();
}
