// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Desktop.Tests;

public sealed class IconTests : IDisposable
{
    readonly TempTree _tree = new();

    public IconTests()
    {
        var icons = "usr/share/icons";
        _tree.Write($"{icons}/hicolor/index.theme", """
            [Icon Theme]
            Name=Hicolor
            Directories=48x48/apps,scalable/apps

            [48x48/apps]
            Size=48
            Type=Fixed

            [scalable/apps]
            Size=128
            MinSize=8
            MaxSize=512
            Type=Scalable
            """);
        _tree.Write($"{icons}/hicolor/48x48/apps/org.example.App.png");
        _tree.Write($"{icons}/hicolor/scalable/apps/org.example.Vector.svg");
        _tree.Write($"{icons}/base/index.theme", """
            [Icon Theme]
            Name=Base
            Directories=16x16/actions,22x22/actions,22x22@2/actions
            ScaledDirectories=22x22@2/actions

            [16x16/actions]
            Size=16
            Type=Fixed

            [22x22/actions]
            Size=22
            Type=Threshold

            [22x22@2/actions]
            Size=22
            Scale=2
            Type=Fixed
            """);
        _tree.Write($"{icons}/base/16x16/actions/go-up.png");
        _tree.Write($"{icons}/base/22x22/actions/go-up.png");
        _tree.Write($"{icons}/base/22x22@2/actions/go-up.png");
        _tree.Write($"{icons}/base/22x22/actions/network-wireless.png");
        _tree.Write($"{icons}/base/22x22/actions/media-playback-start-symbolic.svg");
        _tree.Write($"{icons}/look/index.theme", "[Icon Theme]\nName=Look\nInherits=base\nDirectories=22x22/actions\n\n[22x22/actions]\nSize=22\n");
        _tree.Write($"{icons}/look/22x22/actions/edit-copy.png");
        _tree.Write($"{icons}/look-dark/index.theme", "[Icon Theme]\nName=Look Dark\nInherits=look\nDirectories=22x22/actions\n\n[22x22/actions]\nSize=22\n");
        _tree.Write($"{icons}/look-dark/22x22/actions/edit-copy.png");
        // A user's copy over the system's.
        _tree.Write("home/.icons/look/22x22/actions/edit-paste.png");
        _tree.Write("usr/share/pixmaps/oldapp.png");
    }

    public void Dispose() => _tree.Dispose();

    string Rel(string? path) => path is null ? "" : Path.GetRelativePath(_tree.Root, path);

    [Fact]
    public void Each_theme_finds_its_own_then_its_parents()
    {
        var smog = new IconLookup(_tree.Environment(), "look", dark: false);
        var night = new IconLookup(_tree.Environment(), "look", dark: true);
        Assert.Equal(["look", "base", "hicolor"], smog.Chain);
        Assert.Equal(["look-dark", "look", "base", "hicolor"], night.Chain);
        Assert.Equal("usr/share/icons/look/22x22/actions/edit-copy.png", Rel(smog.Find("edit-copy", 22)));
        Assert.Equal("usr/share/icons/look-dark/22x22/actions/edit-copy.png", Rel(night.Find("edit-copy", 22)));
        Assert.Equal("home/.icons/look/22x22/actions/edit-paste.png", Rel(smog.Find("edit-paste", 22)));
        Assert.Equal("usr/share/icons/base/22x22/actions/go-up.png", Rel(night.Find("go-up", 22)));
        Assert.Equal("usr/share/icons/hicolor/48x48/apps/org.example.App.png", Rel(smog.Find("org.example.App", 22)));
        Assert.Equal("usr/share/pixmaps/oldapp.png", Rel(smog.Find("oldapp", 22)));
        Assert.Null(smog.Find("nothing", 22));
    }

