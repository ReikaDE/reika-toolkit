// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Globalization;

namespace Reika.Desktop.Tests;

public sealed class ApplicationsTests : IDisposable
{
    readonly TempTree _tree = new();

    public void Dispose() => _tree.Dispose();

    static string App(string name, string exec, string extra = "")
        => $"[Desktop Entry]\nType=Application\nName={name}\nExec={exec}\n{extra}";

    void Install(string dir, string id, string text) => _tree.Write($"{dir}/applications/{id}", text);

    [Fact]
    public void The_first_folder_wins_and_hidden_hides()
    {
        Install("home/.local/share", "org.example.Editor.desktop", App("Mine", "editor"));
        Install("usr/share", "org.example.Editor.desktop", App("System", "editor"));
        Install("home/.local/share", "gone.desktop", App("Gone", "gone", "Hidden=true"));
        Install("usr/share", "gone.desktop", App("Gone", "gone"));
        Install("usr/share", "kde/konsole.desktop", App("Konsole", "konsole"));
        Install("usr/local/share", "helper.desktop", App("Helper", "helper", "NoDisplay=true"));
        Install("usr/share", "gnome-only.desktop", App("Gnome", "g", "OnlyShowIn=GNOME;"));
        Install("usr/share", "missing.desktop", App("Missing", "m", "TryExec=not-installed"));
        _tree.Program("bin/installed");
        Install("usr/share", "present.desktop", App("Present", "p", "TryExec=installed"));
        Install("usr/share", "link.desktop", "[Desktop Entry]\nType=Link\nName=L\nURL=x");

        var apps = Applications.Load(_tree.Environment("Reika"));
        Assert.Equal("Mine", apps.ById("org.example.Editor.desktop")?.Name.Value);
        Assert.Null(apps.ById("gone.desktop"));
        Assert.Equal("Konsole", apps.ById("kde-konsole.desktop")?.Name.Value);
        Assert.Null(apps.ById("gnome-only.desktop"));
        Assert.Null(apps.ById("missing.desktop"));
        Assert.NotNull(apps.ById("present.desktop"));
        Assert.NotNull(apps.ById("helper.desktop"));
        Assert.Equal(["Konsole", "Mine", "Present"], apps.Shown(CultureInfo.InvariantCulture).Select(e => e.Name.Value));
    }

    [Fact]
    public void Windows_find_their_entry_by_app_id()
    {
        Install("usr/share", "org.mozilla.firefox.desktop", App("Firefox", "/usr/lib/firefox/firefox %u"));
        Install("usr/share", "Alacritty.desktop", App("Alacritty", "alacritty"));
        Install("usr/share", "code.desktop", App("Code", "/usr/bin/code %F", "StartupWMClass=Code-OSS"));
        Install("usr/share", "org.gnome.Nautilus.desktop", App("Files", "nautilus"));
        Install("usr/share", "gimp-helper.desktop", App("Helper", "gimp", "NoDisplay=true"));
        Install("usr/share", "org.gimp.GIMP.desktop", App("GIMP", "gimp-3.0"));

        var apps = Applications.Load(_tree.Environment("Reika"));
        Assert.Equal("Firefox", apps.ForAppId("org.mozilla.firefox")?.Name.Value);
        Assert.Equal("Alacritty", apps.ForAppId("alacritty")?.Name.Value);
        Assert.Equal("Alacritty", apps.ForAppId("Alacritty")?.Name.Value);
        Assert.Equal("Code", apps.ForAppId("code-oss")?.Name.Value);
        Assert.Equal("Files", apps.ForAppId("nautilus")?.Name.Value);
        Assert.Equal("Firefox", apps.ForAppId("firefox")?.Name.Value);
        Assert.Equal("GIMP", apps.ForAppId("gimp")?.Name.Value);
        Assert.Null(apps.ForAppId("unknown"));
        Assert.Null(apps.ForAppId(""));
    }

