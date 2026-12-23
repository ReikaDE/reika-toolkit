// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Tmds.DBus.Protocol;

namespace Reika.Services.Time;

/// <summary>The computer's time settings, at one moment.</summary>
/// <param name="Zone">The time zone's ID, such as <c>Asia/Tokyo</c>; empty if not known.</param>
/// <param name="NetworkTime">The clock is set from the network.</param>
/// <param name="CanNetworkTime">There is a service for that.</param>
/// <param name="Synchronized">The clock has been set from it.</param>
public sealed record TimeState(string Zone, bool NetworkTime, bool CanNetworkTime, bool Synchronized)
{
    /// <summary>Nothing known.</summary>
    public static TimeState None { get; } = new("", false, false, false);
}

/// <summary>How changing a time setting ended.</summary>
public enum TimeResult
{
    /// <summary>Done.</summary>
    Done,
    /// <summary>The administrator's password was not given.</summary>
    NotAllowed,
    /// <summary>Anything else; the log says more.</summary>
    Failed,
}

/// <summary>
/// The time zone and network time, through systemd's <c>timedated</c> on the
/// system bus. Changing them asks for an administrator's password, with the
/// polkit agent. <b>While it runs, <see cref="TimeZoneInfo.Local"/> follows
/// the computer's time zone,</b> which .NET otherwise reads only once.
/// Events are raised on the context given to the constructor.
/// </summary>
public sealed class TimeService : IAsyncDisposable
{
    const string Name = "org.freedesktop.timedate1", ObjectPath = "/org/freedesktop/timedate1";
    const string PropertiesInterface = "org.freedesktop.DBus.Properties";

    // As long as somebody may take to type a password.
    static readonly TimeSpan s_typing = TimeSpan.FromMinutes(5);

    readonly string? _address;
    readonly SynchronizationContext _context;
    readonly SerialContext? _ownContext;
    readonly TimeSpan _callTimeout;
    DBusConnection? _connection;
    IDisposable? _subscription;
    bool _disposed;

    /// <summary>A service; it starts with <see cref="StartAsync"/>.</summary>
    /// <param name="busAddress">The system bus; null for the machine's.</param>
    /// <param name="context">Where events are raised: the UI thread's context. Without one, a thread of its own.</param>
    /// <param name="callTimeout">How long a call may take that needs no password; 5 s by default.</param>
    public TimeService(string? busAddress = null, SynchronizationContext? context = null, TimeSpan? callTimeout = null)
    {
        _address = busAddress;
        _callTimeout = callTimeout ?? TimeSpan.FromSeconds(5);
        if (context is null)
        {
            _ownContext = new SerialContext("time service", e => Report($"unexpected failure: {e}"));
            context = _ownContext;
        }
        _context = context;
    }

    /// <summary>The settings as last heard; read on the context.</summary>
    public TimeState State { get; private set; } = TimeState.None;

    /// <summary>Something changed. The time zone is in effect already.</summary>
    public event EventHandler? Changed;

    /// <summary>What happened, in English, for logs.</summary>
    public event EventHandler<string>? Diagnostic;