    [Fact]
    public void Sizes_and_scales_pick_the_folder()
    {
        var look = new IconLookup(_tree.Environment(), "look", dark: false);
        Assert.Equal("usr/share/icons/base/16x16/actions/go-up.png", Rel(look.Find("go-up", 16)));
        Assert.Equal("usr/share/icons/base/22x22/actions/go-up.png", Rel(look.Find("go-up", 24)));
        Assert.Equal("usr/share/icons/base/22x22@2/actions/go-up.png", Rel(look.Find("go-up", 22, 2)));
        // Nothing matches 40: the closest in pixels, 44 at scale 2.
        Assert.Equal("usr/share/icons/base/22x22@2/actions/go-up.png", Rel(look.Find("go-up", 40)));
        Assert.Equal("usr/share/icons/base/16x16/actions/go-up.png", Rel(look.Find("go-up", 12)));
        Assert.Equal("usr/share/icons/hicolor/scalable/apps/org.example.Vector.svg", Rel(look.Find("org.example.Vector", 64)));
    }

    [Fact]
    public void Names_fall_back_and_paths_are_themselves()
    {
        var look = new IconLookup(_tree.Environment(), "look", dark: false);
        Assert.Equal("usr/share/icons/base/22x22/actions/network-wireless.png", Rel(look.Find("network-wireless-signal-good", 22)));
        Assert.Equal("usr/share/icons/base/22x22/actions/media-playback-start-symbolic.svg", Rel(look.Find("media-playback-start-rtl-symbolic", 22)));
        Assert.Equal("usr/share/icons/hicolor/48x48/apps/org.example.App.png", Rel(look.Find("org.example.App.png", 48)));
        var file = Path.Join(_tree.Root, "usr/share/pixmaps/oldapp.png");
        Assert.Equal(file, look.Find(file, 22));
        Assert.Null(look.Find("/nonexistent.png", 22));
        Assert.Null(look.Find("", 22));
        Assert.Null(look.Find("a/b", 22));
    }

    [Fact]
    public void A_missing_theme_is_hicolor()
    {
        Assert.Equal(["hicolor"], new IconLookup(_tree.Environment(), "absent", dark: true).Chain);
        Assert.Empty(IconLookup.DarkVariants("breeze-dark"));
        Assert.Equal(["breeze-dark", "breeze-Dark", "breeze_Dark"], IconLookup.DarkVariants("breeze"));
    }

    [Fact]
    public void Svg_files_draw_and_tint()
    {
        Assert.SkipUnless(Svg.Available, "librsvg is not installed");
        var file = _tree.Write("icon.svg", """
            <svg xmlns="http://www.w3.org/2000/svg" width="16" height="8" viewBox="0 0 16 8">
              <rect x="0" y="0" width="8" height="8" fill="#ff0000"/>
            </svg>
            """);
        // 16×8 in a 32×32 square: 32×16, centered, the left half red.
        var pixels = Svg.Render(file, 32, 32)!;
        Assert.Equal((32, 32), (pixels.Width, pixels.Height));
        Assert.Equal((0, 0, 255, 255), pixels.At(4, 16));
        Assert.Equal((0, 0, 0, 0), pixels.At(4, 2));
        Assert.Equal((0, 0, 0, 0), pixels.At(24, 16));
        var tinted = pixels.Tinted(0x33, 0x66, 0x99);
        Assert.Equal((0x99, 0x66, 0x33, 255), tinted.At(4, 16));
        Assert.Equal((0, 0, 0, 0), tinted.At(24, 16));
        Assert.Null(Svg.Render(_tree.Write("bad.svg", "not svg"), 16, 16));
        Assert.Null(Svg.Render(Path.Join(_tree.Root, "absent.svg"), 16, 16));
    }

    [Fact]
    public void The_installed_breeze_themes_are_found_in_both()
    {
        var environment = XdgEnvironment.FromProcess();
        var night = new IconLookup(environment, "breeze", dark: true);
        Assert.SkipUnless(night.Chain.Contains("breeze-dark"), "Breeze is not installed");
        var smog = new IconLookup(environment, "breeze", dark: false);
        Assert.Contains("/breeze-dark/", night.Find("edit-copy", 22));
        Assert.Contains("/breeze/", smog.Find("edit-copy", 22));
        Assert.DoesNotContain("-dark", smog.Find("edit-copy", 22));
    }
}
