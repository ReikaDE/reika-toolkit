// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.UI.Theme;

/// <summary>
/// Finds installed themes as the compositor does: <c>REIKA_THEME_DIR</c>,
/// then <c>reika/theme</c> under <c>XDG_DATA_HOME</c> and each
/// <c>XDG_DATA_DIRS</c> entry. Without one, the built-in Night.
/// </summary>
public static class ThemeFiles
{
    /// <summary>The theme a program uses when nothing is set.</summary>
    public const string DefaultId = "night";

    /// <summary>The folders searched, in order.</summary>
    public static IReadOnlyList<string> SearchPath()
    {
        static string? Var(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;
        var dirs = new List<string>();
        if (Var("REIKA_THEME_DIR") is { } dir)
            dirs.Add(dir);
        var dataHome = Var("XDG_DATA_HOME") ?? (Var("HOME") is { } home ? Path.Combine(home, ".local/share") : null);
        if (dataHome is not null)
            dirs.Add(Path.Combine(dataHome, "reika/theme"));
        foreach (var d in (Var("XDG_DATA_DIRS") ?? "/usr/local/share:/usr/share").Split(':', StringSplitOptions.RemoveEmptyEntries))
            dirs.Add(Path.Combine(d, "reika/theme"));
        return dirs;
    }

    /// <summary>
    /// The theme with this ID; the built-in Night, with a problem reported,
    /// when none is installed or the file is not usable.
    /// </summary>
    public static ThemeData Load(string id, Action<string>? problem = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        // An ID is a file name, never a path.
        if (id.Contains('/', StringComparison.Ordinal) || id.StartsWith('.'))
        {
            problem?.Invoke($"theme `{id}` is not a theme ID; using the built-in Night");
            return ThemeData.BuiltIn;
        }
        foreach (var dir in SearchPath())
        {
            var path = Path.Combine(dir, id + ".toml");
            if (!File.Exists(path))
                continue;
            try
            {
                return ThemeData.Read(path);
            }
            catch (Exception e) when (e is FormatException or Config.ConfigException)
            {
                problem?.Invoke($"theme rejected: {e.Message}");
            }
        }
        problem?.Invoke($"no installed theme `{id}`; using the built-in Night");
        return ThemeData.BuiltIn;
    }
}
