// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using Reika.Services.Tray.Proxies;
using Tmds.DBus.Protocol;

namespace Reika.Services.Tray;

/// <summary>Whether an item's state is known.</summary>
public enum TrayItemState
{
    /// <summary>Just came; its properties have not arrived yet.</summary>
    Loading,

    /// <summary>Its properties arrived.</summary>
    Ready,

    /// <summary>
    /// Its properties did not arrive in time or could not be read; the host
    /// keeps asking, less and less often (see <see cref="TrayItem.Problem"/>).
    /// </summary>
    NotResponding,
}

/// <summary>What the item says about itself (its <c>Status</c>).</summary>
public enum TrayItemStatus
{
    /// <summary>Nothing to show: a tray may hide it.</summary>
    Passive,

    /// <summary>The usual.</summary>
    Active,

    /// <summary>It wants the person's attention.</summary>
    NeedsAttention,
}

/// <summary>What to do after <see cref="TrayItem.ActivateAsync"/>.</summary>
public enum TrayActivation
{
    /// <summary>The program took the click.</summary>
    Activated,

    /// <summary>
    /// The item is a menu, or did not take the click (Steam has no
    /// Activate): open its menu instead.
    /// </summary>
    ShowMenu,
}

/// <summary>One size of an item's icon: ARGB32 pixels, in network byte order, rows top to bottom.</summary>
/// <param name="Width">In pixels.</param>
/// <param name="Height">In pixels.</param>
/// <param name="Pixels">Width × height × 4 bytes.</param>
public sealed record TrayPixmap(int Width, int Height, byte[] Pixels);

/// <summary>A program's item in the tray (an <c>org.kde.StatusNotifierItem</c>).</summary>
public sealed class TrayItem : IDisposable
{
    readonly TrayHost _host;
    readonly DBusConnection _connection;
    readonly StatusNotifierItem _proxy;
    readonly List<IDisposable> _subscriptions = [];
    ObjectPath _menu = "/";
    int _pending, _signals, _failures;
    bool _refreshing, _again, _disposed;

    internal TrayItem(TrayHost host, DBusConnection connection, string service, string busName, string objectPath)
    {
        _host = host;
        _connection = connection;
        Service = service;
        BusName = busName;
        ObjectPath = objectPath;
        _proxy = new StatusNotifierItem(connection, busName, objectPath);
    }

    /// <summary>As the watcher has it: a bus name, and an object path if it is not the usual one.</summary>
    public string Service { get; }

    /// <summary>The bus name of the item's program.</summary>
    public string BusName { get; }

    /// <summary>The item's object path.</summary>
    public string ObjectPath { get; }

    /// <summary>Whether its state is known.</summary>
    public TrayItemState State { get; private set; }

    /// <summary>Why it is <see cref="TrayItemState.NotResponding"/>, in English, for logs.</summary>
    public string? Problem { get; private set; }

    /// <summary>The program's name for it, which does not change.</summary>
    public string Id { get; private set; } = "";

    /// <summary>Its title, for people; may be empty.</summary>
    public string Title { get; private set; } = "";

    /// <summary>ApplicationStatus, Communications, SystemServices, or Hardware.</summary>
    public string Category { get; private set; } = "";

    /// <summary>What it says about itself.</summary>
    public TrayItemStatus Status { get; private set; } = TrayItemStatus.Active;

    /// <summary>A freedesktop icon name; may be empty.</summary>
    public string IconName { get; private set; } = "";

    /// <summary>Its icon as pixels, in the sizes it has; may be empty.</summary>
    public IReadOnlyList<TrayPixmap> IconPixmaps { get; private set; } = [];

    /// <summary>The tooltip's title.</summary>
    public string ToolTipTitle { get; private set; } = "";

    /// <summary>The tooltip's text (may hold simple markup).</summary>
    public string ToolTipText { get; private set; } = "";

    /// <summary>Whether a click should open the menu rather than activate.</summary>
    public bool ItemIsMenu { get; private set; }

    /// <summary>Whether it has a menu the tray shows (a <c>com.canonical.dbusmenu</c>).</summary>
    public bool HasMenu => _menu.ToString() is not ("/" or "");

