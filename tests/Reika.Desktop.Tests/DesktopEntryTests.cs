// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Globalization;

namespace Reika.Desktop.Tests;

public class DesktopEntryTests
{
    const string Editor = """
        # A comment
        [Desktop Entry]
        Type=Application
        Name=Text Editor
        Name[ja]=テキストエディター
        Name[pt_BR]=Editor de texto
        Name[sr@latin]=Uređivač teksta
        GenericName=Editor
        Comment=Edit text files\sand notes
        Keywords=text;plain;
        Keywords[ja]=テキスト;メモ;
        Icon=org.example.Editor
        Exec=editor %F
        Categories=Utility;TextEditor;Development;
        StartupWMClass=Editor
        Name=Second name, ignored

        [Desktop Action new-window]
        Name=New Window
        Exec=editor --new-window
        """;

    static DesktopEntry Parse(string text = Editor) => DesktopEntry.Parse("org.example.Editor.desktop", "/x", text)!;

    [Fact]
    public void Reads_the_main_group_and_every_language()
    {
        var e = Parse();
        Assert.Equal("Text Editor", e.Name.Value);
        Assert.Equal("Editor", e.GenericName?.Value);
        Assert.Equal("Edit text files and notes", e.Comment?.Value);
        Assert.Equal(["text", "plain", "テキスト", "メモ"], e.Keywords);
        Assert.Equal("editor %F", e.Exec);
        Assert.Equal("Editor", e.StartupWmClass);
        Assert.Equal(["Utility", "TextEditor", "Development"], e.Categories);
        Assert.Equal(LauncherCategory.System | LauncherCategory.Development, e.LauncherCategories);
        Assert.Contains("テキストエディター", e.Name.All);
        Assert.Equal(4, e.Name.All.Count());
    }

    [Theory]
    [InlineData("ja-JP", "テキストエディター")]
    [InlineData("pt-BR", "Editor de texto")]
    [InlineData("pt-PT", "Text Editor")]
    [InlineData("sr-Latn-RS", "Uređivač teksta")]
    [InlineData("en-US", "Text Editor")]
    [InlineData("", "Text Editor")]
    public void Picks_the_translation_for_a_culture(string culture, string name)
        => Assert.Equal(name, Parse().Name.For(CultureInfo.GetCultureInfo(culture)));

    [Theory]
    [InlineData("[Desktop Entry]\nType=Link\nName=A\nURL=https://example.com")]
    [InlineData("[Desktop Entry]\nType=Application\nExec=a")]
    [InlineData("[Desktop Entry]\nType=Application\nName=A")]
    [InlineData("[Other]\nType=Application\nName=A\nExec=a")]
    public void Only_applications_with_a_name_and_a_command(string text)
        => Assert.Null(DesktopEntry.Parse("a.desktop", "/a", text));

    [Fact]
    public void Lists_keep_escaped_semicolons()
        => Assert.Equal(["a;b", "c"], DesktopEntry.List(@"a\;b;c;"));

    [Fact]
    public void Shows_in_desktops_by_only_and_not()
    {
        var only = Parse(Editor + "\n").ShowsIn(["Reika"]);
        Assert.True(only);
        var text = "[Desktop Entry]\nType=Application\nName=A\nExec=a\n";
        Assert.True(Parse(text + "OnlyShowIn=Reika;KDE;").ShowsIn(["Reika"]));
        Assert.False(Parse(text + "OnlyShowIn=GNOME;").ShowsIn(["Reika"]));
        Assert.False(Parse(text + "NotShowIn=Reika;").ShowsIn(["Reika", "KDE"]));
        Assert.True(Parse(text + "NotShowIn=GNOME;").ShowsIn(["Reika"]));
    }
}
