// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Avalonia.Themes.Simple;
using Reika.UI;
using L = Reika.Localization.Localization;

namespace Reika.Gallery;

/// <summary>
/// The toolkit's gallery: every control, in every theme and language (the
/// controls from M3 part 3 on).
/// <c>--language TAG</c> starts in a language; <c>--cycle SECONDS</c>
/// switches English, Japanese, and the pseudo-locale on a timer, for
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
    public override void Initialize() => Styles.Add(new SimpleTheme());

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
                Console.WriteLine($"language: {L.Language}");
                Console.WriteLine("gallery: ready");
                if (Program.Option(desktop.Args ?? [], "--cycle") is { } seconds)
                    Cycle(TimeSpan.FromSeconds(double.Parse(seconds, System.Globalization.CultureInfo.InvariantCulture)));
            };
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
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
