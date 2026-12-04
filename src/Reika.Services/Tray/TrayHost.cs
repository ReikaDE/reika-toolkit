// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Reika.Services.Tray.Proxies;
using Tmds.DBus.Protocol;

namespace Reika.Services.Tray;

/// <summary>
/// A StatusNotifierItem host: the items programs put in the tray, on one
/// bus. It is the watcher when no other program is, and follows the other
/// watcher otherwise.
/// </summary>
/// <remarks>
/// Nothing here blocks: every D-Bus call has a time limit, and an item or
/// menu that does not answer, or answers garbage, is a state of the item
/// (<see cref="TrayItemState.NotResponding"/>,
/// <see cref="TrayMenuState.Broken"/>), never an exception. Items appear at
/// once (<see cref="TrayItemState.Loading"/>) and fill in later. Events are
/// raised on the context given to the constructor, normally the UI thread's;
/// call the host and its items there too.
/// </remarks>
public sealed class TrayHost : IAsyncDisposable
{
    internal const string WatcherName = "org.kde.StatusNotifierWatcher";
    internal const string WatcherPath = "/StatusNotifierWatcher";
    const string DefaultItemPath = "/StatusNotifierItem";
    static int s_hosts;

    readonly Dictionary<string, TrayItem> _items = new(StringComparer.Ordinal);
    readonly List<IDisposable> _subscriptions = [];
    readonly SynchronizationContext _context;
    readonly SerialContext? _ownContext;
    DBusConnection? _connection;
    StatusNotifierWatcher? _watcher;
    OwnWatcher? _own;
    string _hostName = "";
    bool _started, _taking, _disposed;

    /// <summary>A host on the bus at this address (see <see cref="SessionBusAddress"/>).</summary>
    /// <param name="busAddress">A D-Bus address.</param>
    /// <param name="options">Time limits; the defaults otherwise.</param>
    /// <param name="context">
    /// Where events are raised and the host's work runs: the UI thread's
    /// context. Without one, the host runs on a thread of its own.
    /// </param>
    public TrayHost(string busAddress, TrayOptions? options = null, SynchronizationContext? context = null)
    {
        BusAddress = busAddress;
        Options = options ?? new TrayOptions();
        if (context is null)
        {
            _ownContext = new SerialContext("tray host", e => Report($"unexpected failure: {e}"));
            context = _ownContext;
        }
        _context = context;
    }

    /// <summary>The session bus's address, or null without one.</summary>
    public static string? SessionBusAddress => DBusAddress.Session;

    /// <summary>The bus this host is on.</summary>
    public string BusAddress { get; }

    /// <summary>The host's time limits.</summary>
    public TrayOptions Options { get; }

    /// <summary>Whether this host is the bus's StatusNotifierWatcher.</summary>
    public bool OwnsWatcher => _own is not null;

    /// <summary>The items, in no particular order.</summary>
    public IReadOnlyCollection<TrayItem> Items => _items.Values;

    /// <summary>An item came. It is still <see cref="TrayItemState.Loading"/>.</summary>
    public event EventHandler<TrayItem>? ItemAdded;

    /// <summary>An item went: it unregistered, or its program left the bus.</summary>
    public event EventHandler<TrayItem>? ItemRemoved;

    /// <summary>This host became the watcher, or stopped being it.</summary>
    public event EventHandler? WatcherChanged;

    /// <summary>What happened, in English, for logs: items that do not answer, and the like.</summary>
    public event EventHandler<string>? Diagnostic;

