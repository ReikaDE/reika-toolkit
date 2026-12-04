// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Reika.UI;
using Reika.UI.Theme;
using L = Reika.Localization.Localization;

namespace Reika.Gallery;

/// <summary>
/// The toolkit's gallery: every control, in every theme and language (the
/// controls from M3 part 3 on).
/// <c>--language TAG</c> starts in a language, <c>--theme ID</c> in a
/// theme, and <c>--page NAME</c> on a page; <c>--open WHAT</c> opens a popup
/// (<c>menu</c>, <c>select</c>, <c>context</c>, <c>tooltip</c>, <c>focus</c>).
/// <c>--cycle SECONDS</c> switches English, Japanese, and the pseudo-locale
/// on a timer, and <c>--cycle-themes SECONDS</c> Night and Smog, for
/// screenshots.
/// </summary>
public static class Program
{
    /// <summary>Starts the gallery.</summary>
    [STAThread]
    public static int Main(string[] args)
    {
        if (Option(args, "--language") is { } language)
            L.SetLanguage(language);
        if (Option(args, "--theme") is { } theme)
            Appearance.Override(theme);
        Appearance.Problem += (_, p) => Console.Error.WriteLine($"theme: {p}");
        L.Problem += (_, p) => Console.Error.WriteLine($"localization: {p.Description}");
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Also used by Avalonia's designer.</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseReika("org.reika.Gallery").LogToTrace();

    internal static string? Option(string[] args, string name)
    {
        var at = Array.IndexOf(args, name);
        return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
    }
}

sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new ReikaTheme());
        Appearance.Follow();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            window.Opened += async (_, _) =>
            {
                await ReikaScreens.WhenKnownAsync(window);
                foreach (var screen in window.Screens.All)
                    Console.WriteLine($"screen: {screen.DisplayName}");
                var args = desktop.Args ?? [];
                if (Program.Option(args, "--page") is { } page)
                    window.ShowPage(page);
                if (Program.Option(args, "--open") is { } open)
                {
                    // Popups need their window laid out on screen.
                    DispatcherTimer.RunOnce(() => window.OpenForScreenshot(open), TimeSpan.FromSeconds(0.5));
                }
                Console.WriteLine($"language: {L.Language}");
                Console.WriteLine($"theme: {Appearance.Current.Id}");
                Console.WriteLine("gallery: ready");
                if (Program.Option(args, "--cycle") is { } seconds)
                    Cycle(Seconds(seconds));
                if (Program.Option(args, "--cycle-themes") is { } themeSeconds)
                    CycleThemes(Seconds(themeSeconds));
            };
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }

    static TimeSpan Seconds(string text) =>
        TimeSpan.FromSeconds(double.Parse(text, System.Globalization.CultureInfo.InvariantCulture));

    static void CycleThemes(TimeSpan every)
    {
        DispatcherTimer.Run(() =>
        {
            var started = System.Diagnostics.Stopwatch.StartNew();
            Appearance.Override(Appearance.Current.Id == "smog" ? "night" : "smog");
            Console.WriteLine($"theme: {Appearance.Current.Id} ({started.Elapsed.TotalMilliseconds:F1} ms)");
            return true;
        }, every);
    }

    static void Cycle(TimeSpan every)
    {
        string[] languages = ["en-US", "ja-JP", L.PseudoLanguage];
        var next = (Array.IndexOf(languages, L.Language) + 1) % languages.Length;
        DispatcherTimer.Run(() =>
        {
            var started = System.Diagnostics.Stopwatch.StartNew();
            L.SetLanguage(languages[next]);
            Console.WriteLine($"language: {L.Language} ({started.Elapsed.TotalMilliseconds:F1} ms)");
            next = (next + 1) % languages.Length;
            return true;
        }, every);
    }
}
