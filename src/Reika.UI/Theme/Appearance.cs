// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Reika.Config;

namespace Reika.UI.Theme;

/// <summary>
/// The theme the user chose: <c>[appearance] theme</c> in the compositor's
/// settings (<c>comp/config.toml</c>, the same layers it reads), followed
/// while the program runs. <c>REIKA_THEME</c> overrides it, as the
/// compositor's <c>--theme</c> does.
/// </summary>
public static class Appearance
{
    const string Defaults = "[appearance]\ntheme = \"night\"\n";
    static readonly object Gate = new();
    static ThemeData? _current;
    static ConfigWatcher? _watcher;
    static string? _override;

    /// <summary>The theme in use; loaded on first use.</summary>
    public static ThemeData Current
    {
        get
        {
            lock (Gate)
                return _current ??= ThemeFiles.Load(ChosenId(), Report);
        }
    }

    /// <summary>Raised, on any thread, with the new theme when the choice changes.</summary>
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
        var theme = ThemeFiles.Load(ChosenId(), Report);
        lock (Gate)
        {
            if (_current is not null && _current.Id == theme.Id && _current.Path == theme.Path
                && (theme.Path is null || File.GetLastWriteTimeUtc(theme.Path) <= _loaded))
                return;
            _current = theme;
            _loaded = DateTime.UtcNow;
        }
        Changed?.Invoke(null, theme);
    }

    static DateTime _loaded = DateTime.UtcNow;

    static string ChosenId()
    {
        lock (Gate)
        {
            if (_override is { Length: > 0 } o)
                return o;
        }
        if (Environment.GetEnvironmentVariable("REIKA_THEME") is { Length: > 0 } env)
            return env;
        try
        {
            var settings = ConfigLoader.Load(new ConfigSchema(Defaults, 1, []) { CheckTypes = false }, Layers());
            return settings.TryGet<string>("appearance.theme", out var id) && id.Length > 0 ? id : ThemeFiles.DefaultId;
        }
        catch (ConfigException e)
        {
            Report($"settings: {e.Message}");
            return ThemeFiles.DefaultId;
        }
    }

    static ConfigLayers Layers() => ConfigLayers.Standard("comp", "config.toml");

    static void Report(string problem) => Problem?.Invoke(null, problem);
}
