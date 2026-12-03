// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(Reika.Localization.Tests.HeadlessApp))]

namespace Reika.Localization.Tests;

/// <summary>Avalonia without a display, for the tests.</summary>
public sealed class HeadlessApp : Application
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<HeadlessApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true });
}

public sealed class LiveSwitchTests : LanguageTest
{
    static readonly Lazy<HeadlessUnitTestSession> Session = new(() => HeadlessUnitTestSession.StartNew(typeof(HeadlessApp)));

    [Fact]
    public async Task TextFollowsTheLanguageWhileShown()
    {
        var seen = await Session.Value.Dispatch(() =>
        {
            Localization.SetLanguage("en-US");
            var view = new LanguageView();
            var window = new Window { Content = view };
            window.Show();
            var heading = view.FindControl<TextBlock>("Heading")!;
            var edit = view.FindControl<MenuItem>("Edit")!;
            var seen = new List<(string?, object?)>();
            foreach (var language in new[] { "en-US", "ja-JP", Localization.PseudoLanguage, "en-US" })
            {
                Localization.SetLanguage(language);
                seen.Add((heading.Text, edit.Header));
            }
            window.Close();
            return seen;
        }, TestContext.Current.CancellationToken);

        Assert.Equal(("Settings", "_Edit"), seen[0]);
        Assert.Equal(("設定", "編集(_E)"), seen[1]);
        Assert.StartsWith("[Şḗŧŧīƞɠş", seen[2].Item1, StringComparison.Ordinal);
        Assert.StartsWith("[_Eḓīŧ", (string?)seen[2].Item2, StringComparison.Ordinal);
        Assert.Equal(seen[0], seen[3]);
        Assert.Empty(Problems);
    }
}
