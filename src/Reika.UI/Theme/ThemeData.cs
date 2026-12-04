// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Globalization;
using Avalonia.Media;
using Reika.Config;
using Tomlyn.Model;

namespace Reika.UI.Theme;

/// <summary>One layer of a shadow token, as the theme file gives it.</summary>
/// <param name="X">Horizontal offset, logical pixels.</param>
/// <param name="Y">Vertical offset, logical pixels.</param>
/// <param name="Sigma">The Gaussian's standard deviation (the CSS blur radius over 2).</param>
/// <param name="Spread">Spread, logical pixels.</param>
/// <param name="Color">The color, straight alpha.</param>
public sealed record ShadowLayer(double X, double Y, double Sigma, double Spread, Color Color);

/// <summary>A text style of the design (<c>body</c>, <c>heading</c>, …).</summary>
/// <param name="Family">The font stack's key (<c>ui</c> or <c>mono</c>).</param>
/// <param name="Size">Font size, logical pixels.</param>
/// <param name="LineHeight">Line height, logical pixels.</param>
/// <param name="Weight">CSS weight (400, 600, …).</param>
/// <param name="LetterSpacing">Letter spacing in em.</param>
public sealed record TypeStyle(string Family, double Size, double LineHeight, int Weight, double LetterSpacing);

/// <summary>
/// An installed Reika theme (<c>/usr/share/reika/theme/ID.toml</c>,
/// <c>format = 1</c>), the file the compositor reads too.
/// </summary>
public sealed class ThemeData
{
    /// <summary>The only file format this version reads.</summary>
    public const long Format = 1;

    ThemeData(string id, string name, bool dark)
    {
        Id = id;
        Name = name;
        Dark = dark;
    }

    /// <summary>The theme's ID (<c>night</c>).</summary>
    public string Id { get; }

    /// <summary>The theme's display name (<c>Night</c>).</summary>
    public string Name { get; }

    /// <summary>Whether the theme is dark (Avalonia's <c>Dark</c> variant).</summary>
    public bool Dark { get; }

    /// <summary>Where the theme was read from; null for the built-in Night.</summary>
    public string? Path { get; private init; }

    /// <summary>Color tokens.</summary>
    public IReadOnlyDictionary<string, Color> Colors { get; private init; } = new Dictionary<string, Color>();

    /// <summary>Shadow tokens, each a list of layers.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<ShadowLayer>> Shadows { get; private init; } = new Dictionary<string, IReadOnlyList<ShadowLayer>>();

    /// <summary>Lengths: <c>space-*</c>, <c>radius-*</c>, <c>chamfer*</c>, and sizes.</summary>
    public IReadOnlyDictionary<string, double> Lengths { get; private init; } = new Dictionary<string, double>();

    /// <summary>Font stacks by key (<c>ui</c>, <c>mono</c>), CSS generic families included.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Fonts { get; private init; } = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>Text styles by name.</summary>
    public IReadOnlyDictionary<string, TypeStyle> Type { get; private init; } = new Dictionary<string, TypeStyle>();

    /// <summary>The color tokens every theme must have for the toolkit.</summary>
    public static IReadOnlyList<string> RequiredColors { get; } =
    [
        "surface-000", "surface-100", "surface-200", "surface-300", "surface-400", "line", "line-strong",
        "ink", "ink-muted", "cyan", "cyan-haze", "magenta", "amber", "phosphor", "danger", "on-neon",
        "cyan-glow", "magenta-glow", "shade", "scrim",
    ];

    /// <summary>Reads a theme file; throws <see cref="ConfigException"/> when it is not a usable theme.</summary>
    public static ThemeData Read(string path) => FromTable(ConfigLoader.ReadFile(path), path);

    /// <summary>Parses a theme from TOML text (<paramref name="path"/> is for errors only).</summary>
    public static ThemeData Parse(string text, string? path = null) => FromTable(ConfigLoader.ParseText(path, text), path);

