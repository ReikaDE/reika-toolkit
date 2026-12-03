// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Config.Tests;

public sealed class ConfigLoaderTests : IDisposable
{
    const string Defaults = """
        version = 1
        [look]
        theme = "night"
        gap = 8
        scale = 1.5
        [keys]
        "Alt+Tab" = "switch"
        """;

    static readonly ConfigSchema Schema = new(Defaults, 1, ["keys"]);
    readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("reika-config-");

    public void Dispose() => _dir.Delete(recursive: true);

    string File(string name, string text)
    {
        var path = Path.Combine(_dir.FullName, name);
        System.IO.File.WriteAllText(path, text);
        return path;
    }

    ConfigSettings Load(string text) => ConfigLoader.Load(Schema, new([File("user.toml", text)]));

    [Fact]
    public void AWrongTypeIsAnErrorAtTheValue()
    {
        var e = Assert.Throws<ConfigException>(() => Load("[look]\ntheme = \"smog\"\ngap = \"wide\"\n"));
        Assert.Equal((3, 7), (e.Line, e.Column));
        Assert.Contains("`look.gap`: expected an integer, found a string", e.Message);
    }

    [Fact]
    public void AWrongTypeIsFoundInDottedKeysAndInlineTables()
    {
        Assert.Equal(2, Assert.Throws<ConfigException>(() => Load("# x\nlook.gap = true\n")).Line);
        Assert.Equal(3, Assert.Throws<ConfigException>(() => Load("\n\nlook = { gap = [1] }\n")).Line);
    }

    [Fact]
    public void ATableWhereAValueBelongsIsAnError() =>
        Assert.Equal(1, Assert.Throws<ConfigException>(() => Load("[look.theme]\nname = \"x\"\n")).Line);

    [Fact]
    public void AnIntegerIsAFloat()
    {
        var s = Load("[look]\nscale = 2\n");
        Assert.Equal(2.0, s.Get<double>("look.scale"));
    }

    [Fact]
    public void FreeTablesAreNotTypeChecked() =>
        Assert.Equal(1L, Load("[keys]\n\"Alt+Tab\" = 1\n").Get<long>("keys.Alt+Tab"));

    [Fact]
    public void SyntaxErrorsHaveTheirColumnAsInRust()
    {
        // reika-config (Rust) reports this one at 3:7 too.
        var e = Assert.Throws<ConfigException>(() => Load("[look]\ntheme = \"smog\"\ngap = = 3\n"));
        Assert.Equal((3, 7), (e.Line, e.Column));
    }

    [Fact]
    public void ReadsByDottedPath()
    {
        var s = Load("[look]\ntheme = \"smog\"\n");
        Assert.Equal("smog", s.Get<string>("look.theme"));
        Assert.Equal(8L, s.Get<long>("look.gap"));
        Assert.False(s.TryGet<string>("look.gap", out _));
        Assert.False(s.TryGet<string>("look.missing", out _));
        Assert.Throws<KeyNotFoundException>(() => s.Get<long>("look.theme"));
    }

    [Fact]
    public void AnUnreadableLayerIsAnError()
    {
        var dir = Path.Combine(_dir.FullName, "user.toml");
        Directory.CreateDirectory(dir);
        var e = Assert.Throws<ConfigException>(() => ConfigLoader.Load(Schema, new([dir])));
        Assert.Equal(dir, e.FilePath);
    }

    [Fact]
    public void TheStandardLayersFollowTheEnvironment()
    {
        var layers = ConfigLayers.Standard("shell", "shell.toml");
        Assert.Equal("/usr/share/reika/shell/shell.toml", layers.Paths[0]);
        Assert.Equal(Path.Combine(ConfigLayers.UserDirectory()!, "shell", "shell.toml"), layers.Paths[1]);
    }

    [Fact]
    public void AtomicWritesReplaceTheFileAndLeaveNothingBehind()
    {
        var path = Path.Combine(_dir.FullName, "a", "b", "user.toml");
        ConfigFiles.WriteAtomic(path, "[look]\ngap = 1\n");
        ConfigFiles.WriteAtomic(path, "[look]\ngap = 2\n");
        Assert.Equal("[look]\ngap = 2\n", System.IO.File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }
}
