// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Reika.Localization;
using Reika.Shell.Surfaces;
using Reika.UI.Controls;
using L = Reika.Localization.Localization;

namespace Reika.Gallery;

/// <summary>
/// The gallery's panel (<c>--panel</c>): one per output, at the bottom,
/// with a menu (its run-time settings, and the lock), a search field that
/// takes the keyboard when clicked, the tray (with <c>--tray</c> or
/// <c>--tray-bus</c>), and the output's name. Not the shell's panel (M4);
/// what it is made of.
/// </summary>
sealed class GalleryPanel : ShellWindow
{
    const int Height44 = 44;
    static readonly Stopwatch Clock = Stopwatch.StartNew();

    public GalleryPanel(ShellOutput output, Action lockScreen, GalleryTray? tray)
        : base(new ShellSurfaceOptions
        {
            Layer = ShellLayer.Top,
            Edges = ShellEdges.Bottom | ShellEdges.Left | ShellEdges.Right,
            Height = Height44,
            ExclusiveZone = Height44,
            Keyboard = ShellKeyboard.OnDemand,
            Namespace = "reika-gallery-panel",
            Output = output.Name,
        })
    {
        OutputName = output.Name;
        Background = this.FindResource("Reika.Brush.Surface100") as Avalonia.Media.IBrush;

        var menu = new MenuFlyout();
        menu.Items.Add(Item(() => Strings.GalleryPanelTop, () => SetEdges(ShellEdges.Top | ShellEdges.Left | ShellEdges.Right)));
        menu.Items.Add(Item(() => Strings.GalleryPanelBottom, () => SetEdges(ShellEdges.Bottom | ShellEdges.Left | ShellEdges.Right)));
        menu.Items.Add(Item(() => Strings.GalleryPanelHide, HideForAWhile));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(() => Strings.GalleryPanelLock, lockScreen));
        menu.Opened += (_, _) => Log("menu opened");
        menu.Closed += (_, _) => Log("menu closed");

