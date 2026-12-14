// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Simple;
using L = Reika.Localization.Localization;

namespace Reika.UI.Theme;

/// <summary>
/// Reika's look for Avalonia: the installed theme's tokens as resources
/// (<c>Reika.Brush.Cyan</c>, <c>Reika.Type.Body.Size</c>, … as in
/// <c>reika-theme</c>'s <c>ReikaTokens.axaml</c>), Reika's control themes,
/// and Avalonia's simple theme beneath them for the controls Reika does not
/// draw itself, its colors mapped to the tokens.
/// <see cref="Apply"/> changes the same resources, and brushes in place, so a
/// running program follows a theme switch at once; the fonts follow the UI
/// language.
/// </summary>
public sealed class ReikaTheme : Styles
{
    // Avalonia's simple theme, by its resource key, from Reika's tokens.
    static readonly (string Simple, string Token)[] SimpleColors =
    [
        ("ThemeBackgroundColor", "surface-200"),
        ("ThemeBorderLowColor", "line"),
        ("ThemeBorderMidColor", "line-strong"),
        ("ThemeBorderHighColor", "ink-muted"),
        ("ThemeControlLowColor", "surface-100"),
        ("ThemeControlMidColor", "surface-300"),
        ("ThemeControlMidHighColor", "surface-400"),
        ("ThemeControlHighColor", "line-strong"),
        ("ThemeControlVeryHighColor", "ink-muted"),
        ("ThemeControlHighlightLowColor", "surface-300"),
        ("ThemeControlHighlightMidColor", "surface-400"),
        ("ThemeControlHighlightHighColor", "line-strong"),
        ("ThemeForegroundColor", "ink"),
        ("ThemeForegroundLowColor", "ink-muted"),
        ("ThemeAccentColor", "cyan"),
        ("HighlightColor", "cyan"),
        ("HighlightForegroundColor", "on-neon"),
        ("ErrorColor", "danger"),
        ("ErrorLowColor", "danger"),
    ];

    ThemeData _theme;

    /// <summary>Reika's look with the theme the user chose (<see cref="Appearance"/>).</summary>
    public ReikaTheme()
        : this(Appearance.Current)
    {
    }

    /// <summary>Reika's look with the given theme.</summary>
    public ReikaTheme(ThemeData theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        _theme = theme;
        WindowActivity.Watch();
        Add(new SimpleTheme());
        Add(new Themes.ReikaControls());
        Fill();
        L.LanguageChanged += (_, _) => Dispatch(FillFonts);
        Appearance.Changed += (_, theme) => Dispatch(() => Apply(theme));
    }

    /// <summary>The theme in use.</summary>
    public ThemeData Theme => _theme;

    /// <summary>Raised on the UI thread after the theme's resources changed.</summary>
    public event EventHandler? Applied;

    /// <summary>Switches to another theme; everything using its resources follows.</summary>
    public void Apply(ThemeData theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        _theme = theme;
        Fill();
        Applied?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The Avalonia theme variant of a Reika theme.</summary>
    public static ThemeVariant VariantOf(ThemeData theme) =>
        (theme ?? throw new ArgumentNullException(nameof(theme))).Dark ? ThemeVariant.Dark : ThemeVariant.Light;

    void Fill()
    {
        var r = Resources;
        foreach (var (name, color) in _theme.Colors)
        {
            var key = Pascal(name);
            r["Reika.Color." + key] = color;
            SetBrush("Reika.Brush." + key, color);
        }
        foreach (var (simple, token) in SimpleColors)
        {
            var color = _theme.Colors[token];
            r[simple] = color;
            SetBrush(simple[..^"Color".Length] + "Brush", color);
        }
        // The simple theme's window caption buttons and title bar.
        SetBrush("TitleBarBackgroundBrush", _theme.Colors["surface-300"]);

        foreach (var (name, layers) in _theme.Shadows)
        {
            r["Reika.Shadow." + Pascal(name)] = Shadows.ToBoxShadows(layers);
            if (Shadows.ToDropShadow(layers) is { } drop)
                r["Reika.Effect." + Pascal(name)] = drop;
        }
        // The glow of a focused field: CSS `0 0 10px cyan-glow`, sigma 5.
        r["Reika.Shadow.FieldGlow"] = Shadows.ToBoxShadows([new ShadowLayer(0, 0, 5, 0, _theme.Colors["cyan-glow"])]);
        // The glow of a toggle that is on: CSS `0 0 8px cyan-glow`, sigma 4.
        r["Reika.Shadow.ToggleGlow"] = Shadows.ToBoxShadows([new ShadowLayer(0, 0, 4, 0, _theme.Colors["cyan-glow"])]);

        foreach (var (name, value) in _theme.Lengths)
        {
            var group = name.StartsWith("space-", StringComparison.Ordinal) ? "Spacing"
                : name.StartsWith("icon-", StringComparison.Ordinal) || name.EndsWith("-thickness", StringComparison.Ordinal) || name.EndsWith("-height", StringComparison.Ordinal) ? "Size"
                : "Radius";
            r[$"Reika.{group}.{Pascal(name)}"] = value;
            // Radii as Avalonia's CornerRadius too, for Border.CornerRadius.
            if (group == "Radius")
                r["Reika.CornerRadius." + Pascal(name)] = new CornerRadius(value);
        }
        foreach (var (name, style) in _theme.Type)
        {
            var key = "Reika.Type." + Pascal(name);
            r[key + ".Size"] = style.Size;
            r[key + ".LineHeight"] = style.LineHeight;
            r[key + ".Weight"] = (FontWeight)style.Weight;
            r[key + ".LetterSpacing"] = style.LetterSpacing * style.Size;
        }
        // The simple theme's sizes, for the controls Reika does not draw.
        if (_theme.Type.TryGetValue("body", out var body))
        {
            r["FontSizeNormal"] = body.Size;
            r["FontSizeSmall"] = body.Size - 1;
            r["FontSizeLarge"] = body.Size + 2;
        }
        FillFonts();
        // Avalonia's own light or dark resources (the simple theme's), to match.
        if (Application.Current is { } app)
            app.RequestedThemeVariant = VariantOf(_theme);
    }

    void FillFonts()
    {
        foreach (var key in _theme.Fonts.Keys)
            Resources["Reika.Font." + Pascal(key)] = FontStacks.ToFontFamily(FontStacks.For(_theme, key, L.Language, Appearance.Han));
        if (Resources.TryGetResource("Reika.Font.Ui", null, out var ui) && ui is FontFamily family)
            Resources["ContentControlThemeFontFamily"] = family;
    }

    void SetBrush(string key, Color color)
    {
        if (Resources.TryGetResource(key, null, out var existing) && existing is SolidColorBrush brush)
            brush.Color = color;
        else
            Resources[key] = new SolidColorBrush(color);
    }

    static void Dispatch(Action action)
    {
        if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
            action();
        else
            Avalonia.Threading.Dispatcher.UIThread.Post(action);
    }

    /// <summary><c>surface-000</c> → <c>Surface000</c>, as the token dictionary names them.</summary>
    internal static string Pascal(string token) =>
        string.Concat(token.Split('-', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => char.ToUpper(p[0], CultureInfo.InvariantCulture) + p[1..]));
}