    /// <summary>
    /// A name to show: the title, the tooltip's title (Electron's items have
    /// no title), the id, or the bus name.
    /// </summary>
    public string Name =>
        Title.Length > 0 ? Title : ToolTipTitle.Length > 0 ? ToolTipTitle : Id.Length > 0 ? Id : BusName;

    /// <summary>Its state or properties changed.</summary>
    public event EventHandler? Changed;

    internal int Signals => Volatile.Read(ref _signals);

    internal int Refreshes { get; private set; }

    internal void Start()
    {
        _ = WatchAsync();
        _ = RefreshAsync();
    }

    async Task WatchAsync()
    {
        var watched = await Calls.Run(async () =>
        {
            _subscriptions.Add(await _proxy.WatchNewTitleAsync(Signal, emitOnCapturedContext: false));
            _subscriptions.Add(await _proxy.WatchNewIconAsync(Signal, emitOnCapturedContext: false));
            _subscriptions.Add(await _proxy.WatchNewToolTipAsync(Signal, emitOnCapturedContext: false));
            _subscriptions.Add(await _proxy.WatchNewStatusAsync(_ => Signal(), emitOnCapturedContext: false));
            return true;
        }, _host.Options.CallTimeout);
        if (_disposed)
            DisposeSubscriptions();
        else if (!watched.Ok)
            _host.Report($"{Service}: cannot watch for changes: {watched.Problem}");
    }

    /// <summary>
    /// A change signal, on any thread. However many come, one refresh per
    /// <see cref="TrayOptions.Coalesce"/>.
    /// </summary>
    void Signal()
    {
        Interlocked.Increment(ref _signals);
        if (Interlocked.Exchange(ref _pending, 1) == 0)
            _host.Later(_host.Options.Coalesce, () =>
            {
                Volatile.Write(ref _pending, 0);
                _ = RefreshAsync();
            });
    }

