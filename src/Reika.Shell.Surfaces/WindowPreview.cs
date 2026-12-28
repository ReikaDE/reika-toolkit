// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Wayland;
using NWayland;
using Reika.Protocols.ReikaWindowPreviewV1;

namespace Reika.Shell.Surfaces;

/// <summary>
/// A live picture of a window, in a <see cref="ShellWindow"/> or a popup of
/// one. The compositor draws it (<c>reika_window_preview_v1</c>): scaled down
/// to fit, centered, never enlarged. It lies over everything the shell draws
/// there, so only <see cref="Decorator.Child"/> can be seen on top of it: a
/// label, aligned to a corner, whose rectangle is left out of the picture.
/// </summary>
/// <remarks>
/// It takes the space its parent gives it, and follows scrolling and
/// clipping by its parents. It does not follow opacity, rounded or cut
/// corners, and render transforms that change without a layout pass.
/// </remarks>
public sealed class WindowPreview : Decorator
{
    /// <summary>Defines <see cref="Window"/>.</summary>
    public static readonly StyledProperty<string?> WindowProperty =
        AvaloniaProperty.Register<WindowPreview, string?>(nameof(Window));

    /// <summary>Defines <see cref="WindowSize"/>.</summary>
    public static readonly DirectProperty<WindowPreview, Size?> WindowSizeProperty =
        AvaloniaProperty.RegisterDirect<WindowPreview, Size?>(nameof(WindowSize), p => p.WindowSize);

    Link? _link;
    Size? _windowSize;

    /// <summary>The window: its <see cref="ShellToplevel.Identifier"/>. Null or empty for none.</summary>
    public string? Window
    {
        get => GetValue(WindowProperty);
        set => SetValue(WindowProperty, value);
    }

