// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text;

namespace Reika.Desktop;

/// <summary>
/// A localized string of a desktop entry: the plain value and every
/// translation (<c>Name[ja]</c>), so that search can match all of them.
/// </summary>
public sealed class LocalizedString
{
    readonly Dictionary<string, string> _translations;

    internal LocalizedString(string value, Dictionary<string, string> translations)
    {
        Value = value;
        _translations = translations;
    }

    /// <summary>The value without a locale.</summary>
    public string Value { get; }

    /// <summary>Translations by locale (<c>ja</c>, <c>pt_BR</c>, <c>sr@latin</c>).</summary>
    public IReadOnlyDictionary<string, string> Translations => _translations;

    /// <summary>Every form: the value and its translations.</summary>
    public IEnumerable<string> All => _translations.Values.Prepend(Value).Distinct();

    /// <summary>
    /// The form for a culture, as the specification matches locales:
    /// <c>lang_COUNTRY@MODIFIER</c>, <c>lang_COUNTRY</c>,
    /// <c>lang@MODIFIER</c>, <c>lang</c>, then the plain value.
    /// </summary>
    public string For(CultureInfo culture)
    {
        // .NET names cultures "pt-BR"; desktop entries say "pt_BR".
        var name = culture.Name;
        if (name.Length == 0)
            return Value;
        var parts = name.Split('-');
        var lang = parts[0];
        var country = parts.Length > 1 && parts[^1].Length == 2 ? parts[^1].ToUpperInvariant() : null;
        // Scripts map to modifiers where the specification's examples do.
        string? modifier = parts.Contains("Latn") ? "latin" : null;
        foreach (var key in Candidates(lang, country, modifier))
        {
            if (_translations.TryGetValue(key, out var value))
                return value;
        }
        return Value;
    }

    static IEnumerable<string> Candidates(string lang, string? country, string? modifier)
    {
        if (country is not null && modifier is not null)
            yield return $"{lang}_{country}@{modifier}";
        if (country is not null)
            yield return $"{lang}_{country}";
        if (modifier is not null)
            yield return $"{lang}@{modifier}";
        yield return lang;
    }

    /// <inheritdoc />
    public override string ToString() => Value;
}

/// <summary>
/// A desktop entry (<c>.desktop</c> file) of type Application, as the
/// Desktop Entry Specification 1.5 reads it.
/// </summary>
public sealed class DesktopEntry
{
    /// <summary>The desktop file ID: its path under <c>applications/</c>, with <c>/</c> as <c>-</c>.</summary>
    public required string Id { get; init; }

    /// <summary>Where the file is.</summary>
    public required string Path { get; init; }

    /// <summary><c>Name</c>.</summary>
    public required LocalizedString Name { get; init; }

    /// <summary><c>GenericName</c>, if any.</summary>
    public LocalizedString? GenericName { get; init; }

    /// <summary><c>Comment</c>, if any.</summary>
    public LocalizedString? Comment { get; init; }

    /// <summary><c>Keywords</c>, in every language they are given in.</summary>
    public IReadOnlyList<string> Keywords { get; init; } = [];

    /// <summary><c>Icon</c>: an icon theme name or an absolute path, or empty.</summary>
    public string Icon { get; init; } = "";

    /// <summary><c>Exec</c>, as written (unescaped once, as a string).</summary>
    public string Exec { get; init; } = "";

    /// <summary><c>TryExec</c>, if any.</summary>
    public string? TryExec { get; init; }

    /// <summary><c>Path</c>: the folder to start in, if any.</summary>
    public string? WorkingDirectory { get; init; }

    /// <summary><c>Terminal</c>.</summary>
    public bool Terminal { get; init; }

    /// <summary><c>NoDisplay</c>: not in menus, but found by app ID.</summary>
    public bool NoDisplay { get; init; }

    /// <summary><c>Hidden</c>: as if it did not exist.</summary>
    public bool Hidden { get; init; }

    /// <summary><c>OnlyShowIn</c>.</summary>
    public IReadOnlyList<string> OnlyShowIn { get; init; } = [];

    /// <summary><c>NotShowIn</c>.</summary>
    public IReadOnlyList<string> NotShowIn { get; init; } = [];

    /// <summary><c>Categories</c>, every one.</summary>
    public IReadOnlyList<string> Categories { get; init; } = [];

    /// <summary><c>StartupWMClass</c>, if any.</summary>
    public string? StartupWmClass { get; init; }

    /// <summary>The design's launcher categories for this entry (<see cref="LauncherCategories"/>).</summary>
    public LauncherCategory LauncherCategories => Reika.Desktop.LauncherCategories.Of(Categories);