    static ThemeData FromTable(TomlTable t, string? path)
    {
        Exception Bad(string what) => new FormatException($"{path ?? "theme"}: {what}");
        if (Number(t, "format") != Format)
            throw Bad($"format {Number(t, "format")}, expected {Format}");
        var id = t.TryGetValue("id", out var i) && i is string s && s.Length > 0 ? s : throw Bad("no id");
        var name = t.TryGetValue("name", out var n) && n is string ns ? ns : id;
        var dark = t.TryGetValue("dark", out var d) && d is true;

        var colors = new Dictionary<string, Color>(StringComparer.Ordinal);
        foreach (var (key, value) in Table(t, "color"))
            colors[key] = value is string hex && TryParseColor(hex, out var c) ? c : throw Bad($"color {key}: not a color");
        foreach (var required in RequiredColors)
        {
            if (!colors.ContainsKey(required))
                throw Bad($"no color {required}");
        }

        var shadows = new Dictionary<string, IReadOnlyList<ShadowLayer>>(StringComparer.Ordinal);
        foreach (var (key, value) in Table(t, "shadow"))
        {
            var layers = new List<ShadowLayer>();
            foreach (var layer in value as TomlArray ?? throw Bad($"shadow {key}: not a list"))
            {
                if (layer is not TomlTable l || l["color"] is not string hex || !TryParseColor(hex, out var c))
                    throw Bad($"shadow {key}: a layer without a color");
                layers.Add(new ShadowLayer(Number(l, "x") ?? 0, Number(l, "y") ?? 0, Number(l, "sigma") ?? 0, Number(l, "spread") ?? 0, c));
            }
            shadows[key] = layers;
        }

        var lengths = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var group in new[] { "spacing", "radius", "size" })
        {
            foreach (var (key, value) in Table(t, group))
                lengths[key] = Number(value) ?? throw Bad($"{group}.{key}: not a number");
        }

        var fonts = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (key, value) in Table(t, "font"))
            fonts[key] = value is TomlArray a ? [.. a.OfType<string>()] : throw Bad($"font {key}: not a list");

        var type = new Dictionary<string, TypeStyle>(StringComparer.Ordinal);
        foreach (var (key, value) in Table(t, "type"))
        {
            if (value is not TomlTable s2)
                throw Bad($"type {key}: not a table");
            type[key] = new TypeStyle(
                s2.TryGetValue("family", out var f) && f is string fs ? fs : "ui",
                Number(s2, "size") ?? 13, Number(s2, "line-height") ?? 18,
                (int)(Number(s2, "weight") ?? 400), Number(s2, "letter-spacing") ?? 0);
        }

        return new ThemeData(id, name, dark)
        {
            Path = path,
            Colors = colors,
            Shadows = shadows,
            Lengths = lengths,
            Fonts = fonts,
            Type = type,
        };
    }

    /// <summary>The built-in copy of Night, for when no theme is installed.</summary>
    public static ThemeData BuiltIn { get; } = LoadBuiltIn();

    static ThemeData LoadBuiltIn()
    {
        using var stream = typeof(ThemeData).Assembly.GetManifestResourceStream("Reika.UI.Theme.night.toml")
            ?? throw new InvalidOperationException("The built-in theme is missing from Reika.UI.");
        using var reader = new StreamReader(stream);
        var theme = Parse(reader.ReadToEnd());
        return new ThemeData(theme.Id, theme.Name, theme.Dark)
        {
            Colors = theme.Colors,
            Shadows = theme.Shadows,
            Lengths = theme.Lengths,
            Fonts = theme.Fonts,
            Type = theme.Type,
        };
    }

    /// <summary>A length token, or <paramref name="fallback"/>.</summary>
    public double Length(string key, double fallback = 0) => Lengths.TryGetValue(key, out var v) ? v : fallback;

    /// <summary>CSS hex (<c>#rrggbb</c> or <c>#rrggbbaa</c>) to a color.</summary>
    public static bool TryParseColor(string hex, out Color color)
    {
        color = default;
        if (hex.Length is not (7 or 9) || hex[0] != '#'
            || !uint.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v))
            return false;
        color = hex.Length == 7
            ? Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v)
            : Color.FromArgb((byte)v, (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8));
        return true;
    }

    static IEnumerable<KeyValuePair<string, object>> Table(TomlTable t, string key) =>
        t.TryGetValue(key, out var v) && v is TomlTable table ? table : [];

    static double? Number(TomlTable t, string key) => t.TryGetValue(key, out var v) ? Number(v) : null;

    static double? Number(object? value) => value switch
    {
        long l => l,
        double d => d,
        _ => null,
    };
}
