// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Config;

/// <summary>
/// The files a component's settings are read from, lowest layer first,
/// above the built-in defaults. Missing files are skipped.
/// </summary>
public sealed class ConfigLayers(IEnumerable<string> paths)
{
    /// <summary>The files, lowest layer first.</summary>
    public IReadOnlyList<string> Paths { get; } = [.. paths];

    /// <summary>Only the built-in defaults.</summary>
    public static ConfigLayers None { get; } = new([]);

    /// <summary>
    /// The system file (<c>/usr/share/reika/COMPONENT/FILE</c>, for
    /// distribution overrides) and the user's (in <see cref="UserDirectory"/>).
    /// </summary>
    public static ConfigLayers Standard(string component, string file)
    {
        var system = Path.Combine("/usr/share/reika", component, file);
        var user = UserDirectory();
        return new(user is null ? [system] : [system, Path.Combine(user, component, file)]);
    }

    /// <summary>
    /// <c>$REIKA_CONFIG_DIR</c>, else <c>$XDG_CONFIG_HOME/reika</c>, else
    /// <c>~/.config/reika</c>; as the compositor finds it.
    /// </summary>
    public static string? UserDirectory()
    {
        static string? Var(string name) =>
            Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : null;
        if (Var("REIKA_CONFIG_DIR") is { } dir)
            return dir;
        var config = Var("XDG_CONFIG_HOME") ?? (Var("HOME") is { } home ? Path.Combine(home, ".config") : null);
        return config is null ? null : Path.Combine(config, "reika");
    }
}
