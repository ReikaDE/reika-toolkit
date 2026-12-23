// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Reika.UI.Controls;
using Reika.UI.Theme;
using L = Reika.Localization.Localization;

namespace Reika.UI.Tests;

/// <summary>Avalonia without a display, with Reika's theme.</summary>
public sealed class HeadlessApp : Application
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<HeadlessApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true });
}

[Collection(EnvironmentTest.Name)]
public sealed class HeadlessThemeTests
{
    static readonly Lazy<HeadlessUnitTestSession> Session = new(() => HeadlessUnitTestSession.StartNew(typeof(HeadlessApp)));

    static Task<T> Run<T>(Func<T> action) => Session.Value.Dispatch(action, TestContext.Current.CancellationToken);

    static ThemeData Light()
    {
        var text = ThemeFileTests.NightText()
            .Replace("id = \"night\"", "id = \"light\"", StringComparison.Ordinal)
            .Replace("dark = true", "dark = false", StringComparison.Ordinal)
            .Replace("\nink = \"", "\nink = \"#010203\"\nold-ink = \"", StringComparison.Ordinal);
        return ThemeData.Parse(text);
    }

    [Fact]
    public async Task SwitchingChangesTheSameBrushes()
    {
        var (before, after, same, variant, applied) = await Run(() =>
        {
            var theme = new ReikaTheme(ThemeData.BuiltIn);
            var app = Application.Current!;
            app.Styles.Add(theme);
            try
            {
                var applied = 0;
                theme.Applied += (_, _) => applied++;
                var text = new TextBlock();
                var window = new Window { Content = text };
                window.Show();
                var brush = (SolidColorBrush)text.Foreground!;
                var before = brush.Color;
                theme.Apply(Light());
                var after = ((SolidColorBrush)text.Foreground!).Color;
                var same = ReferenceEquals(brush, text.Foreground);
                var variant = app.RequestedThemeVariant;
                window.Close();
                return (before, after, same, variant, applied);
            }
            finally
            {
                app.Styles.Remove(theme);
            }
        });
        Assert.Equal(ThemeData.BuiltIn.Colors["ink"], before);
        Assert.Equal(Color.Parse("#010203"), after);
        Assert.True(same);
        Assert.Equal(ThemeVariant.Light, variant);
        Assert.Equal(1, applied);
    }

    [Fact]
    public async Task FontsFollowTheLanguage()
    {
        var (english, chinese) = await Run(() =>
        {
            var theme = new ReikaTheme(ThemeData.BuiltIn);
            var language = L.Language;
            try
            {
                L.SetLanguage("en-US");
                var english = (FontFamily)theme.Resources["Reika.Font.Ui"]!;
                L.SetLanguage("zh-TW");
                var chinese = (FontFamily)theme.Resources["Reika.Font.Ui"]!;
                return (english, chinese);
            }
            finally
            {
                L.SetLanguage(language);
            }
        });
        Assert.Equal("Noto Sans JP", english.FamilyNames[1]);
        Assert.Equal("Noto Sans CJK TC", chinese.FamilyNames[1]);
    }

    [Fact]
    public async Task TokensAreResources()
    {
        var found = await Run(() =>
        {
            var theme = new ReikaTheme(ThemeData.BuiltIn);
            string[] keys =
            [
                "Reika.Brush.Surface000", "Reika.Brush.InkMuted", "Reika.Color.Cyan", "Reika.Shadow.FieldGlow",
                "Reika.Radius.Chamfer", "Reika.Spacing.Space2", "Reika.Font.Mono", "Reika.Type.Body.Size",
                "Reika.Type.Label.LetterSpacing", "ThemeAccentBrush", "ContentControlThemeFontFamily",
            ];
            return keys.Where(k => !theme.Resources.ContainsKey(k)).ToList();
        });
        Assert.Empty(found);
    }

    [Fact]
    public async Task InactiveWindowsAreMarked()
    {
        var (shown, hidden, again) = await Run(() =>
        {
            WindowActivity.Watch();
            var window = new Window();
            bool Marked()
            {
                // Headless windows post their activation.
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                return window.Classes.Contains(WindowActivity.InactiveClass);
            }
            window.Show();
            var shown = Marked();
            window.Hide();
            var hidden = Marked();
            window.Show();
            var again = Marked();
            window.Close();
            return (shown, hidden, again);
        });
        Assert.False(shown);
        Assert.True(hidden);
        Assert.False(again);
    }

    [Fact]
    public async Task TheFocusRingIsNotClippedToItsControl()
    {
        var (rings, clipped) = await Run(() =>
        {
            var app = Application.Current!;
            var theme = new ReikaTheme(ThemeData.BuiltIn);
            app.Styles.Add(theme);
            try
            {
                var button = new Button { Content = "x" };
                var window = new Window { Content = button };
                window.Show();
                button.Focus(Avalonia.Input.NavigationMethod.Tab);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                // It is drawn outside the control, where a clip leaves nothing.
                var rings = window.GetVisualDescendants().OfType<FocusRing>().ToList();
                var clipped = rings.Any(r => r.Clip is not null || r.ClipToBounds);
                window.Close();
                return (rings.Count, clipped);
            }
            finally
            {
                app.Styles.Remove(theme);
            }
        });
        Assert.Equal(1, rings);
        Assert.False(clipped);
    }

    [Fact]
    public async Task EveryControlGetsReikasTemplate()
    {
        var missing = await Run(() =>
        {
            var app = Application.Current!;
            var theme = new ReikaTheme(ThemeData.BuiltIn);
            app.Styles.Add(theme);
            try
            {
                Control[] controls =
                [
                    new Button(), new ToggleSwitch(), new Slider(), new TextBox(), new ComboBox(),
                    new RadioButton(), new ScrollViewer { Content = new Border { Height = 2000 } },
                    new Menu { ItemsSource = new[] { new MenuItem() } },
                    new Segmented { ItemsSource = new[] { new SegmentedItem(), new SegmentedItem() } },
                    new AppletPopup(), new DialogCard(), new Icon { Glyph = "check" },
                    new ChamferBorder(), new PixelLine(),
                ];
                var window = new Window { Content = new StackPanel { Children = { } }, Width = 600, Height = 800 };
                var panel = (StackPanel)window.Content;
                foreach (var c in controls)
                    panel.Children.Add(c);
                window.Show();
                window.UpdateLayout();
                var missing = controls.OfType<Avalonia.Controls.Primitives.TemplatedControl>()
                    .Where(c => c.Template is null || !c.GetVisualChildren().Any())
                    .Select(c => c.GetType().Name).ToList();
                // Reika's templates, not the simple theme's.
                var button = panel.Children.OfType<Button>().First(b => b.GetType() == typeof(Button));
                if (!button.GetVisualDescendants().OfType<ChamferBorder>().Any())
                    missing.Add("Button without a ChamferBorder");
                window.Close();
                return missing;
            }
            finally
            {
                app.Styles.Remove(theme);
            }
        });
        Assert.Empty(missing);
    }

    [Fact]
    public async Task ALineIsOneDevicePixel()
    {
        var (horizontal, vertical) = await Run(() =>
        {
            var across = new PixelLine { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
            var down = new PixelLine { Orientation = Avalonia.Layout.Orientation.Vertical, Height = 10, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
            var window = new Window { Content = new StackPanel { Children = { across, down } } };
            window.Show();
            window.UpdateLayout();
            return (across.Bounds.Height, down.Bounds.Width);
        });
        // Headless windows are drawn at scale 1; other scales are LinesAreWholeDevicePixels.
        Assert.Equal(1, horizontal);
        Assert.Equal(1, vertical);
    }
}