    [Fact]
    public void Launching_goes_through_the_session_in_Reika()
    {
        var entry = DesktopEntry.Parse("t.desktop", "/t.desktop", App("Top", "htop", "Terminal=true"))!;
        var plain = DesktopEntry.Parse("e.desktop", "/e.desktop", App("Ed", "\"/opt/ed\" %f"))!;

        // Without reika-session: as it is.
        Assert.Equal(["/opt/ed", "/a"], new Launcher(_tree.Environment("Reika")).CommandLine(plain, ["/a"]));
        var session = _tree.Program("bin/reika-session");
        var reika = new Launcher(_tree.Environment("Reika"));
        Assert.Equal([session, "run", "--", "/opt/ed", "/a"], reika.CommandLine(plain, ["/a"]));
        Assert.Equal([session, "run", "--", "alacritty", "-e", "htop"], reika.CommandLine(entry));
        // In another desktop: as it is.
        Assert.Equal(["/opt/ed"], new Launcher(_tree.Environment("KDE")).CommandLine(plain));
    }

    [Fact]
    public void Launching_starts_the_program()
    {
        var mark = Path.Join(_tree.Root, "started");
        var entry = DesktopEntry.Parse("t.desktop", "/t.desktop", App("Touch", $"touch \"{mark}\""))!;
        var environment = XdgEnvironment.FromProcess() with { CurrentDesktops = ["Test"] };
        Assert.True(new Launcher(environment).Launch(entry));
        for (var i = 0; i < 100 && !File.Exists(mark); i++)
            Thread.Sleep(20);
        Assert.True(File.Exists(mark));
        var broken = DesktopEntry.Parse("b.desktop", "/b.desktop", App("Broken", "/nonexistent/program"))!;
        Assert.False(new Launcher(environment).Launch(broken));
    }

    [Fact]
    public void Programs_get_the_compositors_cursor_in_Reika()
    {
        var system = _tree.Write("comp/system.toml", "[cursor]\ntheme = \"\"\nsize = 0\n");
        var user = Path.Join(_tree.Root, "comp/user.toml");
        var layers = new Reika.Config.ConfigLayers([system, user]);
        var reika = new Launcher(_tree.Environment("Reika")) { Compositor = layers };
        // Nothing set: the program keeps its own.
        Assert.Empty(reika.Cursor());
        _tree.Write("comp/user.toml", "version = 1\n[cursor]\ntheme = \"Later\"\nsize = 48\n");
        Assert.Equal(new Dictionary<string, string> { ["XCURSOR_THEME"] = "Later", ["XCURSOR_SIZE"] = "48" }, reika.Cursor());
        // Not in another desktop, whose compositor is another.
        Assert.Empty(new Launcher(_tree.Environment("KDE")) { Compositor = layers }.Cursor());
        // A file with a mistake: nothing.
        _tree.Write("comp/user.toml", "version = 1\n[cursor\n");
        Assert.Empty(reika.Cursor());

        // And the started program has them.
        _tree.Write("comp/user.toml", "version = 1\n[cursor]\ntheme = \"Later\"\nsize = 48\n");
        var mark = Path.Join(_tree.Root, "cursor");
        Assert.True(reika.Run(["/bin/sh", "-c", $"echo \"$XCURSOR_THEME $XCURSOR_SIZE\" > '{mark}'"], _tree.Root));
        for (var i = 0; i < 100 && !(File.Exists(mark) && File.ReadAllText(mark).EndsWith('\n')); i++)
            Thread.Sleep(20);
        Assert.Equal("Later 48\n", File.ReadAllText(mark));
    }

    [Fact]
    public void The_installed_entries_read()
    {
        // This machine's own: every one has a name and a command that splits.
        var apps = Applications.Load(XdgEnvironment.FromProcess());
        foreach (var e in apps.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(e.Name.Value), e.Path);
            Assert.True(e.Id.EndsWith(".desktop", StringComparison.Ordinal), e.Path);
        }
        Assert.True(apps.All.Count(e => Exec.Arguments(e.Exec) is not null) >= apps.All.Count - 1);
    }
}
