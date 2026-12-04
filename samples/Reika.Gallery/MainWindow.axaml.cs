// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Reika.Localization;
using Reika.UI.Controls;
using Reika.UI.Theme;
using L = Reika.Localization.Localization;

namespace Reika.Gallery;

/// <summary>The gallery's window: a page per group of controls, and switches for the theme and the language.</summary>
public sealed partial class MainWindow : Window
{
    readonly Panel _pages;

    /// <summary>Creates the window.</summary>
    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);
        _pages = Find<Panel>("Pages");

        Find<TextBlock>("Greeting").Bind(TextBlock.TextProperty, L.Observe(() => Strings.GalleryGreeting(Period(DateTime.Now), Environment.UserName)));
        Find<TextBlock>("Storage").Bind(TextBlock.TextProperty, L.Observe(() => Strings.GalleryStorage(1234.5, 2000)));
        Find<TextBlock>("Files").Bind(TextBlock.TextProperty, L.Observe(() => Strings.GalleryFiles(3)));
        Find<TextBlock>("Today").Bind(TextBlock.TextProperty, L.Observe(() => Strings.GalleryToday(DateTime.Today)));
        ShowValue(Find<Slider>("Volume"), Find<TextBlock>("VolumeValue"));
        ShowValue(Find<Slider>("AppletSlider"), Find<TextBlock>("AppletVolume"));

        foreach (var name in IconGlyphs.Names.Order(StringComparer.Ordinal))
        {
            var cell = new StackPanel { Width = 96, Spacing = 6 };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Height = 40 };
            foreach (var size in new[] { 16.0, 22, 40 })
                row.Children.Add(new Icon { Glyph = name, Size = size, VerticalAlignment = VerticalAlignment.Bottom });
            cell.Children.Add(row);
            var caption = new TextBlock { Classes = { "mono", "muted" }, FontSize = 11 };
            caption.Text = name;
            cell.Children.Add(caption);
            Find<WrapPanel>("Icons").Children.Add(cell);
        }

        foreach (var radio in Find<StackPanel>("Nav").Children.OfType<RadioButton>())
            radio.IsCheckedChanged += (_, _) =>
            {
                if (radio.IsChecked == true && radio.Tag is string page)
                    ShowPage(page);
            };

        var themes = Find<Segmented>("Themes");
        themes.SelectedItem = Appearance.Current.Id == "smog" ? Find<SegmentedItem>("Smog") : Find<SegmentedItem>("Night");
        themes.SelectionChanged += (_, _) => Appearance.Override(themes.SelectedItem == Find<SegmentedItem>("Smog") ? "smog" : "night");
        Appearance.Changed += (_, theme) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            themes.SelectedItem = theme.Id == "smog" ? Find<SegmentedItem>("Smog") : Find<SegmentedItem>("Night"));

        var languages = Find<Segmented>("Languages");
        SelectLanguage(languages);
        languages.SelectionChanged += (_, _) =>
        {
            if (languages.SelectedItem is SegmentedItem item)
                L.SetLanguage(item.Name switch { "Japanese" => "ja-JP", "Pseudo" => L.PseudoLanguage, _ => "en-US" });
        };
        L.LanguageChanged += (_, _) => SelectLanguage(languages);
        ShowPage("controls");
    }

    /// <summary>Shows a page by its tag (<c>controls</c>, <c>fields</c>, <c>menus</c>, <c>text</c>, <c>language</c>).</summary>
    public void ShowPage(string page)
    {
        if (_showing)
            return;
        _showing = true;
        try
        {
            // The radio group unchecks the others.
            foreach (var radio in Find<StackPanel>("Nav").Children.OfType<RadioButton>())
            {
                if (Equals(radio.Tag, page))
                    radio.IsChecked = true;
            }
            foreach (var child in _pages.Children)
                child.IsVisible = Equals(child.Tag, page);
        }
        finally
        {
            _showing = false;
        }
    }

    bool _showing;

    /// <summary>Opens a popup for a screenshot: <c>menu</c>, <c>select</c>, <c>context</c>, or <c>tooltip</c>.</summary>
    public void OpenForScreenshot(string what)
    {
        switch (what)
        {
            case "menu":
                Find<MenuItem>("FileMenu").Open();
                break;
            case "select":
                ShowPage("fields");
                AfterLayout(() => Find<ComboBox>("Zones").IsDropDownOpen = true);
                break;
            case "context":
                ShowPage("menus");
                AfterLayout(() =>
                {
                    // There is no pointer in a headless session: under the button.
                    var button = Find<Button>("ContextButton");
                    if (button.ContextMenu is { } menu)
                    {
                        menu.Placement = PlacementMode.BottomEdgeAlignedLeft;
                        menu.Open(button);
                    }
                });
                break;
            case "tooltip":
                ShowPage("menus");
                AfterLayout(() =>
                {
                    ToolTip.SetPlacement(Find<Button>("TipButton"), PlacementMode.Bottom);
                    ToolTip.SetIsOpen(Find<Button>("TipButton"), true);
                });
                break;
            case "focus":
                ShowPage("fields");
                AfterLayout(() => Find<TextBox>("Search").Focus(Avalonia.Input.NavigationMethod.Tab));
                break;
        }
    }

    // A page just made visible is laid out first.
    static void AfterLayout(Action action) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(action, Avalonia.Threading.DispatcherPriority.Background);

    T Find<T>(string name)
        where T : Control => this.FindControl<T>(name) ?? throw new InvalidOperationException($"no {name}");

    void SelectLanguage(Segmented languages) =>
        languages.SelectedItem = L.Language switch
        {
            "ja-JP" => Find<SegmentedItem>("Japanese"),
            L.PseudoLanguage => Find<SegmentedItem>("Pseudo"),
            _ => Find<SegmentedItem>("English"),
        };

    static void ShowValue(RangeBase slider, TextBlock text)
    {
        void Update() => text.Text = Strings.GalleryPercent((int)Math.Round(slider.Value));
        slider.ValueChanged += (_, _) => Update();
        L.LanguageChanged += (_, _) => Update();
        Update();
    }

    static string Period(DateTime now) => now.Hour switch
    {
        < 12 => "morning",
        < 18 => "afternoon",
        _ => "evening",
    };
}