    /// <summary>
    /// Reads a desktop entry. <c>null</c> when it is not an application
    /// (Type is not Application, or there is no Name or Exec).
    /// </summary>
    public static DesktopEntry? Parse(string id, string path, string text)
    {
        var group = ReadGroup(text, "Desktop Entry");
        if (group is null || Get(group, "Type") != "Application")
            return null;
        var name = Localized(group, "Name");
        var exec = Get(group, "Exec");
        // DBusActivatable entries still need Exec here: Reika starts programs itself.
        if (name is null || string.IsNullOrWhiteSpace(exec))
            return null;
        var keywords = new List<string>();
        foreach (var (key, value) in group)
        {
            if (key == "Keywords" || key.StartsWith("Keywords[", StringComparison.Ordinal))
                keywords.AddRange(List(value));
        }
        return new DesktopEntry
        {
            Id = id,
            Path = path,
            Name = name,
            GenericName = Localized(group, "GenericName"),
            Comment = Localized(group, "Comment"),
            Keywords = keywords.Distinct().ToList(),
            Icon = Get(group, "Icon") ?? "",
            Exec = exec,
            TryExec = Get(group, "TryExec"),
            WorkingDirectory = Get(group, "Path") is { Length: > 0 } dir ? dir : null,
            Terminal = Get(group, "Terminal") == "true",
            NoDisplay = Get(group, "NoDisplay") == "true",
            Hidden = Get(group, "Hidden") == "true",
            OnlyShowIn = List(Get(group, "OnlyShowIn")),
            NotShowIn = List(Get(group, "NotShowIn")),
            Categories = List(Get(group, "Categories")),
            StartupWmClass = Get(group, "StartupWMClass"),
        };
    }

    /// <summary>
    /// Whether the entry is shown in a desktop: <c>OnlyShowIn</c> and
    /// <c>NotShowIn</c> against <c>XDG_CURRENT_DESKTOP</c>'s names.
    /// </summary>
    public bool ShowsIn(IReadOnlyCollection<string> desktops)
    {
        if (NotShowIn.Any(desktops.Contains))
            return false;
        return OnlyShowIn.Count == 0 || OnlyShowIn.Any(desktops.Contains);
    }

    /// <summary>The key/value pairs of one group, keys in order of appearance.</summary>
    internal static List<(string Key, string Value)>? ReadGroup(string text, string name)
    {
        List<(string, string)>? group = null;
        var inGroup = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#')
                continue;
            if (line[0] == '[')
            {
                if (inGroup)
                    break;
                inGroup = line == $"[{name}]";
                if (inGroup)
                    group = [];
                continue;
            }
            if (!inGroup)
                continue;
            var equals = line.IndexOf('=');
            if (equals <= 0)
                continue;
            var key = line[..equals].Trim();
            // The first of a key wins, as in GLib.
            if (group!.Exists(p => p.Item1 == key))
                continue;
            group.Add((key, Unescape(line[(equals + 1)..].Trim())));
        }
        return group;
    }

    static string? Get(List<(string Key, string Value)> group, string key)
    {
        foreach (var (k, v) in group)
        {
            if (k == key)
                return v;
        }
        return null;
    }

    static LocalizedString? Localized(List<(string Key, string Value)> group, string key)
    {
        var value = Get(group, key);
        if (value is null)
            return null;
        var translations = new Dictionary<string, string>();
        var prefix = key + "[";
        foreach (var (k, v) in group)
        {
            if (k.StartsWith(prefix, StringComparison.Ordinal) && k.EndsWith(']'))
                translations[k[prefix.Length..^1]] = v;
        }
        return new LocalizedString(value, translations);
    }

    /// <summary>A <c>;</c>-separated list; <c>\;</c> is a semicolon in an item.</summary>
    internal static List<string> List(string? value)
    {
        var items = new List<string>();
        if (string.IsNullOrEmpty(value))
            return items;
        var item = new StringBuilder();
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\' && i + 1 < value.Length && value[i + 1] == ';')
            {
                item.Append(';');
                i++;
            }
            else if (value[i] == ';')
            {
                if (item.Length > 0)
                    items.Add(item.ToString());
                item.Clear();
            }
            else
            {
                item.Append(value[i]);
            }
        }
        if (item.Length > 0)
            items.Add(item.ToString());
        return items;
    }

    /// <summary>
    /// The string escapes: <c>\s \n \t \r \\</c>. <c>\;</c> stays for
    /// <see cref="List"/>.
    /// </summary>
    static string Unescape(string value)
    {
        if (!value.Contains('\\'))
            return value;
        var s = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] != '\\' || i + 1 == value.Length)
            {
                s.Append(value[i]);
                continue;
            }
            i++;
            switch (value[i])
            {
                case 's': s.Append(' '); break;
                case 'n': s.Append('\n'); break;
                case 't': s.Append('\t'); break;
                case 'r': s.Append('\r'); break;
                case '\\': s.Append('\\'); break;
                default: s.Append('\\').Append(value[i]); break;
            }
        }
        return s.ToString();
    }
}
