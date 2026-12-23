// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Reika.Services.Notifications.Handlers;
using Tmds.DBus.Protocol;

namespace Reika.Services.Notifications;

/// <summary>
/// The notification server (<c>org.freedesktop.Notifications</c>, the
/// Desktop Notifications Specification 1.2) on one bus. It takes the name
/// when nobody has it, and again when its owner leaves; while another
/// program has it, notifications go there.
/// </summary>
/// <remarks>
/// The server keeps only which notifications are open. Showing them,
/// their time limits, and the history are its owner's: it calls
/// <see cref="Close"/> when one goes away, and <see cref="Invoke"/> for a
/// button. Events are raised on the context given to the constructor,
/// normally the UI thread's; call the server there too.
/// </remarks>
public sealed class NotificationServer : IAsyncDisposable
{
    /// <summary>The bus name of the notification server.</summary>
    public const string BusName = "org.freedesktop.Notifications";
    internal const string Path = "/org/freedesktop/Notifications";

    static readonly string[] s_capabilities = ["actions", "body", "body-markup", "icon-static", "persistence", "x-canonical-private-synchronous"];

    readonly SynchronizationContext _context;
    readonly SerialContext? _ownContext;
    readonly TimeSpan _callTimeout;
    // The open notifications, and the tags that replace each other; read
    // and changed on the connection's threads and on the context.
    readonly Dictionary<uint, Notification> _open = [];
    readonly Dictionary<string, uint> _tags = new(StringComparer.Ordinal);
    readonly object _lock = new();
    uint _lastId;
    DBusConnection? _connection;
    Handler? _handler;
    IDisposable? _subscription;
    bool _started, _taking, _disposed;

    /// <summary>A server on the bus at this address.</summary>
    /// <param name="busAddress">A D-Bus address (<see cref="Tray.TrayHost.SessionBusAddress"/>).</param>
    /// <param name="context">Where events are raised: the UI thread's context. Without one, a thread of its own.</param>
    /// <param name="callTimeout">The limit for the server's own calls to the bus (2 s).</param>
    /// <param name="version">The version <c>GetServerInformation</c> reports.</param>
    public NotificationServer(string busAddress, SynchronizationContext? context = null, TimeSpan? callTimeout = null, string version = "1")
    {
        BusAddress = busAddress;
        Version = version;
        _callTimeout = callTimeout ?? TimeSpan.FromSeconds(2);
        if (context is null)
        {
            _ownContext = new SerialContext("notification server", e => Report($"unexpected failure: {e}"));
            context = _ownContext;
        }
        _context = context;
    }

    /// <summary>The bus this server is on.</summary>
    public string BusAddress { get; }

    /// <summary>The version it reports.</summary>
    public string Version { get; }

    /// <summary>Whether this server has the name, so notifications come here.</summary>
    public bool OwnsName { get; private set; }

    /// <summary><see cref="OwnsName"/> changed.</summary>
    public event EventHandler? OwnerChanged;

    /// <summary>A notification came, or replaced one.</summary>
    public event EventHandler<NotificationEventArgs>? Notified;

    /// <summary>Its program closed a notification: it should go from the screen.</summary>
    public event EventHandler<uint>? Withdrawn;

    /// <summary>What happened, in English, for logs.</summary>
    public event EventHandler<string>? Diagnostic;

    /// <summary>The notifications that are open, by number.</summary>
    public IReadOnlyCollection<uint> Open
    {
        get
        {
            lock (_lock)
                return [.. _open.Keys];
        }
    }

