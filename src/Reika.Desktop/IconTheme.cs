// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;

namespace Reika.Desktop;

/// <summary>
/// Finds icons as the Icon Theme Specification 0.13 does: the theme, the
/// themes it inherits, hicolor, then <c>pixmaps</c>. With
/// <see cref="Dark"/>, a theme's dark variant (<c>breeze-dark</c> for
/// <c>breeze</c>) is looked in first. PNG and SVG files only.
/// </summary>
public sealed class IconLookup
{
    static readonly string[] Extensions = [".png", ".svg"];
    readonly XdgEnvironment _environment;
    readonly List<string> _bases;
    readonly ConcurrentDictionary<string, Theme?> _themes = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<string, HashSet<string>> _folders = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<(string, int, int), string?> _found = new();
    readonly Lazy<List<Theme>> _chain;

    /// <summary>A lookup for a theme by its folder name (<c>breeze</c>, <c>Adwaita</c>).</summary>
    public IconLookup(XdgEnvironment environment, string theme, bool dark)
    {
        _environment = environment;
        ThemeName = theme;
        Dark = dark;
        _bases = [Path.Join(environment.Home, ".icons"), .. environment.AllDataDirs.Select(d => Path.Join(d, "icons"))];
        _chain = new Lazy<List<Theme>>(BuildChain);
    }

    /// <summary>The theme asked for.</summary>
    public string ThemeName { get; }

    /// <summary>Whether dark variants come first (the Night theme).</summary>
    public bool Dark { get; }

    /// <summary>The themes looked in, in order, by folder name.</summary>
    public IReadOnlyList<string> Chain => _chain.Value.Select(t => t.Name).ToList();