        var button = new Button
        {
            Name = "PanelMenu",
            Classes = { "ghost" },
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children = { new Icon { Glyph = "window" }, Label(() => Strings.GalleryPanelMenu) },
            },
            Flyout = menu,
            VerticalAlignment = VerticalAlignment.Center,
        };

        Search = new TextBox
        {
            Name = "PanelSearch",
            Classes = { "search" },
            Width = 300,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Search.Bind(TextBox.PlaceholderTextProperty, L.Observe(() => Strings.GalleryPanelSearch));
        Search.TextChanged += (_, _) => Log($"search: {Search.Text}");
        Search.GotFocus += (_, _) => Log("search focused");

        var name = new TextBlock { Classes = { "mono", "muted" }, VerticalAlignment = VerticalAlignment.Center };
        name.Text = output.Name;
        DockPanel.SetDock(name, Dock.Right);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, [DockPanel.DockProperty] = Dock.Right };
        right.Children.Add(name);
        // The tray at the right edge, so its buttons are where tests click.
        if (tray is not null)
            right.Children.Add(new TrayStrip(tray, output.Name));

        Content = new DockPanel
        {
            Children =
            {
                new PixelLine { Brush = this.FindResource("Reika.Brush.Line") as Avalonia.Media.IBrush, [DockPanel.DockProperty] = Dock.Top },
                new DockPanel
                {
                    Margin = new Thickness(12, 0),
                    Children =
                    {
                        right,
                        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { button, Search } },
                    },
                },
            },
        };

        var opened = 0.0;
        Opened += (_, _) =>
        {
            opened = Clock.Elapsed.TotalMilliseconds;
            Log($"opened, scale {RenderScaling}");
        };
        ScalingChanged += (_, _) => Log($"scale {RenderScaling}, {Clock.Elapsed.TotalMilliseconds - opened:F0} ms after opening");
        Resized += (_, e) => Log($"size {e.ClientSize.Width}x{e.ClientSize.Height}");
        Activated += (_, _) => Log("got the keyboard");
        Closed += (_, _) => Log("closed");
    }

    public string OutputName { get; }

    public TextBox Search { get; }

    void HideForAWhile()
    {
        SetExclusiveZone(0);
        SetMargin(Options.Edges.HasFlag(ShellEdges.Top) ? new Thickness(0, -Height44, 0, 0) : new Thickness(0, 0, 0, -Height44));
        Log("hidden");
        DispatcherTimer.RunOnce(() =>
        {
            SetMargin(default);
            SetExclusiveZone(Height44);
            Log("shown");
        }, TimeSpan.FromSeconds(2));
    }

    void Log(string what) => Console.WriteLine($"panel {OutputName}: {what}");

    /// <summary>
    /// <c>--grow-menu</c>: a menu with one entry that gets eight more while
    /// open, as a menu filled in place; logs where its popup is before and
    /// after.
    /// </summary>
    public void GrowMenu()
    {
        var menu = new MenuFlyout();
        var first = Item(() => Strings.GalleryTrayLoading, () => { });
        menu.Items.Add(first);
        void Where(string when)
        {
            if (TopLevel.GetTopLevel(first) is WindowBase popup)
                Log($"grow menu {when}: at {popup.PointToScreen(default)}, {popup.Bounds.Width}x{popup.Bounds.Height}");
        }
        menu.Opened += (_, _) => DispatcherTimer.RunOnce(() =>
        {
            Where("opened");
            for (var i = 0; i < 8; i++)
                menu.Items.Add(Item(() => Strings.GalleryPanelLock, () => { }));
            DispatcherTimer.RunOnce(() => Where("grown"), TimeSpan.FromSeconds(1));
        }, TimeSpan.FromSeconds(1));
        menu.ShowAt(this);
    }

    static MenuItem Item(Func<string> text, Action action)
    {
        var item = new MenuItem();
        item.Bind(MenuItem.HeaderProperty, L.Observe(text));
        item.Click += (_, _) => action();
        return item;
    }

    static TextBlock Label(Func<string> text)
    {
        var block = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        block.Bind(TextBlock.TextProperty, L.Observe(text));
        return block;
    }
}

/// <summary>The gallery's lock window content (<c>--lock</c>): any text unlocks.</summary>
sealed class GalleryLockView : StackPanel
{
    public GalleryLockView(ShellOutput output, Action unlock)
    {
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        Spacing = 12;
        Width = 320;

        var title = new TextBlock { Classes = { "title" }, HorizontalAlignment = HorizontalAlignment.Center };
        title.Bind(TextBlock.TextProperty, L.Observe(() => Strings.GalleryLockTitle));
        var name = new TextBlock { Classes = { "mono", "muted" }, HorizontalAlignment = HorizontalAlignment.Center };
        name.Text = output.Name;
        Password = new TextBox { Name = "LockPassword", PasswordChar = '•' };
        Password.Bind(TextBox.PlaceholderTextProperty, L.Observe(() => Strings.GalleryLockPassword));
        var hint = new TextBlock { Classes = { "hint" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center };
        hint.Bind(TextBlock.TextProperty, L.Observe(() => Strings.GalleryLockHint));
        Password.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter && !string.IsNullOrEmpty(Password.Text))
                unlock();
        };
        Children.Add(new Icon { Glyph = "lock", Size = 40, HorizontalAlignment = HorizontalAlignment.Center });
        Children.Add(title);
        Children.Add(name);
        Children.Add(Password);
        Children.Add(hint);
        AttachedToVisualTree += (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is Window window)
                window.Opened += (_, _) => Console.WriteLine($"lock {output.Name}: opened, scale {window.RenderScaling}");
            Dispatcher.UIThread.Post(() => Password.Focus());
        };
    }

    public TextBox Password { get; }
}
