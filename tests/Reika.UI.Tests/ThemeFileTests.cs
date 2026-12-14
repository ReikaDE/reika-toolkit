// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia.Media;
using Reika.UI.Theme;

namespace Reika.UI.Tests;

/// <summary>
/// Changes environment variables, which are process-wide, so these tests
/// take turns with every other test that reads them.
/// </summary>
[Collection(Name)]
public abstract class EnvironmentTest : IDisposable
{
    public const string Name = "environment";
    readonly Dictionary<string, string?> _saved = [];

    protected EnvironmentTest()
    {
        Root = Directory.CreateTempSubdirectory("reika-ui-tests-").FullName;
    }

    protected string Root { get; }

    protected void Set(string name, string? value)
    {
        _saved.TryAdd(name, Environment.GetEnvironmentVariable(name));
        Environment.SetEnvironmentVariable(name, value);
    }

    public void Dispose()
    {
        foreach (var (name, value) in _saved)
            Environment.SetEnvironmentVariable(name, value);
        Directory.Delete(Root, recursive: true);
        GC.SuppressFinalize(this);
    }
}

public sealed class ThemeFileTests : EnvironmentTest
{
    internal static string NightText()
    {
        using var stream = typeof(ThemeData).Assembly.GetManifestResourceStream("Reika.UI.Theme.night.toml")!;
        return new StreamReader(stream).ReadToEnd();
    }

    /// <summary>Night with another ID, name, and cyan; written into <paramref name="dir"/>.</summary>
    internal static string WriteTheme(string dir, string id, string cyan = "#112233")
    {
        Directory.CreateDirectory(dir);
        var text = NightText()
            .Replace("id = \"night\"", $"id = \"{id}\"", StringComparison.Ordinal)
            .Replace("name = \"Night\"", $"name = \"{id}\"", StringComparison.Ordinal);
        var lines = text.Split('\n').Select(l => l.StartsWith("cyan = ", StringComparison.Ordinal) ? $"cyan = \"{cyan}\"" : l);
        var path = Path.Combine(dir, id + ".toml");
        File.WriteAllText(path, string.Join('\n', lines));
        return path;
    }

    void Isolate()
    {
        Set("REIKA_THEME_DIR", null);
        Set("XDG_DATA_HOME", Path.Combine(Root, "home"));
        Set("XDG_DATA_DIRS", Path.Combine(Root, "system"));
    }

    [Fact]
    public void BuiltInIsNight()
    {
        var night = ThemeData.BuiltIn;
        Assert.Equal("night", night.Id);
        Assert.True(night.Dark);
        Assert.All(ThemeData.RequiredColors, c => Assert.True(night.Colors.ContainsKey(c), c));
        Assert.NotEmpty(night.Shadows);
        Assert.Contains("ui", night.Fonts.Keys);
        Assert.Contains("body", night.Type.Keys);
    }

    [Fact]
    public void SearchesTheOverrideThenTheUserThenTheSystem()
    {
        Isolate();
        var system = Path.Combine(Root, "system/reika/theme");
        var user = Path.Combine(Root, "home/reika/theme");
        var dir = Path.Combine(Root, "override");
        WriteTheme(system, "dusk", "#000001");
        Assert.Equal(Color.Parse("#000001"), ThemeFiles.Load("dusk").Colors["cyan"]);
        WriteTheme(user, "dusk", "#000002");
        Assert.Equal(Color.Parse("#000002"), ThemeFiles.Load("dusk").Colors["cyan"]);
        Set("REIKA_THEME_DIR", dir);
        WriteTheme(dir, "dusk", "#000003");
        Assert.Equal(Color.Parse("#000003"), ThemeFiles.Load("dusk").Colors["cyan"]);
        Assert.Equal([dir, user, system], ThemeFiles.SearchPath());
    }

    [Fact]
    public void FallsBackToNightAndSaysWhy()
    {
        Isolate();
        var problems = new List<string>();
        Assert.Same(ThemeData.BuiltIn, ThemeFiles.Load("missing", problems.Add));
        Assert.Same(ThemeData.BuiltIn, ThemeFiles.Load("../night", problems.Add));
        Assert.Same(ThemeData.BuiltIn, ThemeFiles.Load(".hidden", problems.Add));
        Assert.Equal(3, problems.Count);
    }

