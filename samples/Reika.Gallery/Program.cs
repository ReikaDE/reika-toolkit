// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Simple;
using Reika.UI;

namespace Reika.Gallery;

/// <summary>The toolkit's gallery: every control, in every theme and locale (from M3 part 3 on).</summary>
public static class Program
{
    /// <summary>Starts the gallery.</summary>
    [STAThread]
    public static int Main(string[] args) =>
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    /// <summary>Also used by Avalonia's designer.</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseReika("org.reika.Gallery").LogToTrace();
}

sealed class App : Application
{
    public override void Initialize() => Styles.Add(new SimpleTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Placeholder text until Reika.Localization (M3 part 2).
            var window = new Window
            {
                Title = "Reika Gallery",
                Width = 480,
                Height = 320,
                Content = new TextBlock { Text = "Reika Gallery", Margin = new Thickness(16) },
            };
            window.Opened += async (_, _) =>
            {
                await ReikaScreens.WhenKnownAsync(window);
                foreach (var screen in window.Screens.All)
                    Console.WriteLine($"screen: {screen.DisplayName}");
                Console.WriteLine("gallery: ready");
            };
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
