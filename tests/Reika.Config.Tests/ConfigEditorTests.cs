// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Config.Tests;

public sealed class ConfigEditorTests : IDisposable
{
    readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("reika-config-edit-");

    public void Dispose() => _dir.Delete(recursive: true);

    const string File = """
        # Mine.
        version = 1

        [panel]
        # Where it goes.
        edge = "top"   # not the bottom
        labels = false

        [launcher]
        favorites = [
            "a.desktop",  # first
            "b.desktop",
        ]
        """;

    [Fact]
    public void AValueIsReplacedWhereItIsAndEverythingElseStays()
    {
        var changed = ConfigEditor.With(File, "panel", "edge", ConfigEditor.String("left"));
        Assert.Equal(File.Replace("edge = \"top\"", "edge = \"left\"", StringComparison.Ordinal), changed);
    }

    [Fact]
    public void AValueOverSeveralLinesIsReplacedWhole()
    {
        var changed = ConfigEditor.With(File, "launcher", "favorites", ConfigEditor.Array(["c.desktop"]));
        Assert.EndsWith("[launcher]\nfavorites = [\"c.desktop\"]", changed, StringComparison.Ordinal);
        Assert.StartsWith(File[..File.IndexOf("[launcher]", StringComparison.Ordinal)], changed, StringComparison.Ordinal);
    }

    [Fact]
    public void ANewKeyGoesAfterTheLastKeyOfItsTable()
    {
        var changed = ConfigEditor.With(File, "panel", "thickness", ConfigEditor.Integer(48));
        Assert.Contains("labels = false\nthickness = 48\n\n[launcher]", changed, StringComparison.Ordinal);
    }

    [Fact]
    public void ANewTableGoesAtTheEnd()
    {
        var changed = ConfigEditor.With(File + "\n", "tray.visibility", "org.example Item", ConfigEditor.String("shown"));
        Assert.EndsWith("]\n\n[tray.visibility]\n\"org.example Item\" = \"shown\"\n", changed, StringComparison.Ordinal);
    }

    [Fact]
    public void ANewFileStartsWithItsVersion()
    {
        Assert.Equal("version = 1\n\n[launcher]\nfavorites = []\n", ConfigEditor.With("", "launcher", "favorites", ConfigEditor.Array([])));
        Assert.Equal("version = 1\ngaps = 4\n", ConfigEditor.With("", "", "gaps", ConfigEditor.Integer(4)));
    }

    [Fact]
    public void AKeyAtTheTopGoesBeforeTheFirstTableAndItsComment()
    {
        var changed = ConfigEditor.With("version = 1\n\n# Panel.\n[panel]\nedge = \"top\"\n", "", "extra", ConfigEditor.Bool(true));
        Assert.Equal("version = 1\nextra = true\n\n# Panel.\n[panel]\nedge = \"top\"\n", changed);
    }

    [Fact]
    public void AnEmptyTableGetsTheKeyUnderItsHeader()
    {
        var changed = ConfigEditor.With("version = 1\n[panel] # mine\n\n[clock]\n", "panel", "edge", ConfigEditor.String("top"));
        Assert.Equal("version = 1\n[panel] # mine\nedge = \"top\"\n\n[clock]\n", changed);
    }

    [Fact]
    public void ADottedKeyIsFoundWhereItIsWritten()
    {
        var text = "version = 1\npanel.edge = \"top\"\n";
        Assert.Equal("version = 1\npanel.edge = \"left\"\n", ConfigEditor.With(text, "panel", "edge", ConfigEditor.String("left")));
    }

    [Fact]
    public void RemovingTakesTheKeysLinesAndNothingElse()
    {
        var changed = ConfigEditor.Without(File, "launcher", "favorites");
        Assert.EndsWith("labels = false\n\n[launcher]\n", changed, StringComparison.Ordinal);
        Assert.Equal(File, ConfigEditor.Without(File, "panel", "thickness"));
        Assert.DoesNotContain("not the bottom", ConfigEditor.Without(File, "panel", "edge"), StringComparison.Ordinal);
    }

    [Fact]
    public void AFileWithAMistakeIsNeverChanged()
    {
        var e = Assert.Throws<ConfigException>(() => ConfigEditor.With("version = 1\n[panel]\nedge = \n", "panel", "edge", "\"top\"", "shell.toml"));
        Assert.Equal(("shell.toml", 3), (e.FilePath, e.Line));
        Assert.Throws<ConfigException>(() => ConfigEditor.Without("[a]\nx = 1\n[a]\ny = 2\n", "a", "x"));
    }

    [Fact]
    public void InlineTablesAndArraysOfTablesAreLeftToTheFile()
    {
        var inline = Assert.Throws<ConfigException>(() => ConfigEditor.With("panel = { edge = \"top\" }\n", "panel", "edge", "\"left\""));
        Assert.Contains("inline table", inline.Reason, StringComparison.Ordinal);
        var array = Assert.Throws<ConfigException>(() => ConfigEditor.With("[[outputs]]\nmatch = \"DP-1\"\n", "outputs", "match", "\"DP-2\""));
        Assert.Contains("array of tables", array.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("top")]
    [InlineData("\"a\"\nb = 1")]
    [InlineData("1 # two")]
    [InlineData("")]
    public void OnlyOneValueIsWritten(string value)
        => Assert.Throws<ArgumentException>(() => ConfigEditor.With(File, "panel", "edge", value));

    [Fact]
    public void ValuesAreTomlText()
    {
        Assert.Equal("[\"b].desktop\", \"c \\\"d\\\".desktop\"]", ConfigEditor.Array(["b].desktop", "c \"d\".desktop"]));
        Assert.Equal("\"a#b\"", ConfigEditor.With("x = 1\n", "", "x", ConfigEditor.String("a#b"))[4..^1]);
        Assert.Equal("1.0", ConfigEditor.Float(1));
        Assert.Equal("-0.25", ConfigEditor.Float(-0.25));
        Assert.Equal("\"a b\"", ConfigEditor.Key("a b"));
    }

    [Fact]
    public void WindowsLineEndsStay()
    {
        var changed = ConfigEditor.With("version = 1\r\n[panel]\r\nedge = \"top\"\r\n", "panel", "labels", ConfigEditor.Bool(false));
        Assert.Equal("version = 1\r\n[panel]\r\nedge = \"top\"\r\nlabels = false\r\n", changed);
    }

    [Fact]
    public void AFileIsWrittenOnlyWhenItChanges()
    {
        var path = Path.Combine(_dir.FullName, "shell", "shell.toml");
        ConfigEditor.Set(path, "panel", "edge", ConfigEditor.String("top"));
        Assert.Equal("version = 1\n\n[panel]\nedge = \"top\"\n", System.IO.File.ReadAllText(path));
        var written = System.IO.File.GetLastWriteTimeUtc(path);
        System.IO.File.SetLastWriteTimeUtc(path, written.AddDays(-1));
        ConfigEditor.Set(path, "panel", "edge", ConfigEditor.String("top"));
        Assert.Equal(written.AddDays(-1), System.IO.File.GetLastWriteTimeUtc(path));
        ConfigEditor.Remove(path, "panel", "edge");
        Assert.Equal("version = 1\n\n[panel]\n", System.IO.File.ReadAllText(path));
    }
}
