// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Microsoft.CodeAnalysis;
using Reika.Localization.Generator;

namespace Reika.Localization.Tests;

public sealed class GeneratorTests
{
    const string English = """
        # A comment.
        app-title = Files
        greeting = Hello, { $user-name }!
        file-menu = File
            .accesskey = F
        count = { $count ->
                [one] One item
               *[other] { $count } items
            }
        -brand = Reika
        """;

    static (Compilation Output, IReadOnlyList<Diagnostic> Diagnostics, string? Generated) Run(
        Dictionary<string, string> files, string? rootNamespace = "Sample.App", string code = "")
    {
        var (output, diagnostics, generated) = Compile.Generate(new StringsGenerator(), Compile.Source(code), files, rootNamespace);
        return (output, diagnostics.OrderBy(d => d.Id, StringComparer.Ordinal).ThenBy(d => d.Location.GetLineSpan().StartLinePosition.Line).ToList(), generated);
    }

    [Fact]
    public void GeneratesTypedAccessors()
    {
        const string use = """
            namespace Sample.App;
            static class Use
            {
                static string All() => Strings.AppTitle + Strings.Greeting("Ada") + Strings.FileMenu
                    + Strings.FileMenuLabel + Strings.Count(3) + Strings.Keys.Greeting + Strings.Catalog.Languages.Count;
            }
            """;
        var (output, diagnostics, generated) = Run(new() { ["/p/i18n/en-US/app.ftl"] = English }, code: use);
        Assert.Empty(diagnostics);
        Assert.NotNull(generated);
        Assert.Contains("namespace Sample.App;", generated, StringComparison.Ordinal);
        Assert.Contains("public static string Greeting(object? userName) => __catalog.Format(\"greeting\", (\"user-name\", userName));", generated, StringComparison.Ordinal);
        Assert.Contains("public static string FileMenuLabel => __catalog.Label(\"file-menu\");", generated, StringComparison.Ordinal);
        Assert.Contains("public const string AppTitle = \"app-title\";", generated, StringComparison.Ordinal);
        // Terms are not messages.
        Assert.DoesNotContain("Brand", generated, StringComparison.Ordinal);
        Assert.Empty(output.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity >= DiagnosticSeverity.Warning));
    }

    [Fact]
    public void NamespaceFallsBackToTheAssemblyName()
    {
        var (_, _, generated) = Run(new() { ["/p/i18n/en-US/app.ftl"] = English }, rootNamespace: null);
        Assert.Contains("namespace Sample;", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void NothingWithoutFluentFiles()
    {
        var (_, diagnostics, generated) = Run(new() { ["/p/other/notes.ftl"] = English });
        Assert.Null(generated);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void ReportsTranslationProblems()
    {
        const string japanese = """
            app-title = ファイル
            greeting = こんにちは、{ $name }さん。
            count = { $count } 件
            old-message = 古い
            """;
        var (_, diagnostics, generated) = Run(new()
        {
            ["/p/i18n/en-US/app.ftl"] = English,
            ["/p/i18n/ja-JP/app.ftl"] = japanese,
        });
        Assert.NotNull(generated);
        Assert.Collection(diagnostics,
            d => Expect(d, "RKL001", "/p/i18n/ja-JP/app.ftl", 1, "file-menu"),
            d => Expect(d, "RKL002", "/p/i18n/ja-JP/app.ftl", 4, "old-message"),
            d => Expect(d, "RKL003", "/p/i18n/ja-JP/app.ftl", 2, "$name"));
    }

    [Fact]
    public void ReportsBrokenFiles()
    {
        const string broken = """
            app-title = Files
            this is not Fluent
            app-title = Files again
            """;
        var (_, diagnostics, _) = Run(new() { ["/p/i18n/en-US/app.ftl"] = broken });
        Assert.Collection(diagnostics,
            d => Expect(d, "RKL004", "/p/i18n/en-US/app.ftl", 2, "Expected a message"),
            d => Expect(d, "RKL005", "/p/i18n/en-US/app.ftl", 3, "app-title"));
        Assert.All(diagnostics, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
    }

    [Fact]
    public void DuplicatesAcrossFilesOfOneLanguage()
    {
        var (_, diagnostics, _) = Run(new()
        {
            ["/p/i18n/en-US/a.ftl"] = "shared = One",
            ["/p/i18n/en-US/b.ftl"] = "other = Two\nshared = Three",
        });
        var d = Assert.Single(diagnostics);
        Expect(d, "RKL005", "/p/i18n/en-US/b.ftl", 2, "a.ftl");
    }

    static void Expect(Diagnostic d, string id, string path, int line, string text)
    {
        var span = d.Location.GetLineSpan();
        Assert.Equal(id, d.Id);
        Assert.Equal(path, span.Path);
        Assert.Equal(line, span.StartLinePosition.Line + 1);
        Assert.Contains(text, d.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }
}
