// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Reika.Localization.Generator;

namespace Reika.Localization.Tests;

public sealed class AnalyzerTests
{
    const string Code = """
        class Widget
        {
            public object? Text { get; set; }
            public object? Title { get; set; }
            public object? Name { get; set; }
            public void SetTip(object control, string tip) { }
        }

        class Window
        {
            void Build(Widget w, int count, string fromCatalog)
            {
                w.Text = "Open file";
                w.Title = $"{count} files";
                w.SetTip(w, "Saves the file");
                var shown = new Widget { Text = "Close" };
                w.Text = "42";
                w.Text = "";
                w.Text = $"{count}";
                w.Text = fromCatalog;
                w.Name = "OpenButton";
                var notShown = "Not shown";
            }
        }
        """;

    [Fact]
    public async Task FindsTextShownToTheUser()
    {
        var diagnostics = await Compile.Analyze(new StringLiteralAnalyzer(), Compile.Source(Code));
        var found = diagnostics
            .Select(d => (d.Id, Line: d.Location.GetLineSpan().StartLinePosition.Line + 1))
            .OrderBy(d => d.Line)
            .ToList();
        Assert.Equal([("RKL100", 13), ("RKL100", 14), ("RKL100", 15), ("RKL100", 16)], found);
        Assert.Contains("\"Open file\" is shown to the user", diagnostics.First(d => d.Location.GetLineSpan().StartLinePosition.Line == 12).GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }
}