    /// <summary>
    /// The window's own size, in logical pixels. Null while there is no
    /// picture: the window is gone, or the compositor offers no previews.
    /// </summary>
    public Size? WindowSize
    {
        get => _windowSize;
        private set => SetAndRaise(WindowSizeProperty, ref _windowSize, value);
    }

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        LayoutUpdated += OnLayoutUpdated;
        Connect();
    }

    /// <inheritdoc/>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        LayoutUpdated -= OnLayoutUpdated;
        Disconnect();
        base.OnDetachedFromVisualTree(e);
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowProperty && this.IsAttachedToVisualTree())
        {
            Disconnect();
            Connect();
        }
        else if (change.Property == IsVisibleProperty)
        {
            Place();
        }
    }

    void OnLayoutUpdated(object? sender, EventArgs e) => Place();

    void Connect()
    {
        if (string.IsNullOrEmpty(Window) || TopLevel.GetTopLevel(this) is not { } top)
            return;
        var link = new Link(this, top, Window);
        if (link.Attach())
        {
            _link = link;
            Place();
        }
    }

    void Disconnect()
    {
        _link?.Dispose();
        _link = null;
        WindowSize = null;
    }

    void Place() => _link?.Place(_link.Top is { } top ? Placement.Of(this, top) : default);

    /// <summary>Where a preview goes, in its surface's coordinates.</summary>
    /// <param name="Area">The rectangle the window is fitted into; empty for no picture.</param>
    /// <param name="Visible">The part that is not clipped; null for all of it.</param>
    /// <param name="Cover">The part the child covers; null for none.</param>
    internal readonly record struct Placement(Rect Area, PixelRect? Visible, PixelRect? Cover)
    {
        public static Placement Of(WindowPreview preview, Visual top)
        {
            if (!preview.IsEffectivelyVisible || InTop(preview, top) is not { Width: > 0, Height: > 0 } area)
                return default;
            var clip = new Rect(top.Bounds.Size);
            foreach (var parent in preview.GetVisualAncestors())
            {
                if (parent == top)
                    break;
                if (parent.ClipToBounds && InTop(parent, top) is { } bounds)
                    clip = clip.Intersect(bounds);
            }
            PixelRect? cover = null;
            if (preview.Child is { IsVisible: true } child && InTop(child, top) is { Width: > 0, Height: > 0 } over)
                cover = Outward(over);
            return Of(area, clip, cover);
        }

        /// <summary>Regions have whole coordinates: a clipped edge is rounded inward, so nothing is drawn past it.</summary>
        internal static Placement Of(Rect area, Rect clip, PixelRect? cover)
        {
            if (clip.Contains(area))
                return new Placement(area, null, cover);
            var left = clip.Left > area.Left ? Math.Ceiling(clip.Left) : Math.Floor(area.Left);
            var top = clip.Top > area.Top ? Math.Ceiling(clip.Top) : Math.Floor(area.Top);
            var right = clip.Right < area.Right ? Math.Floor(clip.Right) : Math.Ceiling(area.Right);
            var bottom = clip.Bottom < area.Bottom ? Math.Floor(clip.Bottom) : Math.Ceiling(area.Bottom);
            return right <= left || bottom <= top
                ? default
                : new Placement(area, new PixelRect((int)left, (int)top, (int)(right - left), (int)(bottom - top)), cover);
        }

        static Rect? InTop(Visual visual, Visual top) =>
            visual.TransformToVisual(top) is { } matrix ? new Rect(visual.Bounds.Size).TransformToAABB(matrix) : null;

        static PixelRect Outward(Rect r)
        {
            var (left, top) = ((int)Math.Floor(r.Left), (int)Math.Floor(r.Top));
            return new PixelRect(left, top, (int)Math.Ceiling(r.Right) - left, (int)Math.Ceiling(r.Bottom) - top);
        }
    }

    /// <summary>
    /// The protocol's side. The UI thread makes it and sets the placement;
    /// everything of the protocol runs on Avalonia's Wayland thread.
    /// </summary>
    sealed class Link(WindowPreview owner, TopLevel top, string window) : IWaylandSurfaceExtension, IDisposable
    {
        readonly Lock _lock = new();
        WaylandSurfaceAttachment? _attachment;
        Placement _placement;
        WaylandSurfaceContext? _context;
        ReikaWindowPreviewV1? _preview;

        public TopLevel? Top => _attachment is null ? null : top;

        public bool Attach() => (_attachment = WaylandSurface.Attach(top, this)) is not null;

        public void Dispose()
        {
            _attachment?.Dispose();
            _attachment = null;
        }

        public void Place(Placement placement)
        {
            lock (_lock)
            {
                if (_placement == placement)
                    return;
                _placement = placement;
            }
            _attachment?.Post(Apply);
        }

        public void OnConnected(WaylandSurfaceContext context)
        {
            if (context.Bind<ReikaWindowPreviewManagerV1>(1, 1) is not { } manager)
                return;
            _context = context;
            _preview = manager.GetPreview(context.Surface, window, new Listener(this));
            manager.Destroy();
            Apply();
        }

        public void OnDisconnected()
        {
            _preview?.Destroy();
            _preview = null;
            _context = null;
            Tell(null);
        }

        void Apply()
        {
            if (_preview is null || _context is null)
                return;
            Placement p;
            lock (_lock)
                p = _placement;
            _preview.SetRectangle(new WlFixed(p.Area.X), new WlFixed(p.Area.Y), new WlFixed(p.Area.Width), new WlFixed(p.Area.Height));
            if (p.Visible is null && p.Cover is null)
            {
                _preview.SetVisibleRegion(null);
                return;
            }
            var region = _context.Compositor.CreateRegion();
            var visible = p.Visible ?? new PixelRect(
                (int)Math.Floor(p.Area.X), (int)Math.Floor(p.Area.Y),
                (int)Math.Ceiling(p.Area.Width) + 1, (int)Math.Ceiling(p.Area.Height) + 1);
            region.Add(visible.X, visible.Y, visible.Width, visible.Height);
            if (p.Cover is { } cover)
                region.Subtract(cover.X, cover.Y, cover.Width, cover.Height);
            _preview.SetVisibleRegion(region);
            region.Destroy();
        }

        void Tell(Size? size) => Dispatcher.UIThread.Post(() =>
        {
            if (owner._link == this)
                owner.WindowSize = size;
        });

        sealed class Listener(Link link) : ReikaWindowPreviewV1.Listener
        {
            protected override void WindowSize(ReikaWindowPreviewV1 eventSender, int width, int height) =>
                link.Tell(new Size(width, height));

            protected override void Closed(ReikaWindowPreviewV1 eventSender)
            {
                eventSender.Destroy();
                link._preview = null;
                link.Tell(null);
            }
        }
    }
}