    /// <summary>
    /// Connects, becomes or follows the watcher, and lists the items there
    /// are. False when the bus cannot be reached (see <see cref="Diagnostic"/>).
    /// </summary>
    public Task<bool> StartAsync()
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(async () => done.SetResult(await StartHereAsync()));
        return done.Task;
    }

    async Task<bool> StartHereAsync()
    {
        if (_started || _disposed)
            return _connection is not null;
        _started = true;
        var connection = new DBusConnection(BusAddress);
        var connected = await Calls.Run(async () => await connection.ConnectAsync(), Options.CallTimeout);
        if (!connected.Ok || _disposed)
        {
            Report($"cannot reach the bus: {connected.Problem}");
            connection.Dispose();
            return false;
        }
        _connection = connection;
        Report($"connected as {connection.UniqueName}");

        var watching = await Calls.Run(async () =>
        {
            _subscriptions.Add(await connection.AddMatchAsync(
                new MatchRule
                {
                    Type = MessageType.Signal,
                    Sender = "org.freedesktop.DBus",
                    Interface = "org.freedesktop.DBus",
                    Member = "NameOwnerChanged",
                },
                static (Message m, object? _) =>
                {
                    var reader = m.GetBodyReader();
                    return (Name: reader.ReadString(), Old: reader.ReadString(), New: reader.ReadString());
                },
                n =>
                {
                    if (n.HasValue)
                        Post(() => NameOwnerChanged(n.Value.Name, n.Value.Old, n.Value.New));
                },
                emitOnCapturedContext: false, ObserverFlags.None, null));
            _watcher = new StatusNotifierWatcher(connection, WatcherName, WatcherPath);
            _subscriptions.Add(await _watcher.WatchStatusNotifierItemRegisteredAsync(
                service => Post(() => Add(service)), emitOnCapturedContext: false));
            _subscriptions.Add(await _watcher.WatchStatusNotifierItemUnregisteredAsync(
                service => Post(() => Remove(service, "it unregistered")), emitOnCapturedContext: false));
            _hostName = $"org.kde.StatusNotifierHost-{Environment.ProcessId}-{Interlocked.Increment(ref s_hosts)}";
            await connection.RequestNameAsync(_hostName, RequestNameOptions.None);
            return true;
        }, Options.CallTimeout);
        if (!watching.Ok)
        {
            Report($"cannot watch the bus: {watching.Problem}");
            return false;
        }
        await TakeOrFollowWatcherAsync();
        return true;
    }

    /// <summary>Becomes the watcher if nobody is; otherwise registers with the watcher and lists its items.</summary>
    async Task TakeOrFollowWatcherAsync()
    {
        if (_taking || _disposed || _connection is not { } connection || _watcher is not { } watcher)
            return;
        _taking = true;
        try
        {
            var own = new OwnWatcher(connection, this);
            connection.AddMethodHandler(own);
            var taken = await Calls.Run(() => TryTakeNameAsync(connection, WatcherName), Options.CallTimeout);
            if (_disposed)
                return;
            if (taken is { Ok: true, Value: true })
            {
                _own = own;
                own.Remember(_items.Keys);
                Report("the watcher: this host");
                WatcherChanged?.Invoke(this, EventArgs.Empty);
                return;
            }
            connection.RemoveMethodHandler(WatcherPath);
            Report(taken.Ok ? "the watcher: another program" : $"the watcher: unknown ({taken.Problem})");
            await FollowAsync(watcher);
        }
        finally
        {
            _taking = false;
        }
    }

    /// <summary>
    /// RequestName without queueing or replacing: true if this connection
    /// has the name now. Called directly, because the connection's own
    /// helper refuses to ask a second time for a name it once asked for.
    /// </summary>
    static Task<bool> TryTakeNameAsync(DBusConnection connection, string name)
    {
        const uint DoNotQueue = 4, PrimaryOwner = 1, AlreadyOwner = 4;
        MessageBuffer message;
        using (var writer = connection.GetMessageWriter())
        {
            writer.WriteMethodCallHeader("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "RequestName", "su");
            writer.WriteString(name);
            writer.WriteUInt32(DoNotQueue);
            message = writer.CreateMessage();
        }
        return connection.CallMethodAsync(message, static (Message m, object? _) =>
            m.GetBodyReader().ReadUInt32() is PrimaryOwner or AlreadyOwner, null);
    }

    async Task FollowAsync(StatusNotifierWatcher watcher)
    {
        var registered = await Calls.Run(() => watcher.RegisterStatusNotifierHostAsync(_hostName), Options.CallTimeout);
        if (!registered.Ok)
            Report($"the watcher did not take this host: {registered.Problem}");
        var listed = await Calls.Run(() => watcher.GetRegisteredStatusNotifierItemsAsync(), Options.CallTimeout);
        if (!listed.Ok)
        {
            Report($"the watcher did not list its items: {listed.Problem}");
            return;
        }
        foreach (var service in listed.Value ?? [])
            Add(service);
    }

    void NameOwnerChanged(string name, string oldOwner, string newOwner)
    {
        if (_disposed)
            return;
        if (newOwner.Length == 0)
        {
            foreach (var item in _items.Values.Where(i => i.BusName == name).ToList())
                Remove(item.Service, "its program left the bus");
            _own?.ForgetOwner(name);
            if (name == WatcherName && _own is null)
            {
                Report("the watcher left");
                _ = TakeOrFollowWatcherAsync();
            }
        }
        else if (name == WatcherName && oldOwner.Length == 0 && _own is null && _watcher is { } watcher
            && newOwner != _connection?.UniqueName)
        {
            Report("a new watcher");
            _ = FollowAsync(watcher);
        }
    }

    /// <summary>From this host's own watcher, on any thread.</summary>
    internal void Registered(string service) => Post(() => Add(service));

    void Add(string service)
    {
        if (_disposed || _connection is not { } connection || _items.ContainsKey(service))
            return;
        if (!TryParse(service, out var busName, out var path))
        {
            Report($"ignored {service}: not a bus name with an optional object path");
            return;
        }
        var item = new TrayItem(this, connection, service, busName, path);
        _items[service] = item;
        Report($"+ {service}");
        ItemAdded?.Invoke(this, item);
        item.Start();
    }

    void Remove(string service, string why)
    {
        if (!_items.Remove(service, out var item))
            return;
        item.Dispose();
        _own?.Forget(service);
        Report($"- {service} ({why})");
        ItemRemoved?.Invoke(this, item);
    }

    /// <summary>
    /// A service string: a bus name, then an object path if it is not the
    /// usual one (Steam: <c>:1.42/org/ayatana/NotificationItem/steam</c>).
    /// </summary>
    internal static bool TryParse(string service, out string busName, out string path)
    {
        var slash = service.IndexOf('/', StringComparison.Ordinal);
        busName = slash < 0 ? service : service[..slash];
        path = slash < 0 ? DefaultItemPath : service[slash..];
        return IsBusName(busName) && IsObjectPath(path) && (slash < 0 || path != "/");
    }

    static bool IsBusName(string name)
    {
        if (name.Length is 0 or > 255)
            return false;
        var unique = name[0] == ':';
        var parts = (unique ? name[1..] : name).Split('.');
        return parts.Length >= 2 && parts.All(p => p.Length > 0
            && (unique || !char.IsAsciiDigit(p[0]))
            && p.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'));
    }

    static bool IsObjectPath(string path) =>
        path == "/" || (path.Length > 1 && path[0] == '/' && path[^1] != '/'
            && path[1..].Split('/').All(p => p.Length > 0 && p.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')));

    internal void Report(string what) => Diagnostic?.Invoke(this, what);

    internal void Post(Action work) => _context.Post(static state => ((Action)state!)(), work);

    internal void Post(Func<Task> work) => _context.Post(async state =>
    {
        // The work catches its own failures; this is the last guard.
        try
        {
            await ((Func<Task>)state!)();
        }
        catch (Exception e)
        {
            Diagnostic?.Invoke(this, $"unexpected failure: {e}");
        }
    }, work);

    /// <summary>Runs work on the host's context after a while.</summary>
    internal void Later(TimeSpan after, Action work) =>
        _ = Task.Delay(after).ContinueWith(_ => Post(work), TaskScheduler.Default);

    /// <summary>For tests: runs a function on the host's context.</summary>
    internal Task<T> OnContextAsync<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() => done.SetResult(work()));
        return done.Task;
    }

    /// <summary>Leaves the bus: the items, the watcher name, and the connection.</summary>
    public ValueTask DisposeAsync()
    {
        if (_disposed)
            return default;
        _disposed = true;
        foreach (var item in _items.Values)
            item.Dispose();
        _items.Clear();
        foreach (var subscription in _subscriptions)
            subscription.Dispose();
        _connection?.Dispose();
        _ownContext?.Dispose();
        return default;
    }
}
