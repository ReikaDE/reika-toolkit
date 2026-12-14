// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Reika.Config;

namespace Reika.UI.Theme;

/// <summary>
/// The theme the user chose: <c>[appearance] theme</c> in the compositor's
/// settings (<c>comp/config.toml</c>, the same layers it reads), followed
/// while the program runs. <c>REIKA_THEME</c> overrides it, as the
/// compositor's <c>--theme</c> does. Also <c>[appearance] han</c>, the
/// forms of Han characters in a UI that is not in Chinese, Japanese, or
/// Korean (<see cref="FontStacks"/>).
/// </summary>
public static class Appearance
{
    const string Defaults = "[appearance]\ntheme = \"night\"\nhan = \"ja\"\n";

    /// <summary>The values of <c>[appearance] han</c>: language tags with their own CJK faces.</summary>
    public static IReadOnlyList<string> HanForms { get; } = ["ja", "zh-CN", "zh-TW", "zh-HK", "ko"];

    static readonly object Gate = new();
    static ThemeData? _current;
    static string _han = "ja";
    static ConfigWatcher? _watcher;
    static string? _override;

    /// <summary>The theme in use; loaded on first use.</summary>
    public static ThemeData Current
    {
        get
        {
            lock (Gate)
            {
                if (_current is null)
                {
                    var (id, han) = Chosen();
                    _current = ThemeFiles.Load(id, Report);
                    _han = han;
                }
                return _current;
            }
        }
    }

    /// <summary>
    /// The forms of untagged Han characters, as a language tag from
    /// <see cref="HanForms"/>: <c>ja</c> unless the user chose another.
    /// </summary>
    public static string Han
    {
        get
        {
            _ = Current;
            lock (Gate)
                return _han;
        }
    }

    /// <summary>Raised, on any thread, with the theme when the choice of theme or of Han forms changes.</summary>
    public static event EventHandler<ThemeData>? Changed;

    /// <summary>Raised when a theme or the settings cannot be read; the built-in Night is used.</summary>
    public static event EventHandler<string>? Problem;

    /// <summary>
    /// Uses this theme ID for this program, over the settings (a preview, or
    /// <c>--theme</c>); null goes back to the settings.
    /// </summary>
    public static void Override(string? id)
    {
        lock (Gate)
            _override = id;
        Reload();
    }

    /// <summary>Starts following the settings file; later changes raise <see cref="Changed"/>.</summary>
    public static void Follow()
    {
        lock (Gate)
        {
            if (_watcher is not null)
                return;
            _watcher = new ConfigWatcher(Layers());
            _watcher.Changed += (_, _) => Reload();
        }
    }

    /// <summary>Reads the choice again, and raises <see cref="Changed"/> when the theme is another.</summary>
    public static void Reload()
    {
        var (id, han) = Chosen();
        var theme = ThemeFiles.Load(id, Report);
        lock (Gate)
        {
            if (_current is not null && _current.Id == theme.Id && _current.Path == theme.Path && _han == han
                && (theme.Path is null || File.GetLastWriteTimeUtc(theme.Path) <= _loaded))
                return;
            _current = theme;
            _han = han;
            _loaded = DateTime.UtcNow;
        }
        Changed?.Invoke(null, theme);
    }

    static DateTime _loaded = DateTime.UtcNow;

    /// <summary>The theme's ID and the Han forms.</summary>
    static (string Id, string Han) Chosen()
    {
        string? id = null;
        lock (Gate)
        {
            if (_override is { Length: > 0 } o)
                id = o;
        }
        if (id is null && Environment.GetEnvironmentVariable("REIKA_THEME") is { Length: > 0 } env)
            id = env;
        try
        {
            var settings = ConfigLoader.Load(new ConfigSchema(Defaults, 1, []) { CheckTypes = false }, Layers());
            if (id is null)
                id = settings.TryGet<string>("appearance.theme", out var chosen) && chosen.Length > 0 ? chosen : ThemeFiles.DefaultId;
            var han = settings.TryGet<string>("appearance.han", out var h) ? h : "ja";
            var known = HanForms.FirstOrDefault(f => string.Equals(f, han, StringComparison.OrdinalIgnoreCase));
            if (known is null)
                Report($"settings: appearance.han is \"{han}\", which is not one of {string.Join(", ", HanForms)}; ja is used");
            return (id, known ?? "ja");
        }
        catch (ConfigException e)
        {
            Report($"settings: {e.Message}");
            return (id ?? ThemeFiles.DefaultId, "ja");
        }
    }

    static ConfigLayers Layers() => ConfigLayers.Standard("comp", "config.toml");

    static void Report(string problem) => Problem?.Invoke(null, problem);
}
