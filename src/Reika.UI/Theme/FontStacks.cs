// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia.Media;

namespace Reika.UI.Theme;

/// <summary>
/// The theme's font stacks for a UI language. Han characters look different
/// in Japanese, Chinese, and Korean, so the language's own CJK face goes
/// right after the Latin face; text in any other language gets the forms of
/// <c>han</c> (<see cref="Appearance.Han"/>): the Japanese forms, the
/// design's own fallback, unless the user chose others.
/// </summary>
public static class FontStacks
{
    static readonly Dictionary<string, (string Ui, string Mono)> Cjk = new(StringComparer.OrdinalIgnoreCase)
    {
        ["zh-CN"] = ("Noto Sans CJK SC", "Noto Sans CJK SC"),
        ["zh-SG"] = ("Noto Sans CJK SC", "Noto Sans CJK SC"),
        ["zh-Hans"] = ("Noto Sans CJK SC", "Noto Sans CJK SC"),
        ["zh-TW"] = ("Noto Sans CJK TC", "Noto Sans CJK TC"),
        ["zh-Hant"] = ("Noto Sans CJK TC", "Noto Sans CJK TC"),
        ["zh-HK"] = ("Noto Sans CJK HK", "Noto Sans CJK HK"),
        ["zh"] = ("Noto Sans CJK SC", "Noto Sans CJK SC"),
        ["ko"] = ("Noto Sans CJK KR", "Noto Sans CJK KR"),
    };

    /// <summary>
    /// The family names for <paramref name="key"/> (<c>ui</c>, <c>mono</c>)
    /// in <paramref name="language"/>, with <paramref name="han"/>'s forms
    /// for Han characters when the language is not Chinese, Japanese, or Korean.
    /// </summary>
    public static IReadOnlyList<string> For(ThemeData theme, string key, string language, string han = "ja")
    {
        var stack = theme.Fonts.TryGetValue(key, out var s) ? s : ["sans-serif"];
        var face = CjkFace(language, key) ?? (IsCjk(language) ? null : CjkFace(han, key));
        if (face is null)
            return stack;
        var list = stack.ToList();
        list.Remove(face);
        list.Insert(Math.Min(1, list.Count), face);
        return list;
    }

    /// <summary>
    /// Avalonia's font family for the stack: CSS generic families become
    /// Avalonia's default family, which lets the system pick.
    /// </summary>
    public static FontFamily ToFontFamily(IEnumerable<string> stack)
    {
        var names = stack.Select(n => n switch
        {
            "system-ui" or "sans-serif" or "serif" or "monospace" or "ui-monospace" or "ui-sans-serif" => "$Default",
            _ => n,
        }).Distinct().ToList();
        return new FontFamily(string.Join(", ", names));
    }

    static bool IsCjk(string language) => language.Split('-')[0] is "ja" or "zh" or "ko";

    static string? CjkFace(string language, string key)
    {
        if (Cjk.TryGetValue(language, out var f))
            return key == "mono" ? f.Mono : f.Ui;
        var two = language.Split('-')[0];
        return Cjk.TryGetValue(two, out f) ? (key == "mono" ? f.Mono : f.Ui) : null;
    }
}