    /// <summary>Connects and reads the settings. False when that is not possible.</summary>
    public async Task<bool> StartAsync()
    {
        var connection = new DBusConnection(_address ?? DBusAddress.System ?? "unix:path=/run/dbus/system_bus_socket");
        var connected = await Calls.Run(async () => await connection.ConnectAsync(), _callTimeout).ConfigureAwait(false);
        if (!connected.Ok)
        {
            Report($"cannot reach the system bus: {connected.Problem}");
            connection.Dispose();
            return false;
        }
        _connection = connection;
        // timedated leaves the bus when it has nothing to do; its signals
        // come from whichever runs then.
        var watching = await Calls.Run(async () => _subscription = await connection.AddMatchAsync(
            new MatchRule { Type = MessageType.Signal, Sender = Name, Path = ObjectPath, Interface = PropertiesInterface, Member = "PropertiesChanged" },
            static (Message m, object? _) => true,
            n =>
            {
                if (n.HasValue)
                    _ = ReadAsync();
            },
            emitOnCapturedContext: false, ObserverFlags.None, null), _callTimeout).ConfigureAwait(false);
        if (!watching.Ok)
            Report($"cannot watch the time settings: {watching.Problem}");
        return await ReadAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Reads the settings again. Only <see cref="TimeState.Synchronized"/>
    /// needs it: the rest is followed.
    /// </summary>
    public async Task<bool> ReadAsync()
    {
        if (_connection is not { } connection || _disposed)
            return false;
        var read = await Calls.Run(() => connection.CallMethodAsync(Prepare(connection, PropertiesInterface, "GetAll", "s", static (ref MessageWriter w) => w.WriteString(Name)),
            static (Message m, object? _) => m.GetBodyReader().ReadDictionaryOfStringToVariantValue(), null), _callTimeout).ConfigureAwait(false);
        if (!read.Ok)
        {
            Report($"cannot read the time settings: {read.Problem}");
            return false;
        }
        var values = read.Value!;
        bool Flag(string key) => values.TryGetValue(key, out var v) && v.Type == VariantValueType.Bool && v.GetBool();
        var zone = values.TryGetValue("Timezone", out var name) && name.Type == VariantValueType.String ? name.GetString() : "";
        var state = new TimeState(zone, Flag("NTP"), Flag("CanNTP"), Flag("NTPSynchronized"));
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _context.Post(_ =>
        {
            if (!_disposed)
                Publish(state);
            done.SetResult();
        }, null);
        if (!_disposed)
            await done.Task.WaitAsync(_callTimeout).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        return true;
    }

    /// <summary>On the context.</summary>
    void Publish(TimeState state)
    {
        if (state == State)
            return;
        if (state.Zone != State.Zone)
            TimeZoneInfo.ClearCachedData();
        State = state;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The IDs of all time zones there are.</summary>
    public async Task<IReadOnlyList<string>> ListZonesAsync()
    {
        if (_connection is { } connection)
        {
            var list = await Calls.Run(() => connection.CallMethodAsync(Prepare(connection, Name, "ListTimezones", null, null),
                static (Message m, object? _) => m.GetBodyReader().ReadArrayOfString(), null), _callTimeout).ConfigureAwait(false);
            if (list is { Ok: true, Value.Length: > 0 })
                return list.Value;
            Report($"cannot list the time zones: {list.Problem}");
        }
        return [.. TimeZoneInfo.GetSystemTimeZones().Select(z => z.Id)];
    }

    /// <summary>Changes the computer's time zone; the user may be asked for a password.</summary>
    public Task<TimeResult> SetZoneAsync(string zone) => ChangeAsync("SetTimezone", "sb", (ref MessageWriter w) =>
    {
        w.WriteString(zone);
        w.WriteBool(true);
    });

    /// <summary>Turns network time on or off; the user may be asked for a password.</summary>
    public Task<TimeResult> SetNetworkTimeAsync(bool on) => ChangeAsync("SetNTP", "bb", (ref MessageWriter w) =>
    {
        w.WriteBool(on);
        w.WriteBool(true);
    });

    async Task<TimeResult> ChangeAsync(string member, string signature, Write write)
    {
        if (_connection is not { } connection || _disposed)
            return TimeResult.Failed;
        var set = await Calls.Run(async () =>
        {
            try
            {
                await connection.CallMethodAsync(Prepare(connection, Name, member, signature, write)).ConfigureAwait(false);
                return TimeResult.Done;
            }
            catch (DBusErrorReplyException e) when (e.ErrorName is "org.freedesktop.DBus.Error.AccessDenied"
                or "org.freedesktop.DBus.Error.InteractiveAuthorizationRequired" or "org.freedesktop.PolicyKit1.Error.NotAuthorized")
            {
                Report($"{member}: not allowed ({e.ErrorName})");
                return TimeResult.NotAllowed;
            }
        }, s_typing).ConfigureAwait(false);
        if (!set.Ok)
        {
            Report($"{member}: {set.Problem}");
            return TimeResult.Failed;
        }
        if (set.Value == TimeResult.Done)
            await ReadAsync().ConfigureAwait(false);
        return set.Value;
    }

    delegate void Write(ref MessageWriter writer);

    static MessageBuffer Prepare(DBusConnection connection, string name, string member, string? signature, Write? write)
    {
        var writer = connection.GetMessageWriter();
        try
        {
            writer.WriteMethodCallHeader(Name, ObjectPath, name, member, signature, MessageFlags.AllowInteractiveAuthorization);
            write?.Invoke(ref writer);
            return writer.CreateMessage();
        }
        finally
        {
            writer.Dispose();
        }
    }

    void Report(string what) => _context.Post(_ => Diagnostic?.Invoke(this, what), null);

    /// <summary>Disconnects from the bus.</summary>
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
}
