// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Localization.Tests;

public sealed class CatalogTests : LanguageTest
{
    static readonly Catalog Catalog = new("tests", new Dictionary<string, IReadOnlyList<string>>
    {
        ["en-US"] = ["""
            hello = Hello, { $name }!
            files = { $count ->
                    [0] No files
                    [one] One file
                   *[other] { $count } files
                }
            size = { $size } GB
            only-english = Only in English
            file-menu = File
                .accesskey = F
            edit-menu = Edit
                .accesskey = E
            save-as = Save_as
                .accesskey = a
            today = Today is { $date }.
            full-date = dddd, MMMM d, yyyy
            time-12 = h:mm tt
            unit = ms
            """],
        ["ja-JP"] = ["""
            hello = こんにちは、{ $name }さん。
            files = { $count ->
                    [0] ファイルはありません
                   *[other] ファイル { $count } 件
                }
            size = { $size } GB
            file-menu = ファイル
                .accesskey = F
            """],
        ["de-DE"] = ["size = { $size } GB"],
    });

    static string In(string language, Func<string> text)
    {
        Localization.SetLanguage(language);
        return text();
    }

    [Fact]
    public void FormatsInTheLanguage()
    {
        Assert.Equal("Hello, Ada!", In("en-US", () => Catalog.Format("hello", ("name", "Ada"))));
        Assert.Equal("こんにちは、Adaさん。", In("ja-JP", () => Catalog.Format("hello", ("name", "Ada"))));
        Assert.Empty(Problems);
    }

    [Fact]
    public void FallsBackPerMessage()
    {
        Assert.Equal("Only in English", In("ja-JP", () => Catalog.Format("only-english")));
        // Same language, other region; a language with no catalog.
        Assert.Equal("こんにちは、Adaさん。", In("ja", () => Catalog.Format("hello", ("name", "Ada"))));
        Assert.Equal("Hello, Ada!", In("fr-FR", () => Catalog.Format("hello", ("name", "Ada"))));
        Assert.Empty(Problems);
    }

    [Fact]
    public void MissingMessageShowsItsIdAndIsReported()
    {
        Assert.Equal("no-such-message", In("ja-JP", () => Catalog.Format("no-such-message")));
        var problem = Assert.Single(Problems);
        Assert.Equal("no-such-message", problem.Id);
        Assert.Equal("ja-JP", problem.Language);
    }

    [Theory]
    [InlineData("en-US", 1234.5, "1,234.5 GB")]
    [InlineData("ja-JP", 1234.5, "1,234.5 GB")]
    [InlineData("de-DE", 1234.5, "1.234,5 GB")]
    [InlineData("de-DE", 2000, "2.000 GB")]
    public void NumbersFollowTheLanguage(string language, double size, string expected) =>
        Assert.Equal(expected, In(language, () => Catalog.Format("size", ("size", size))));

    [Theory]
    [InlineData("en-US", 0, "No files")]
    [InlineData("en-US", 1, "One file")]
    [InlineData("en-US", 3, "3 files")]
    [InlineData("en-US", 1234, "1,234 files")]
    [InlineData("ja-JP", 0, "ファイルはありません")]
    [InlineData("ja-JP", 1, "ファイル 1 件")]
    [InlineData("ja-JP", 3, "ファイル 3 件")]
    public void Plurals(string language, int count, string expected) =>
        Assert.Equal(expected, In(language, () => Catalog.Format("files", ("count", count))));

    [Fact]
    public void DatesFollowTheLanguage()
    {
        var date = new DateTime(2026, 12, 3);
        Assert.Equal("Today is Thursday, December 3, 2026.", In("en-US", () => Catalog.Format("today", ("date", date))));
        // From the English message, so in English.
        Assert.Equal("Today is Thursday, December 3, 2026.", In("ja-JP", () => Catalog.Format("today", ("date", date))));
    }

    [Theory]
    [InlineData("en-US", "file-menu", "_File")]
    [InlineData("ja-JP", "file-menu", "ファイル(_F)")]
    [InlineData("ja-JP", "edit-menu", "_Edit")]
    [InlineData("en-US", "save-as", "S_ave__as")]
    public void Labels(string language, string id, string expected) =>
        Assert.Equal(expected, In(language, () => Catalog.Label(id)));

    [Fact]
    public void PseudoLocale()
    {
        var text = In(Localization.PseudoLanguage, () => Catalog.Format("hello", ("name", "Ada")));
        Assert.StartsWith("[Ħḗŀŀǿ, Ada!", text, StringComparison.Ordinal);
        Assert.EndsWith("·]", text, StringComparison.Ordinal);
        // A third longer, to find text that does not fit.
        Assert.True(text.Length >= "Hello, Ada!".Length * 4 / 3, text);
        // Numbers are not accented, and the access key stays the key typed.
        Assert.StartsWith("[1,234.5 ƓƁ", Catalog.Format("size", ("size", 1234.5)), StringComparison.Ordinal);
        Assert.StartsWith("[_Eḓīŧ", Catalog.Label("edit-menu"), StringComparison.Ordinal);
        Assert.Empty(Problems);
    }

    /// <summary>A date pattern keeps its fields, and its brackets come through the formatting.</summary>
    [Fact]
    public void PseudoLocaleKeepsDatePatterns()
    {
        var date = new DateTime(2026, 12, 16, 14, 5, 0);
        var full = In(Localization.PseudoLanguage, () => Catalog.Format("full-date"));
        Assert.StartsWith("[Wednesday, December 16, 2026·", date.ToString(full, System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        var time = In(Localization.PseudoLanguage, () => Catalog.Format("time-12"));
        Assert.StartsWith("[2:05 PM·", date.ToString(time, System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        // A word made of the same letters is still text.
        Assert.StartsWith("[mş", In(Localization.PseudoLanguage, () => Catalog.Format("unit")), StringComparison.Ordinal);
        Assert.Empty(Problems);
    }

    [Fact]
    public void LanguagesAreNormalized()
    {
        Localization.SetLanguage("ja_jp");
        Assert.Equal("ja-JP", Localization.Language);
        Localization.SetLanguage("QPS_PLOC");
        Assert.Equal(Localization.PseudoLanguage, Localization.Language);
    }

    [Fact]
    public void ObserveFollowsTheLanguage()
    {
        Localization.SetLanguage("en-US");
        var seen = new List<string>();
        using (Localization.Observe(() => Catalog.Format("hello", ("name", "Ada"))).Subscribe(new Observer(seen.Add)))
        {
            Localization.SetLanguage("ja-JP");
            Localization.SetLanguage("ja-JP");
        }
        Localization.SetLanguage("en-US");
        Assert.Equal(["Hello, Ada!", "こんにちは、Adaさん。"], seen);
    }

    sealed class Observer(Action<string> next) : IObserver<string>
    {
        public void OnNext(string value) => next(value);
        public void OnCompleted() { }
        public void OnError(Exception error) => throw error;
    }
}