    /// <summary>
    /// Connects, and takes the name if nobody has it. False when the bus
    /// cannot be reached (see <see cref="Diagnostic"/>).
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
        var connected = await Calls.Run(async () => await connection.ConnectAsync(), _callTimeout);
        if (!connected.Ok || _disposed)
        {
            Report($"cannot reach the bus: {connected.Problem}");
            connection.Dispose();
            return false;
        }
        _connection = connection;
        _handler = new Handler(connection, this);
        connection.AddMethodHandler(_handler);
        var watching = await Calls.Run(async () => _subscription = await connection.AddMatchAsync(
            new MatchRule
            {
                Type = MessageType.Signal,
                Sender = "org.freedesktop.DBus",
                Interface = "org.freedesktop.DBus",
                Member = "NameOwnerChanged",
                Arg0 = BusName,
            },
            static (Message m, object? _) =>
            {
                var reader = m.GetBodyReader();
                return (Name: reader.ReadString(), Old: reader.ReadString(), New: reader.ReadString());
            },
            n =>
            {
                if (n.HasValue && n.Value.New.Length == 0)
                    Post(TakeNameAsync);
            },
            emitOnCapturedContext: false, ObserverFlags.None, null), _callTimeout);
        if (!watching.Ok)
        {
            Report($"cannot watch the bus: {watching.Problem}");
            return false;
        }
        await TakeNameAsync();
        return true;
    }

    async Task TakeNameAsync()
    {
        if (_taking || _disposed || OwnsName || _connection is not { } connection)
            return;
        _taking = true;
        try
        {
            var taken = await Calls.Run(() => TryTakeNameAsync(connection), _callTimeout);
            if (_disposed)
                return;
            if (taken is { Ok: true, Value: true })
            {
                OwnsName = true;
                Report("the server: this one");
                OwnerChanged?.Invoke(this, EventArgs.Empty);
            }
            else
                Report(taken.Ok ? "the server: another program" : $"the server: unknown ({taken.Problem})");
        }
        finally
        {
            _taking = false;
        }
    }

    /// <summary>RequestName without queueing or replacing, asked directly (see the tray host).</summary>
    static Task<bool> TryTakeNameAsync(DBusConnection connection)
    {
        const uint DoNotQueue = 4, PrimaryOwner = 1, AlreadyOwner = 4;
        MessageBuffer message;
        using (var writer = connection.GetMessageWriter())
        {
            writer.WriteMethodCallHeader("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "RequestName", "su");
            writer.WriteString(BusName);
            writer.WriteUInt32(DoNotQueue);
            message = writer.CreateMessage();
        }
        return connection.CallMethodAsync(message, static (Message m, object? _) =>
            m.GetBodyReader().ReadUInt32() is PrimaryOwner or AlreadyOwner, null);
    }

    /// <summary>
    /// A notification went away: its time ran out, or the user dismissed
    /// it. Its program hears why. Nothing happens for one that is not open.
    /// </summary>
    public void Close(uint id, NotificationCloseReason reason)
    {
        if (Forget(id) && _connection is { } connection)
            connection.EmitNotificationClosed(Path, id, (uint)reason);
    }

    /// <summary>
    /// Shows a notification of the program that hosts the server, as if a
    /// program had sent it. What the user chooses arrives at
    /// <see cref="OwnInvoked"/>.
    /// </summary>
    /// <param name="notification">What it says; its ID, sender, and time are set here.</param>
    /// <returns>Its ID, for <see cref="Withdraw"/>.</returns>
    public uint Show(Notification notification)
    {
        uint id;
        lock (_lock)
        {
            id = ++_lastId;
            if (id == 0)
                id = ++_lastId;
            notification = notification with { Id = id, Sender = "", Received = DateTime.UtcNow };
            _open[id] = notification;
        }
        Post(() => Notified?.Invoke(this, new NotificationEventArgs(notification, false)));
        return id;
    }

    /// <summary>Takes one of <see cref="Show"/>'s away, also from the history.</summary>
    /// <param name="id">What <see cref="Show"/> returned.</param>
    public void Withdraw(uint id)
    {
        Forget(id);
        Post(() => Withdrawn?.Invoke(this, id));
    }

    /// <summary>The user chose a button of one that <see cref="Show"/> showed: its ID, and the button's key.</summary>
    public event Action<uint, string>? OwnInvoked;

    /// <summary>
    /// The user chose a button (<c>default</c> for the notification
    /// itself). Unless it is resident, it then closes as dismissed.
    /// </summary>
    /// <returns>Whether it is still open.</returns>
    public bool Invoke(uint id, string key)
    {
        Notification? open;
        lock (_lock)
            _open.TryGetValue(id, out open);
        if (open is null || _connection is not { } connection)
            return false;
        if (open.Sender.Length == 0)
            OwnInvoked?.Invoke(id, key);
        else
            connection.EmitActionInvoked(Path, id, key);
        if (open.Resident)
            return true;
        Close(id, NotificationCloseReason.Dismissed);
        return false;
    }

    bool Forget(uint id)
    {
        lock (_lock)
        {
            if (!_open.Remove(id))
                return false;
            foreach (var (tag, tagged) in _tags.ToList())
            {
                if (tagged == id)
                    _tags.Remove(tag);
            }
            return true;
        }
    }

    /// <summary>On the connection's thread: numbers it, keeps it open, and tells the owner.</summary>
    uint Notify(string sender, string appName, uint replacesId, string appIcon, string summary, string body,
        string[] actions, Dictionary<string, VariantValue> hints, int expireTimeout)
    {
        var tag = NotificationHints.Synchronous(hints);
        uint id;
        bool replaces;
        lock (_lock)
        {
            if (replacesId == 0 && tag.Length > 0 && _tags.TryGetValue(tag, out var tagged))
                replacesId = tagged;
            replaces = replacesId != 0 && _open.ContainsKey(replacesId);
            // The specification returns replaces_id, also for one that is
            // gone, as long as this server gave it out.
            if (replacesId != 0 && replacesId <= _lastId)
                id = replacesId;
            else
            {
                id = ++_lastId;
                if (id == 0)
                    id = ++_lastId;
            }
            var notification = NotificationHints.Read(id, sender, appName, appIcon, summary, body, actions, hints, expireTimeout, DateTime.UtcNow);
            _open[id] = notification;
            if (tag.Length > 0)
                _tags[tag] = id;
            Post(() =>
            {
                lock (_lock)
                {
                    // Closed again before it got here.
                    if (!_open.TryGetValue(id, out var current) || current != notification)
                        return;
                }
                Notified?.Invoke(this, new NotificationEventArgs(notification, replaces));
            });
        }
        return id;
    }

    /// <summary>On the connection's thread: its program closed it.</summary>
    void CloseFromProgram(uint id)
    {
        if (!Forget(id))
            return;
        _connection?.EmitNotificationClosed(Path, id, (uint)NotificationCloseReason.Closed);
        Post(() => Withdrawn?.Invoke(this, id));
    }

    void Report(string what) => Diagnostic?.Invoke(this, what);

    void Post(Action work) => _context.Post(static state => ((Action)state!)(), work);

    void Post(Func<Task> work) => _context.Post(async state =>
    {
        try
        {
            await ((Func<Task>)state!)();
        }
        catch (Exception e)
        {
            Diagnostic?.Invoke(this, $"unexpected failure: {e}");
        }
    }, work);

    /// <summary>For tests: runs a function on the server's context.</summary>
    internal Task<T> OnContextAsync<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() => done.SetResult(work()));
        return done.Task;
    }

    /// <summary>Leaves the bus; the name goes with the connection.</summary>
    public ValueTask DisposeAsync()
    {
        if (_disposed)
            return default;
        _disposed = true;
        _subscription?.Dispose();
        _connection?.Dispose();
        _ownContext?.Dispose();
        return default;
    }

    /// <summary>The D-Bus object, on the connection's threads.</summary>
    sealed class Handler(DBusConnection connection, NotificationServer server)
        : DBusHandler(connection, NotificationServer.Path, false, handleOnCapturedContext: false), INotificationsHandler
    {
        readonly AsyncLocal<string?> _sender = new();

        protected override ValueTask InvokeAsync(DBusMethod method, MethodContext context)
        {
            _sender.Value = context.Request.SenderAsString;
            return base.InvokeAsync(method, context);
        }

        public ValueTask<string[]> GetCapabilitiesAsync() => new(s_capabilities);

        public ValueTask<uint> NotifyAsync(string appName, uint replacesId, string appIcon, string summary, string body,
            string[] actions, Dictionary<string, VariantValue> hints, int expireTimeout) =>
            new(server.Notify(_sender.Value ?? "", appName, replacesId, appIcon, summary, body, actions, hints, expireTimeout));

        public ValueTask CloseNotificationAsync(uint id)
        {
            server.CloseFromProgram(id);
            return default;
        }

        public ValueTask<(string Name, string Vendor, string Version, string SpecVersion)> GetServerInformationAsync() =>
            new(("Reika", "ReikaDE", server.Version, "1.2"));
    }
}
