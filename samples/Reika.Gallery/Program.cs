// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Avalonia.Wayland;
using Reika.Shell.Surfaces;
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
/// screenshots. <c>--panel</c> adds a panel on every output, following
/// hot-plug; <c>--tray</c> puts the session bus's tray items on the
/// panels, and <c>--tray-bus ADDRESS</c> those of another bus (both may be
/// given); <c>--lock</c> locks the session (any text unlocks), and
/// <c>--lock-for SECONDS</c> unlocks by itself. <c>--windows</c> prints
/// every program's windows and the desktops as they change, and
/// <c>--windows-act</c> also drives its own window through them.
/// <c>--no-screen</c> opens a panel and a lock window a second after the
/// last output goes, for which the compositor has no place.
/// <c>--previews</c> shows live previews of a window of its own, and goes
/// on to the next arrangement with each click on them. <c>--end STATUS</c>
/// ends the gallery with this exit status once it is ready.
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
        // For the tests: nothing may run once the program has ended.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Console.Out.WriteLine("gallery: exit handlers");
        return BuildAvaloniaApp().RunReika(args);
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
                // The scale of the first frame (S2b: it used to be 1).
                Console.WriteLine($"window: opened, scale {window.RenderScaling}");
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
                if (Program.Option(args, "--end") is { } status)
                    Dispatcher.UIThread.Post(() => desktop.Shutdown(int.Parse(status, System.Globalization.CultureInfo.InvariantCulture)));
                if (Program.Option(args, "--cycle") is { } seconds)
                    Cycle(Seconds(seconds));
                if (Program.Option(args, "--cycle-themes") is { } themeSeconds)
                    CycleThemes(Seconds(themeSeconds));
                _growMenu = args.Contains("--grow-menu");
                if (args.Contains("--panel"))
                    _panels = Panels(GalleryTray.Start(args));
                if (args.Contains("--windows") || args.Contains("--windows-act"))
                    await GalleryWindows.StartAsync(args.Contains("--windows-act"));
                if (args.Contains("--previews"))
                    await GalleryPreviews.StartAsync();
                if (args.Contains("--no-screen"))
                    await WithoutScreenAsync();
                if (args.Contains("--lock"))
                    await LockAsync(Program.Option(args, "--lock-for") is { } lockFor ? Seconds(lockFor) : null);
            };
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }

    static PerOutput<GalleryPanel>? _panels;
    static bool _growMenu;
    static ShellLock? _lock;

    static PerOutput<GalleryPanel> Panels(GalleryTray? tray)
    {
        if (!ShellWindow.IsSupported)
        {
            Console.Error.WriteLine("panel: the compositor offers no layer shell");
            return null!;
        }
        var panels = new PerOutput<GalleryPanel>(output => new GalleryPanel(output, () => _ = LockAsync(null), tray));
        panels.Added += (_, p) => Console.WriteLine($"panels: added {p.OutputName} ({string.Join(", ", panels.Windows.Keys.Order(StringComparer.Ordinal))})");
        if (_growMenu)
            panels.Added += (_, p) => DispatcherTimer.RunOnce(p.GrowMenu, TimeSpan.FromSeconds(1));
        panels.Removed += (_, p) => Console.WriteLine($"panels: removed {p.OutputName} ({string.Join(", ", panels.Windows.Keys.Order(StringComparer.Ordinal))})");
        ShellOutputs.Changed += (_, _) =>
            Console.WriteLine($"outputs: {string.Join(", ", ShellOutputs.Current.Select(o => $"{o.Name} {o.PixelWidth}x{o.PixelHeight}"))}");
        return panels;
    }

    static async Task WithoutScreenAsync()
    {
        await ShellOutputs.WhenKnownAsync();
        while (ShellOutputs.Current.Count > 0)
            await Task.Delay(100);
        await Task.Delay(1000);
        var panel = new ShellWindow(new ShellSurfaceOptions
        {
            Edges = ShellEdges.Bottom,
            Width = 200,
            Height = 40,
            Namespace = "reika-gallery-no-screen",
        });
        panel.Closed += (_, _) => Console.WriteLine("no screen: panel closed");
        panel.Show();
        Console.WriteLine("no screen: panel shown");
        var sessionLock = WaylandSessionLock.Lock();
        var window = new Window(sessionLock.CreateSurfaceImpl("HEADLESS-1"));
        window.Closed += (_, _) =>
        {
            Console.WriteLine("no screen: lock window closed");
            sessionLock.Unlock();
        };
        window.Show();
        Console.WriteLine("no screen: lock window shown");
    }

    static async Task LockAsync(TimeSpan? unlockAfter)
    {
        if (_lock is not null)
            return;
        if (!ShellLock.IsSupported)
        {
            Console.Error.WriteLine("lock: the compositor offers no session lock");
            return;
        }
        void Unlock()
        {
            if (_lock is null)
                return;
            _lock.Unlock();
            _lock = null;
            Console.WriteLine("lock: unlocked");
        }
        _lock = await ShellLock.LockAsync(output =>
        {
            Console.WriteLine($"lock: window for {output.Name}");
            return new GalleryLockView(output, Unlock);
        });
        _lock.Locked += (_, _) => Console.WriteLine($"lock: locked ({string.Join(", ", _lock?.Windows.Keys ?? [])})");
        _lock.Finished += (_, _) =>
        {
            Console.WriteLine("lock: finished by the compositor");
            _lock = null;
        };
        if (unlockAfter is { } after)
            DispatcherTimer.RunOnce(Unlock, after);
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
