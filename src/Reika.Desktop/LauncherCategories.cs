// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Desktop;

/// <summary>The launcher's categories. An entry is in every one its <c>Categories</c> name.</summary>
[Flags]
public enum LauncherCategory
{
    /// <summary>None of the four; the launcher still lists it under All.</summary>
    None = 0,
    /// <summary>Network: browsers, mail, chat.</summary>
    Network = 1,
    /// <summary>Media: audio, video, graphics, games.</summary>
    Media = 2,
    /// <summary>Development.</summary>
    Development = 4,
    /// <summary>System: settings, system tools, utilities.</summary>
    System = 8,
}

/// <summary>Maps freedesktop menu categories to <see cref="LauncherCategory"/>.</summary>
public static class LauncherCategories
{
    static readonly Dictionary<string, LauncherCategory> Map = new(StringComparer.Ordinal)
    {
        ["Network"] = LauncherCategory.Network,
        ["WebBrowser"] = LauncherCategory.Network,
        ["Email"] = LauncherCategory.Network,
        ["Chat"] = LauncherCategory.Network,
        ["InstantMessaging"] = LauncherCategory.Network,
        ["IRCClient"] = LauncherCategory.Network,
        ["FileTransfer"] = LauncherCategory.Network,
        ["P2P"] = LauncherCategory.Network,
        ["AudioVideo"] = LauncherCategory.Media,
        ["Audio"] = LauncherCategory.Media,
        ["Video"] = LauncherCategory.Media,
        ["Graphics"] = LauncherCategory.Media,
        ["Game"] = LauncherCategory.Media,
        ["Player"] = LauncherCategory.Media,
        ["Recorder"] = LauncherCategory.Media,
        ["Photography"] = LauncherCategory.Media,
        ["Development"] = LauncherCategory.Development,
        ["IDE"] = LauncherCategory.Development,
        ["Debugger"] = LauncherCategory.Development,
        ["RevisionControl"] = LauncherCategory.Development,
        ["System"] = LauncherCategory.System,
        ["Settings"] = LauncherCategory.System,
        ["Utility"] = LauncherCategory.System,
        ["TerminalEmulator"] = LauncherCategory.System,
        ["FileManager"] = LauncherCategory.System,
        ["Monitor"] = LauncherCategory.System,
        ["PackageManager"] = LauncherCategory.System,
    };

    /// <summary>The launcher categories of a <c>Categories</c> list.</summary>
    public static LauncherCategory Of(IEnumerable<string> categories)
    {
        var result = LauncherCategory.None;
        foreach (var c in categories)
        {
            if (Map.TryGetValue(c, out var l))
                result |= l;
        }
        return result;
    }
}
