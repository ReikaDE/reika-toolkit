// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Reika.Localization;
using Reika.Services.Tray;
using L = Reika.Localization.Localization;

namespace Reika.Gallery;

/// <summary>
/// The tray hosts of the gallery's panels (<c>--tray</c> on the session bus,
/// <c>--tray-bus ADDRESS</c> on another one, such as the real session's in a
/// nested run): one set of items, shown on every panel.
/// </summary>
sealed class GalleryTray
{
    readonly List<TrayHost> _hosts = [];

    GalleryTray()
    {
    }

    /// <summary>The items of every host, in the order they came.</summary>
    public List<TrayItem> Items { get; } = [];

    /// <summary>An item came or went.</summary>
    public event EventHandler? Changed;

    public static GalleryTray? Start(string[] args)
    {
        var tray = new GalleryTray();
        if (args.Contains("--tray"))
            tray.Add("session", TrayHost.SessionBusAddress);
        if (Program.Option(args, "--tray-bus") is { } address)
            tray.Add("bus", address);
        return tray._hosts.Count > 0 ? tray : null;
    }

    void Add(string label, string? address)
    {
        if (address is null)
        {
            Console.Error.WriteLine($"tray[{label}]: no bus");
            return;
        }
        var host = new TrayHost(address, context: SynchronizationContext.Current);
        host.Diagnostic += (_, what) => Console.WriteLine($"tray[{label}]: {what}");
        host.ItemAdded += (_, item) =>
        {
            Items.Add(item);
            Changed?.Invoke(this, EventArgs.Empty);
        };
        host.ItemRemoved += (_, item) =>
        {
            Items.Remove(item);
            Changed?.Invoke(this, EventArgs.Empty);
        };
        _hosts.Add(host);
        _ = Started(label, host);
    }

    static async Task Started(string label, TrayHost host)
    {
        var started = await host.StartAsync();
        Console.WriteLine($"tray[{label}]: {(started ? host.OwnsWatcher ? "started, the watcher" : "started, following the watcher" : "not started")}");
    }
}

/// <summary>A panel's tray: a button per item, on the right.</summary>
sealed class TrayStrip : StackPanel
{
    readonly GalleryTray _tray;
    readonly string _panel;

    public TrayStrip(GalleryTray tray, string panel)
    {
        _tray = tray;
        _panel = panel;
        Orientation = Orientation.Horizontal;
        Spacing = TrayButton.Gap;
        VerticalAlignment = VerticalAlignment.Center;
        AttachedToVisualTree += (_, _) =>
        {
            _tray.Changed += Rebuild;
            Rebuild(null, EventArgs.Empty);
        };
        DetachedFromVisualTree += (_, _) => _tray.Changed -= Rebuild;
    }

    void Rebuild(object? sender, EventArgs e)
    {
        var buttons = Children.OfType<TrayButton>().ToDictionary(b => b.Item);
        Children.Clear();
        foreach (var item in _tray.Items)
            Children.Add(buttons.TryGetValue(item, out var b) ? b : new TrayButton(item, _panel));
        foreach (var gone in buttons.Values.Where(b => !_tray.Items.Contains(b.Item)))
            gone.Detach();
        Console.WriteLine($"tray on {_panel}: {_tray.Items.Count} items");
    }
}

/// <summary>
/// One item: its icon (or its name's first letter), its tooltip, and its
/// menu. A left click activates it (or opens the menu, if it takes no
/// click), a right click opens the menu, a middle click is its secondary
/// action, and the wheel scrolls it.
/// </summary>
sealed class TrayButton : Button
{
    public const double Size = 32, Gap = 4, IconSize = 20;

    readonly string _panel;
    readonly TextBlock _letter = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly Image _image = new() { Width = IconSize, Height = IconSize };
    MenuFlyout? _open;