    [Fact]
    public void SkipsABrokenFileForTheNextFolder()
    {
        Isolate();
        var user = Path.Combine(Root, "home/reika/theme");
        Directory.CreateDirectory(user);
        File.WriteAllText(Path.Combine(user, "dusk.toml"), "format = 1\nid = \"dusk\"\n[color]\ncyan = \"#123456\"\n");
        WriteTheme(Path.Combine(Root, "system/reika/theme"), "dusk", "#000001");
        var problems = new List<string>();
        Assert.Equal(Color.Parse("#000001"), ThemeFiles.Load("dusk", problems.Add).Colors["cyan"]);
        Assert.Contains(problems, p => p.Contains("no color", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("format = 2\nid = \"x\"\n", "format 2")]
    [InlineData("format = 1\n", "no id")]
    [InlineData("format = 1\nid = \"x\"\n[color]\ncyan = \"blue\"\n", "not a color")]
    public void RejectsWhatItCannotUse(string text, string why)
    {
        var e = Assert.Throws<FormatException>(() => ThemeData.Parse(text, "x.toml"));
        Assert.Contains(why, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadsTheBuiltThemesWhenThereAreSome()
    {
        // reika-theme's build, beside this checkout; CI has none.
        var dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../reika-theme/build/theme"));
        if (!Directory.Exists(dir))
            Assert.Skip($"no {dir}");
        var smog = ThemeData.Read(Path.Combine(dir, "smog.toml"));
        Assert.Equal("smog", smog.Id);
        Assert.False(smog.Dark);
        Assert.Equal(ThemeData.BuiltIn.Colors.Keys.Order(), smog.Colors.Keys.Order());
    }

    [Fact]
    public void TheSettingsChooseTheThemeAndTheVariableOverridesThem()
    {
        Isolate();
        Set("XDG_CONFIG_HOME", Path.Combine(Root, "config"));
        Set("XDG_CONFIG_DIRS", Path.Combine(Root, "etc"));
        Set("REIKA_THEME", null);
        WriteTheme(Path.Combine(Root, "home/reika/theme"), "dusk");
        WriteTheme(Path.Combine(Root, "home/reika/theme"), "dawn");
        Directory.CreateDirectory(Path.Combine(Root, "config/reika/comp"));
        File.WriteAllText(Path.Combine(Root, "config/reika/comp/config.toml"), "version = 1\n[appearance]\ntheme = \"dusk\"\n");
        var changes = new List<string>();
        void OnChanged(object? sender, ThemeData theme) => changes.Add(theme.Id);
        Appearance.Changed += OnChanged;
        try
        {
            Appearance.Override(null);
            Assert.Equal("dusk", Appearance.Current.Id);
            Set("REIKA_THEME", "dawn");
            Appearance.Reload();
            Assert.Equal("dawn", Appearance.Current.Id);
            Appearance.Override("night");
            Assert.Same(ThemeData.BuiltIn, Appearance.Current);
            Assert.Equal(["dusk", "dawn", "night"], changes.Skip(changes.Count - 3));
            Assert.Equal("ja", Appearance.Han);

            // The Han forms: a change is a change of appearance; an unknown value is Japanese.
            File.WriteAllText(Path.Combine(Root, "config/reika/comp/config.toml"), "version = 1\n[appearance]\ntheme = \"dusk\"\nhan = \"zh-cn\"\n");
            Appearance.Reload();
            Assert.Equal("zh-CN", Appearance.Han);
            Assert.Equal("night", changes[^1]);
            Assert.Equal(4, changes.Count(c => c is "dusk" or "dawn" or "night"));
            var problems = new List<string>();
            void OnProblem(object? sender, string problem) => problems.Add(problem);
            Appearance.Problem += OnProblem;
            File.WriteAllText(Path.Combine(Root, "config/reika/comp/config.toml"), "version = 1\n[appearance]\nhan = \"klingon\"\n");
            Appearance.Reload();
            Appearance.Problem -= OnProblem;
            Assert.Equal("ja", Appearance.Han);
            Assert.Contains(problems, p => p.Contains("appearance.han", StringComparison.Ordinal));
        }
        finally
        {
            Appearance.Changed -= OnChanged;
            Set("REIKA_THEME", null);
            Appearance.Override(null);
        }
    }
}