    /// <summary>
    /// The file for an icon name at a size in logical pixels and a scale.
    /// An absolute path is itself when it exists. For a name with dashes the
    /// shorter names are tried after the full one in every theme
    /// (<c>network-wireless-signal</c>, then <c>network-wireless</c>).
    /// </summary>
    public string? Find(string name, int size, int scale = 1)
    {
        if (name.Length == 0)
            return null;
        if (name[0] == '/')
            return File.Exists(name) ? name : null;
        // A name never has a folder or an extension; some entries add one.
        if (name.Contains('/'))
            return null;
        if (Extensions.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase)) || name.EndsWith(".xpm", StringComparison.OrdinalIgnoreCase))
            name = name[..name.LastIndexOf('.')];
        return _found.GetOrAdd((name, size, scale), key => Look(key.Item1, key.Item2, key.Item3));
    }

    string? Look(string name, int size, int scale)
    {
        for (var n = name; n.Length > 0; n = Shorter(n))
        {
            foreach (var theme in _chain.Value)
            {
                if (LookIn(theme, n, size, scale) is { } file)
                    return file;
            }
        }
        foreach (var dir in _environment.AllDataDirs.Select(d => Path.Join(d, "pixmaps")).Append("/usr/share/pixmaps").Distinct())
        {
            foreach (var ext in Extensions)
            {
                if (Has(dir, name + ext))
                    return Path.Join(dir, name + ext);
            }
        }
        return null;
    }

    // "a-b-symbolic" keeps "-symbolic": "a-symbolic".
    static string Shorter(string name)
    {
        const string symbolic = "-symbolic";
        var suffix = name.EndsWith(symbolic, StringComparison.Ordinal) ? symbolic : "";
        var stem = name[..^suffix.Length];
        var dash = stem.LastIndexOf('-');
        return dash <= 0 ? "" : stem[..dash] + suffix;
    }

    string? LookIn(Theme theme, string name, int size, int scale)
    {
        foreach (var subdir in theme.Directories)
        {
            if (!subdir.Matches(size, scale))
                continue;
            if (FileIn(theme, subdir, name) is { } file)
                return file;
        }
        string? closest = null;
        var distance = int.MaxValue;
        foreach (var subdir in theme.Directories)
        {
            var d = subdir.Distance(size, scale);
            if (d >= distance)
                continue;
            if (FileIn(theme, subdir, name) is { } file)
            {
                closest = file;
                distance = d;
            }
        }
        return closest;
    }

    string? FileIn(Theme theme, Subdir subdir, string name)
    {
        foreach (var root in theme.Roots)
        {
            var dir = Path.Join(root, subdir.Path);
            foreach (var ext in Extensions)
            {
                if (Has(dir, name + ext))
                    return Path.Join(dir, name + ext);
            }
        }
        return null;
    }

    bool Has(string dir, string file)
        => _folders.GetOrAdd(dir, d =>
        {
            try
            {
                return Directory.Exists(d)
                    ? Directory.EnumerateFiles(d).Select(f => Path.GetFileName(f)).ToHashSet(StringComparer.Ordinal)
                    : [];
            }
            catch (IOException)
            {
                return [];
            }
            catch (UnauthorizedAccessException)
            {
                return [];
            }
        }).Contains(file);

    List<Theme> BuildChain()
    {
        var chain = new List<Theme>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(string name, int depth)
        {
            if (depth > 16 || !seen.Add(name) || name == "hicolor" || Load(name) is not { } theme)
                return;
            chain.Add(theme);
            foreach (var parent in theme.Inherits)
                Add(parent, depth + 1);
        }
        if (Dark)
        {
            foreach (var variant in DarkVariants(ThemeName))
                Add(variant, 0);
        }
        Add(ThemeName, 0);
        if (Load("hicolor") is { } hicolor)
            chain.Add(hicolor);
        return chain;
    }

    /// <summary>The names a theme's dark variant goes by.</summary>
    internal static IEnumerable<string> DarkVariants(string theme)
    {
        if (theme.EndsWith("-dark", StringComparison.OrdinalIgnoreCase) || theme.EndsWith("_dark", StringComparison.OrdinalIgnoreCase))
            yield break;
        yield return theme + "-dark";
        yield return theme + "-Dark";
        yield return theme + "_Dark";
    }

    Theme? Load(string name) => _themes.GetOrAdd(name, n =>
    {
        var roots = _bases.Select(b => Path.Join(b, n)).Where(Directory.Exists).ToList();
        var index = roots.Select(r => Path.Join(r, "index.theme")).FirstOrDefault(File.Exists);
        if (index is null)
            return null;
        try
        {
            return Theme.Parse(n, roots, File.ReadAllText(index));
        }
        catch (IOException)
        {
            return null;
        }
    });

    sealed record Theme(string Name, List<string> Roots, List<string> Inherits, List<Subdir> Directories)
    {
        public static Theme Parse(string name, List<string> roots, string text)
        {
            var main = DesktopEntry.ReadGroup(text, "Icon Theme") ?? [];
            string? Get(List<(string Key, string Value)> g, string key)
                => g.FirstOrDefault(p => p.Key == key).Value;
            var inherits = (Get(main, "Inherits") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            var dirs = new List<Subdir>();
            var names = (Get(main, "Directories") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Concat((Get(main, "ScaledDirectories") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Distinct();
            foreach (var dir in names)
            {
                var g = DesktopEntry.ReadGroup(text, dir);
                if (g is null || !int.TryParse(Get(g, "Size"), out var size))
                    continue;
                int Int(string key, int fallback) => int.TryParse(Get(g, key), out var v) ? v : fallback;
                var type = Get(g, "Type") ?? "Threshold";
                dirs.Add(new Subdir(dir, size, Int("Scale", 1), type,
                    Int("MinSize", size), Int("MaxSize", size), Int("Threshold", 2)));
            }
            return new Theme(name, roots, inherits, dirs);
        }
    }

    /// <summary>A theme's folder, as its <c>index.theme</c> group says.</summary>
    internal sealed record Subdir(string Path, int Size, int Scale, string Type, int MinSize, int MaxSize, int Threshold)
    {
        public bool Matches(int size, int scale)
        {
            if (Scale != scale)
                return false;
            return Type switch
            {
                "Fixed" => Size == size,
                "Scalable" => MinSize <= size && size <= MaxSize,
                _ => Size - Threshold <= size && size <= Size + Threshold,
            };
        }

        public int Distance(int size, int scale)
        {
            int px = size * scale;
            return Type switch
            {
                "Fixed" => Math.Abs(Size * Scale - px),
                "Scalable" => px < MinSize * Scale ? MinSize * Scale - px : px > MaxSize * Scale ? px - MaxSize * Scale : 0,
                _ => px < (Size - Threshold) * Scale ? MinSize * Scale - px
                    : px > (Size + Threshold) * Scale ? px - MaxSize * Scale : 0,
            };
        }
    }
}