    internal async Task RefreshAsync()
    {
        if (_disposed)
            return;
        if (_refreshing)
        {
            _again = true;
            return;
        }
        _refreshing = true;
        Refreshes++;
        var read = await Calls.Run(GetAllAsync, _host.Options.PropertiesTimeout);
        _refreshing = false;
        if (_disposed)
            return;
        if (read.Ok)
        {
            _failures = 0;
            try
            {
                Apply(read.Value!);
            }
            catch (Exception e)
            {
                State = TrayItemState.NotResponding;
                Problem = $"{e.GetType().Name}: {e.Message}";
                _host.Report($"{Service}: properties could not be read: {Problem}");
            }
        }
        else
        {
            var wait = TimeSpan.FromTicks(Math.Min(_host.Options.LongestRetry.Ticks,
                _host.Options.FirstRetry.Ticks * (1L << Math.Min(_failures, 20))));
            _failures++;
            State = TrayItemState.NotResponding;
            Problem = read.Problem;
            _host.Report($"{Service}: properties: {read.Problem}; asking again in {wait.TotalSeconds:F0} s");
            _host.Later(wait, () => _ = RefreshAsync());
        }
        try
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception e)
        {
            _host.Report($"{Service}: a Changed handler failed: {e}");
        }
        if (_again)
        {
            _again = false;
            Signal();
        }
    }

    /// <summary>
    /// Properties.GetAll, read here rather than by the generated proxy,
    /// which stops at the first property it does not know (Electron sends
    /// WindowId and overlay icons; Steam, Ayatana's own).
    /// </summary>
    Task<Dictionary<string, VariantValue>> GetAllAsync()
    {
        MessageBuffer message;
        using (var writer = _connection.GetMessageWriter())
        {
            writer.WriteMethodCallHeader(BusName, ObjectPath, "org.freedesktop.DBus.Properties", "GetAll", "s");
            writer.WriteString("org.kde.StatusNotifierItem");
            message = writer.CreateMessage();
        }
        return _connection.CallMethodAsync(message, static (Message m, object? _) =>
            m.GetBodyReader().ReadDictionaryOfStringToVariantValue(), null);
    }

    /// <summary>
    /// The properties the tray uses. Each is read on its own: one missing
    /// or of the wrong type is its default, and the rest still count.
    /// </summary>
    void Apply(Dictionary<string, VariantValue> p)
    {
        VariantValue? Get(string key) => p.TryGetValue(key, out var v) ? Unwrap(v) : default(VariantValue?);
        string Text(string key) => Get(key) is { Type: VariantValueType.String } v ? v.GetString() : "";

        var first = State != TrayItemState.Ready;
        State = TrayItemState.Ready;
        Problem = null;
        Id = Text("Id");
        Title = Text("Title");
        Category = Text("Category");
        Status = Text("Status") switch
        {
            "Passive" => TrayItemStatus.Passive,
            "NeedsAttention" => TrayItemStatus.NeedsAttention,
            _ => TrayItemStatus.Active,
        };
        IconName = Text("IconName");
        IconPixmaps = Get("IconPixmap") is { Type: VariantValueType.Array } pixmaps ? Pixmaps(pixmaps) : [];
        var tip = Get("ToolTip");
        ToolTipTitle = tip is { Type: VariantValueType.Struct, Count: 4 } t && t.GetItem(2) is { Type: VariantValueType.String } tt ? tt.GetString() : "";
        ToolTipText = tip is { Type: VariantValueType.Struct, Count: 4 } u && u.GetItem(3) is { Type: VariantValueType.String } ut ? ut.GetString() : "";
        ItemIsMenu = Get("ItemIsMenu") is { Type: VariantValueType.Bool } menu && menu.GetBool();
        _menu = Get("Menu") switch
        {
            { Type: VariantValueType.ObjectPath } path => path.GetObjectPath(),
            // Some programs send the path as a string.
            { Type: VariantValueType.String } text when text.GetString().StartsWith('/') => new ObjectPath(text.GetString()),
            _ => "/",
        };
        if (first)
            _host.Report($"{Service}: '{Name}', {Status}, icon '{IconName}' and {IconPixmaps.Count} pixmaps, {(HasMenu ? $"menu {_menu}" : "no menu")}");
    }

    static VariantValue Unwrap(VariantValue value) =>
        value.Type == VariantValueType.Variant ? value.GetVariantValue() : value;

    static TrayPixmap[] Pixmaps(VariantValue pixmaps)
    {
        var all = new List<TrayPixmap>();
        for (var i = 0; i < pixmaps.Count; i++)
        {
            if (pixmaps.GetItem(i) is not { Type: VariantValueType.Struct, Count: 3 } p
                || p.GetItem(0) is not { Type: VariantValueType.Int32 } w
                || p.GetItem(1) is not { Type: VariantValueType.Int32 } h
                || p.GetItem(2) is not { Type: VariantValueType.Array, ItemType: VariantValueType.Byte } bytes)
                continue;
            int width = w.GetInt32(), height = h.GetInt32();
            if (width is > 0 and <= 1024 && height is > 0 and <= 1024 && bytes.Count == width * height * 4)
                all.Add(new TrayPixmap(width, height, bytes.GetArray<byte>()));
        }
        return [.. all];
    }

    /// <summary>
    /// A left click. If the item is a menu, or the program does not take
    /// the click, the answer is to open its menu.
    /// </summary>
    public async Task<TrayActivation> ActivateAsync(int x = 0, int y = 0)
    {
        if (ItemIsMenu)
            return TrayActivation.ShowMenu;
        var call = await Calls.Run(() => _proxy.ActivateAsync(x, y), _host.Options.CallTimeout);
        if (call.Ok)
            return TrayActivation.Activated;
        _host.Report($"{Service}: Activate: {call.Problem}; the menu instead");
        return TrayActivation.ShowMenu;
    }

    /// <summary>A middle click. False if the program did not take it.</summary>
    public Task<bool> SecondaryActivateAsync(int x = 0, int y = 0) =>
        CallAsync("SecondaryActivate", () => _proxy.SecondaryActivateAsync(x, y));

    /// <summary>The wheel over the item.</summary>
    /// <param name="delta">Steps, as the program reads them.</param>
    /// <param name="horizontal">Sideways rather than up and down.</param>
    public Task<bool> ScrollAsync(int delta, bool horizontal = false) =>
        CallAsync("Scroll", () => _proxy.ScrollAsync(delta, horizontal ? "horizontal" : "vertical"));

    async Task<bool> CallAsync(string what, Func<Task> call)
    {
        var result = await Calls.Run(call, _host.Options.CallTimeout);
        if (!result.Ok)
            _host.Report($"{Service}: {what}: {result.Problem}");
        return result.Ok;
    }

    /// <summary>
    /// Its menu, within <see cref="TrayOptions.MenuTimeout"/>. Never throws:
    /// a menu that does not come is <see cref="TrayMenuState.NotResponding"/>,
    /// one that cannot be read <see cref="TrayMenuState.Broken"/>. An item
    /// without a menu the tray can show is asked to show its own
    /// (<see cref="TrayMenuState.ShownByItem"/>).
    /// </summary>
    public async Task<TrayMenu> GetMenuAsync(int x = 0, int y = 0)
    {
        var options = _host.Options;
        if (!HasMenu)
        {
            var asked = await Calls.Run(() => _proxy.ContextMenuAsync(x, y), options.CallTimeout);
            if (!asked.Ok)
                _host.Report($"{Service}: ContextMenu: {asked.Problem}");
            return TrayMenu.Without(asked.Ok ? TrayMenuState.ShownByItem : TrayMenuState.NotResponding, asked.Problem);
        }
        var took = Stopwatch.StartNew();
        var proxy = new dbusmenu(_connection, BusName, _menu);
        // Programs such as fcitx5 build the menu here: they answer that it
        // needs an update and send LayoutUpdated when it is built. Until
        // then, GetLayout gives the old menu.
        var updated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var watching = await Calls.Run(async () => await proxy.WatchLayoutUpdatedAsync(_ => updated.TrySetResult(), emitOnCapturedContext: false),
            options.AboutToShowTimeout);
        try
        {
            var about = await Calls.Run(() => proxy.AboutToShowAsync(0), options.AboutToShowTimeout);
            if (about is { Ok: true, Value: true } && watching.Ok)
            {
                var wait = options.AboutToShowTimeout - took.Elapsed;
                if (wait > TimeSpan.Zero)
                    await Task.WhenAny(updated.Task, Task.Delay(wait));
            }
        }
        finally
        {
            watching.Value?.Dispose();
        }
        var left = options.MenuTimeout - took.Elapsed;
        var layout = await Calls.Run(() => proxy.GetLayoutAsync(0, -1, []), left > TimeSpan.Zero ? left : TimeSpan.FromMilliseconds(1));
        TrayMenu menu;
        if (!layout.Ok)
            menu = TrayMenu.Without(layout.Outcome == CallOutcome.TimedOut ? TrayMenuState.NotResponding : TrayMenuState.Broken, layout.Problem);
        else
        {
            try
            {
                menu = new TrayMenu(this, proxy, TrayMenu.Read(layout.Value.Layout.Item3));
            }
            catch (Exception e)
            {
                menu = TrayMenu.Without(TrayMenuState.Broken, $"{e.GetType().Name}: {e.Message}");
            }
        }
        _host.Report(menu.State == TrayMenuState.Ready
            ? $"{Service}: menu with {menu.Entries.Count} entries in {took.ElapsedMilliseconds} ms"
            : $"{Service}: menu {menu.State} after {took.ElapsedMilliseconds} ms: {menu.Problem}");
        return menu;
    }

    internal Task<bool> MenuEventAsync(dbusmenu proxy, int id, string eventId) =>
        CallAsync($"menu Event({id}, {eventId})",
            () => proxy.EventAsync(id, eventId, VariantValue.Int32(0), unchecked((uint)Environment.TickCount)));

    void DisposeSubscriptions()
    {
        foreach (var subscription in _subscriptions)
            subscription.Dispose();
        _subscriptions.Clear();
    }

    /// <summary>Stops watching the item (the host does this when it goes).</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        DisposeSubscriptions();
        _host.Report($"{Service}: {Signals} change signals made {Refreshes} refreshes");
    }
}
