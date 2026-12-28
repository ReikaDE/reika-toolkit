// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Reika.Shell.Surfaces;

namespace Reika.Gallery;

/// <summary>
/// Live previews of a red window, in the top left corner. Magenta lies under
/// each preview, and must never be seen. Clicks go through the steps: at
/// rest, scrolled halfway out of view, moving, in a popup, the window
/// minimized (with the previews' own window hidden and shown again, and the
/// preview set once nothing else changes), the window closed.
/// </summary>
static class GalleryPreviews
{
    static readonly Size Thumb = new(180, 90);

    const string Name = "red";

    static ShellWindow? _host;

    public static async Task StartAsync()
    {
        var red = new Window
        {
            Width = 360,
            Height = 180,
            Title = Name,
            Background = Brushes.Red,
        };
        red.Show();
        await ShellWindows.WhenKnownAsync();
        while (Find(Name) is not { Identifier.Length: > 0 })
        {
            if (ShellWindows.HasWindowList is false)
            {
                Console.WriteLine("previews: no window list");
                return;
            }
            await Task.Delay(50);
        }
        var window = Find(Name)!;

        var label = new Border { Width = 40, Height = 12, Background = Brushes.Lime, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
        var preview = Preview(window, label);
        preview.PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowPreview.WindowSizeProperty)
                Console.WriteLine($"previews: size {preview.WindowSize?.ToString() ?? "none"}");
        };
        var card = Card(preview);
        var canvas = new Canvas { Width = 400, Height = 500, Children = { card } };
        Canvas.SetLeft(card, 20);
        Canvas.SetTop(card, 16);
        var scroll = new ScrollViewer
        {
            Content = canvas,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
        };
        var inPopup = Card(Preview(window, null));
        var popup = new Popup
        {
            PlacementTarget = scroll,
            Placement = PlacementMode.Bottom,
            Child = new Border { Background = Brushes.White, Padding = new Thickness(10), Child = inPopup },
        };
        _host = new ShellWindow(new ShellSurfaceOptions
        {
            Layer = ShellLayer.Overlay,
            Edges = ShellEdges.Top | ShellEdges.Left,
            Width = 400,
            Height = 120,
            Namespace = "reika-gallery-previews",
        })
        {
            Background = Brushes.Black,
            Content = new Panel { Children = { scroll, popup } },
        };

        var step = 0;
        var moving = false;
        void Move(TimeSpan time)
        {
            if (!moving)
                return;
            Canvas.SetLeft(card, 10 + (Math.Sin(time.TotalSeconds * 3) + 1) * 95);
            TopLevel.GetTopLevel(card)?.RequestAnimationFrame(Move);
        }
        _host.PointerPressed += (_, _) =>
        {
            switch (++step)
            {
                case 1:
                    scroll.Offset = new Vector(0, 60);
                    break;
                case 2:
                    scroll.Offset = default;
                    moving = true;
                    _host.RequestAnimationFrame(Move);
                    break;
                case 3:
                    moving = false;
                    Canvas.SetLeft(card, 20);
                    popup.IsOpen = true;
                    break;
                case 4:
                    popup.IsOpen = false;
                    ShellWindows.SetMinimized(window, true);
                    preview.Window = null;
                    _host.Hide();
                    _host.Show();
                    DispatcherTimer.RunOnce(() => preview.Window = window.Identifier, TimeSpan.FromSeconds(0.2));
                    break;
                case 5:
                    red.Close();
                    break;
            }
            // Once it is laid out, and drawn.
            DispatcherTimer.RunOnce(() => Console.WriteLine($"previews: step {step}"), TimeSpan.FromSeconds(0.3));
        };
        _host.Show();
        Console.WriteLine("previews: shown");
    }

    static WindowPreview Preview(ShellToplevel window, Control? label) => new()
    {
        Window = window.Identifier,
        Width = Thumb.Width,
        Height = Thumb.Height,
        Child = label,
    };

    static Border Card(WindowPreview preview) => new() { Background = Brushes.Magenta, Child = preview };

    static ShellToplevel? Find(string title) => ShellWindows.Windows.FirstOrDefault(w => w.Title == title);
}
