// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Text;

namespace Reika.Localization;

/// <summary>
/// The pseudo-locale's text: Latin letters with accents (still readable),
/// a third longer, in brackets. Text that shows plain was not translated;
/// text that is cut off does not leave room for longer languages.
/// </summary>
internal static class Pseudo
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

    /// <summary>Brackets, and a third more length.</summary>
    public static string Wrap(string text) =>
        $"[{text}{new string('·', Math.Max(1, (text.Length + 2) / 3))}]";
}
