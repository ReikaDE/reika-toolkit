// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Reika.Localization;
using L = Reika.Localization.Localization;

namespace Reika.Gallery;

/// <summary>The gallery's window. Text with variables is bound here; the rest is in the XAML.</summary>
public sealed partial class MainWindow : Window
{
    /// <summary>Creates the window.</summary>
    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);
        var greeting = this.FindControl<TextBlock>("Greeting")!;
        var storage = this.FindControl<TextBlock>("Storage")!;
        var files = this.FindControl<TextBlock>("Files")!;
        var today = this.FindControl<TextBlock>("Today")!;
        greeting.Bind(TextBlock.TextProperty, L.Observe(() => Strings.GalleryGreeting(Period(DateTime.Now), Environment.UserName)));
        storage.Bind(TextBlock.TextProperty, L.Observe(() => Strings.GalleryStorage(1234.5, 2000)));
        files.Bind(TextBlock.TextProperty, L.Observe(() => Strings.GalleryFiles(3)));
        today.Bind(TextBlock.TextProperty, L.Observe(() => Strings.GalleryToday(DateTime.Today)));
        this.FindControl<Button>("English")!.Click += (_, _) => L.SetLanguage("en-US");
        this.FindControl<Button>("Japanese")!.Click += (_, _) => L.SetLanguage("ja-JP");
        this.FindControl<Button>("Pseudo")!.Click += (_, _) => L.SetLanguage(L.PseudoLanguage);
    }

    static string Period(DateTime now) => now.Hour switch
    {
        < 12 => "morning",
        < 18 => "afternoon",
        _ => "evening",
    };
}