    public TrayButton(TrayItem item, string panel)
    {
        Item = item;
        _panel = panel;
        Classes.Add("ghost");
        Width = Size;
        Height = Size;
        Padding = default;
        HorizontalContentAlignment = HorizontalAlignment.Center;
        VerticalContentAlignment = VerticalAlignment.Center;
        Content = new Panel { Children = { _letter, _image } };
        item.Changed += Update;
        Update(null, EventArgs.Empty);

        Click += async (_, _) =>
        {
            Log("click");
            if (await Item.ActivateAsync() == TrayActivation.ShowMenu)
                await OpenMenuAsync();
        };
        AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Right)
                _ = OpenMenuAsync();
            else if (e.InitialPressMouseButton == MouseButton.Middle)
                _ = Item.SecondaryActivateAsync();
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        PointerWheelChanged += (_, e) =>
        {
            var horizontal = Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y);
            _ = Item.ScrollAsync((int)Math.Round(-(horizontal ? e.Delta.X : e.Delta.Y)), horizontal);
        };
    }

    public TrayItem Item { get; }

    public void Detach()
    {
        Item.Changed -= Update;
        _open?.Hide();
    }

    void Update(object? sender, EventArgs e)
    {
        var item = Item;
        var name = item.Name;
        _letter.Text = item.State == TrayItemState.Loading ? "…" : name[..1].ToUpperInvariant();
        _image.Source = Pixmap(item);
        _letter.IsVisible = _image.Source is null;
        Opacity = item.State == TrayItemState.NotResponding || item.Status == TrayItemStatus.Passive ? 0.5 : 1;
        var tip = item.State == TrayItemState.NotResponding ? Strings.GalleryTrayNotResponding(name)
            : item.ToolTipTitle.Length > 0 ? item.ToolTipText.Length > 0 ? $"{item.ToolTipTitle}\n{item.ToolTipText}" : item.ToolTipTitle
            : name;
        ToolTip.SetTip(this, tip);
        Log($"{item.State}, '{name}'{(item.Status == TrayItemStatus.NeedsAttention ? ", needs attention" : "")}");
    }

    /// <summary>The pixmap nearest the icon's size in pixels, as a bitmap.</summary>
    Bitmap? Pixmap(TrayItem item)
    {
        var want = IconSize * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        var best = item.IconPixmaps.OrderBy(p => p.Width >= want ? p.Width - want : (want - p.Width) * 4).FirstOrDefault();
        if (best is null)
            return null;
        var bitmap = new WriteableBitmap(new PixelSize(best.Width, best.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using var buffer = bitmap.Lock();
        var bgra = new byte[best.Pixels.Length];
        for (var i = 0; i < bgra.Length; i += 4)
        {
            // ARGB in network order to BGRA.
            bgra[i] = best.Pixels[i + 3];
            bgra[i + 1] = best.Pixels[i + 2];
            bgra[i + 2] = best.Pixels[i + 1];
            bgra[i + 3] = best.Pixels[i];
        }
        for (var row = 0; row < best.Height; row++)
            System.Runtime.InteropServices.Marshal.Copy(bgra, row * best.Width * 4, buffer.Address + row * buffer.RowBytes, best.Width * 4);
        return bitmap;
    }

    /// <summary>
    /// Opens the menu: with its entries if the program answers quickly, as
    /// it usually does; otherwise at once with a loading entry, then again
    /// with the entries. A popup is placed when it opens and not again when
    /// it grows, so the filled menu is a new popup.
    /// </summary>
    async Task OpenMenuAsync()
    {
        _open?.Hide();
        var took = Stopwatch.StartNew();
        var asking = Item.GetMenuAsync();
        MenuFlyout? loading = null;
        var closed = false;
        if (await Task.WhenAny(asking, Task.Delay(QuickMenu)) != asking)
        {
            loading = NewMenu();
            loading.Items.Add(Disabled(() => Strings.GalleryTrayLoading));
            loading.Closed += (_, _) => closed = true;
            loading.ShowAt(this);
        }
        var answer = await asking;
        if (closed || (loading is not null && _open != loading))
            return;
        loading?.Hide();
        if (answer.State == TrayMenuState.ShownByItem)
            return;
        var menu = NewMenu();
        switch (answer.State)
        {
            case TrayMenuState.NotResponding:
                menu.Items.Add(Disabled(() => Strings.GalleryTrayMenuNotResponding));
                break;
            case TrayMenuState.Broken:
                menu.Items.Add(Disabled(() => Strings.GalleryTrayMenuBroken));
                break;
            default:
                foreach (var entry in answer.Entries)
                    menu.Items.Add(Entry(answer, entry));
                if (menu.Items.Count == 0)
                    menu.Items.Add(Disabled(() => Strings.GalleryTrayMenuEmpty));
                break;
        }
        menu.ShowAt(this);
        Log($"menu {answer.State}, {answer.Entries.Count} entries, {took.ElapsedMilliseconds} ms{(loading is null ? "" : ", after a loading menu")}");
    }

    static readonly TimeSpan QuickMenu = TimeSpan.FromMilliseconds(150);

    MenuFlyout NewMenu()
    {
        var menu = new MenuFlyout { Placement = PlacementMode.TopEdgeAlignedRight };
        menu.Opened += (_, _) => Log("menu opened");
        menu.Closed += (_, _) => Log("menu closed");
        _open = menu;
        return menu;
    }

    Control Entry(TrayMenu menu, TrayMenuEntry entry)
    {
        if (entry.Kind == TrayMenuEntryKind.Separator)
            return new Separator { IsVisible = entry.Visible };
        var item = new MenuItem
        {
            Header = entry.Label,
            IsEnabled = entry.Enabled,
            IsVisible = entry.Visible,
            ToggleType = entry.Toggle switch
            {
                TrayMenuToggle.Check => MenuItemToggleType.CheckBox,
                TrayMenuToggle.Radio => MenuItemToggleType.Radio,
                _ => MenuItemToggleType.None,
            },
            IsChecked = entry.Checked,
        };
        foreach (var child in entry.Children)
            item.Items.Add(Entry(menu, child));
        if (entry.Children.Count == 0)
            item.Click += async (_, _) =>
            {
                Log($"menu entry {entry.Id} '{entry.Label}'");
                await menu.ClickAsync(entry);
            };
        return item;
    }

    static MenuItem Disabled(Func<string> text)
    {
        var item = new MenuItem { IsEnabled = false };
        item.Bind(MenuItem.HeaderProperty, L.Observe(text));
        return item;
    }

    void Log(string what) => Console.WriteLine($"tray on {_panel}: {Item.Service}: {what}");
}
