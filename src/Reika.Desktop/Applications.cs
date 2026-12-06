// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Globalization;

namespace Reika.Desktop;

/// <summary>
/// The installed applications: every <c>applications/</c> folder of the
/// data folders, the first of a desktop file ID winning.
/// </summary>
public sealed class Applications
{
    readonly Dictionary<string, DesktopEntry> _byId;

    Applications(XdgEnvironment environment, Dictionary<string, DesktopEntry> byId)
    {
        Environment = environment;
        _byId = byId;
    }

    /// <summary>The environment they were read with.</summary>
    public XdgEnvironment Environment { get; }

    /// <summary>
    /// Every entry that exists: not <c>Hidden</c>, shown in this desktop, and
    /// whose <c>TryExec</c> is found. <c>NoDisplay</c> ones are here too.
    /// </summary>
    public IReadOnlyCollection<DesktopEntry> All => _byId.Values;

    /// <summary>The entries for menus and the launcher: <see cref="All"/> without <c>NoDisplay</c>, by name.</summary>
    public IEnumerable<DesktopEntry> Shown(CultureInfo culture)
        => _byId.Values.Where(e => !e.NoDisplay)
            .OrderBy(e => e.Name.For(culture), StringComparer.Create(culture, CompareOptions.IgnoreCase));

    /// <summary>An entry by its desktop file ID (<c>org.example.App.desktop</c>).</summary>
    public DesktopEntry? ById(string id) => _byId.GetValueOrDefault(id);

    /// <summary>Reads them all.</summary>
    public static Applications Load(XdgEnvironment environment)
    {
        var byId = new Dictionary<string, DesktopEntry>(StringComparer.Ordinal);
        // An ID seen once, even Hidden or elsewhere shown, hides lower ones.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var data in environment.AllDataDirs)
        {
            var root = Path.Join(data, "applications");
            if (!Directory.Exists(root))
                continue;
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(root, "*.desktop", new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                    AttributesToSkip = 0,
                });
                files = files.Order(StringComparer.Ordinal).ToList();
            }
            catch (IOException)
            {
                continue;
            }
            foreach (var file in files)
            {
                var id = Path.GetRelativePath(root, file).Replace('/', '-');
                if (!seen.Add(id))
                    continue;
                string text;
                try
                {
                    text = File.ReadAllText(file);
                }
                catch (IOException)
                {
                    continue;
                }
                catch (UnauthorizedAccessException)
                {
                    continue;
                }
                var entry = DesktopEntry.Parse(id, file, text);
                if (entry is null || entry.Hidden || !entry.ShowsIn(environment.CurrentDesktops.ToHashSet()))
                    continue;
                if (entry.TryExec is { Length: > 0 } tryExec && environment.FindProgram(tryExec) is null)
                    continue;
                byId[id] = entry;
            }
        }
        return new Applications(environment, byId);
    }

    /// <summary>
    /// The entry of a window's app ID (Wayland <c>app_id</c> or X11 class):
    /// the desktop file ID, then <c>StartupWMClass</c>, then the last part of
    /// a reverse-DNS ID, then the program <c>Exec</c> runs; case is ignored
    /// after the exact ID.
    /// </summary>
    public DesktopEntry? ForAppId(string appId)
    {
        if (appId.Length == 0)
            return null;
        if (_byId.TryGetValue(appId + ".desktop", out var exact))
            return exact;
        var cmp = StringComparison.OrdinalIgnoreCase;
        var lastPart = appId.Contains('.') ? appId[(appId.LastIndexOf('.') + 1)..] : appId;
        DesktopEntry? best = null;
        var bestRank = int.MaxValue;
        foreach (var e in _byId.Values.OrderBy(e => e.Id, StringComparer.Ordinal))
        {
            var bare = e.Id[..^".desktop".Length];
            int rank;
            if (string.Equals(bare, appId, cmp))
                rank = 0;
            else if (e.StartupWmClass is { } wm && string.Equals(wm, appId, cmp))
                rank = 1;
            else if (string.Equals(bare.Contains('.') ? bare[(bare.LastIndexOf('.') + 1)..] : bare, lastPart, cmp))
                rank = 2;
            else if (Exec.Program(e.Exec) is { } program && string.Equals(program, lastPart, cmp))
                rank = 3;
            else
                continue;
            // Entries for menus beat NoDisplay helpers of the same rank.
            rank = rank * 2 + (e.NoDisplay ? 1 : 0);
            if (rank < bestRank)
            {
                best = e;
                bestRank = rank;
            }
        }
        return best;
    }
}
