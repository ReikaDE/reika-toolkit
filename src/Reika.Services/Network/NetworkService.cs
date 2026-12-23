// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Text;
using Tmds.DBus.Protocol;

namespace Reika.Services.Network;

using Interfaces = Dictionary<string, Dictionary<string, VariantValue>>;

/// <summary>
/// Networks through NetworkManager on the system bus: what is in range,
/// saved, and connected; joining, leaving, and forgetting. Without
/// NetworkManager the state is <see cref="NetworkState.None"/>, until it
/// starts. Events are raised on the context given to the constructor, and
/// methods can be called from any thread. Passwords and networks' names are
/// never in <see cref="Diagnostic"/>.
/// </summary>
public sealed class NetworkService : IAsyncDisposable
{
    const string PropertiesInterface = "org.freedesktop.DBus.Properties", ObjectManager = "org.freedesktop.DBus.ObjectManager";
    const string ManagerPath = "/org/freedesktop", SettingsPath = NetworkObjects.Root + "/Settings";
    const uint ToDisk = 0x1, DeviceFailed = 120;
    const int SnapshotTries = 4;

    readonly string? _address;
    readonly SynchronizationContext _context;
    readonly SerialContext? _ownContext;
    readonly TimeSpan _callTimeout, _joinTimeout;
    readonly List<IDisposable> _subscriptions = [];
    readonly NetworkObjects _objects = new();
    // Signals that came while the objects were read; they count after them.
    List<Signal>? _waiting;
    DBusConnection? _connection;
    Join? _join;
    // Which reading of the objects is the current one.
    int _generation;
    bool _saveForEveryone, _dirty, _disposed;

    /// <summary>A service; it starts with <see cref="StartAsync"/>.</summary>
    /// <param name="busAddress">The system bus; null for the machine's.</param>
    /// <param name="context">Where events are raised: the UI thread's context. Without one, a thread of its own.</param>
    /// <param name="callTimeout">How long a call may take; 5 s by default.</param>
    /// <param name="joinTimeout">How long joining a network may take; 60 s by default.</param>
    public NetworkService(string? busAddress = null, SynchronizationContext? context = null, TimeSpan? callTimeout = null, TimeSpan? joinTimeout = null)
    {
        _address = busAddress;
        _callTimeout = callTimeout ?? TimeSpan.FromSeconds(5);
        _joinTimeout = joinTimeout ?? TimeSpan.FromSeconds(60);
        if (context is null)
        {
            _ownContext = new SerialContext("network service", e => Report($"unexpected failure: {e}"));
            context = _ownContext;
        }
        _context = context;
    }

    /// <summary>Everything as last heard; read on the context.</summary>
    public NetworkState State { get; private set; } = NetworkState.None;

    /// <summary>Something changed.</summary>
    public event EventHandler? Changed;

    /// <summary>What happened, in English, for logs.</summary>
    public event EventHandler<string>? Diagnostic;

    /// <summary>Connects, and reads everything if NetworkManager runs. False when the bus cannot be reached.</summary>
    public Task<bool> StartAsync() => Here(async () =>
    {
        if (_connection is not null || _disposed)
            return _connection is not null;
        var connection = new DBusConnection(_address ?? DBusAddress.System ?? "unix:path=/run/dbus/system_bus_socket");
        var connected = await Calls.Run(async () => await connection.ConnectAsync(), _callTimeout);
        if (!connected.Ok || _disposed)
        {
            Report($"cannot reach the system bus: {connected.Problem}");
            connection.Dispose();
            return false;
        }
        _connection = connection;
        var watching = await Calls.Run(async () =>
        {
            _subscriptions.Add(await connection.AddMatchAsync(
                new MatchRule
                {
                    Type = MessageType.Signal,
                    Sender = "org.freedesktop.DBus",
                    Interface = "org.freedesktop.DBus",
                    Member = "NameOwnerChanged",
                    Arg0 = NetworkObjects.Name,
                },
                static (Message m, object? _) =>
                {
                    var reader = m.GetBodyReader();
                    reader.ReadString();
                    reader.ReadString();
                    return reader.ReadString();
                },
                n =>
                {
                    if (n.HasValue)
                    {
                        var owner = n.Value;
                        Post(() => OwnerChanged(owner.Length > 0));
                    }
                },
                emitOnCapturedContext: false, ObserverFlags.None, null));
            _subscriptions.Add(await connection.AddMatchAsync(
                // Everything it says: Tmds.DBus.Protocol 0.94 misspells
                // path_namespace, which the bus refuses.
                new MatchRule { Type = MessageType.Signal, Sender = NetworkObjects.Name },
                static (Message m, object? _) => Signal.Read(m),
                n =>
                {
                    if (n.HasValue && n.Value is { } signal)
                        Post(() => Heard(signal));
                },
                emitOnCapturedContext: false, ObserverFlags.None, null));
        }, _callTimeout);
        if (!watching.Ok)
        {
            Report($"cannot watch the bus: {watching.Problem}");
            return false;
        }
        var running = await Calls.Run(() => CallAsync("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "NameHasOwner", "s",
            static (ref MessageWriter w) => w.WriteString(NetworkObjects.Name), static m => m.GetBodyReader().ReadBool()), _callTimeout);
        if (running is { Ok: true, Value: true })
            await ReadObjectsAsync();
        else
            Report("NetworkManager does not run");
        return true;
    });

    void OwnerChanged(bool running)
    {
        _generation++;
        _waiting = null;
        _objects.Clear();
        Report(running ? "NetworkManager started" : "NetworkManager left");
        _join?.Finish(JoinResult.Failed);
        Publish(NetworkState.None);
        if (running)
            _ = ReadObjectsAsync();
    }

    /// <summary>Reads all objects at once. Signals from then on are changes to them.</summary>
    async Task ReadObjectsAsync()
    {
        var generation = ++_generation;
        for (var attempt = 1; ; attempt++)
        {
            _waiting = [];
            var read = await Calls.Run(() => CallAsync(NetworkObjects.Name, ManagerPath, ObjectManager, "GetManagedObjects", null, null, ReadManaged), _callTimeout);
            if (generation != _generation || _disposed)
                return;
            if (read.Ok)
            {
                foreach (var (path, interfaces) in read.Value!)
                    _objects.Add(path, interfaces);
                break;
            }
            Report($"cannot read the networks: {read.Problem}");
            if (attempt == SnapshotTries)
            {
                _waiting = null;
                return;
            }
            await Task.Delay(TimeSpan.FromSeconds(attempt));
            if (generation != _generation || _disposed)
                return;
        }
        // One that is in the objects already is the same again: the last of
        // each property counts, here and there.
        var waiting = _waiting;
        _waiting = null;
        foreach (var signal in waiting ?? [])
            Heard(signal);
        await Task.WhenAll([ReadPermissionsAsync(), .. _objects.With(NetworkObjects.SavedInterface).ToList().Select(ReadSettingsAsync)]);
        if (generation == _generation && !_disposed)
            Flush();
    }

    static Dictionary<string, Interfaces> ReadManaged(Message message)
    {
        var reader = message.GetBodyReader();
        var objects = new Dictionary<string, Interfaces>();
        var end = reader.ReadDictionaryStart();
        while (reader.HasNext(end))
        {
            var path = reader.ReadObjectPathAsString();
            objects[path] = Signal.ReadInterfaces(ref reader);
        }
        return objects;
    }

    async Task ReadPermissionsAsync()
    {
        var read = await Calls.Run(() => CallAsync(NetworkObjects.Name, NetworkObjects.Root, NetworkObjects.Name, "GetPermissions", null, null, static m =>
        {
            var reader = m.GetBodyReader();
            var permissions = new Dictionary<string, string>();
            var end = reader.ReadDictionaryStart();
            while (reader.HasNext(end))
            {
                var name = reader.ReadString();
                permissions[name] = reader.ReadString();
            }
            return permissions;
        }), _callTimeout);
        // Without an answer, only for this user, which needs no permission.
        _saveForEveryone = read.Ok && read.Value!.GetValueOrDefault("org.freedesktop.NetworkManager.settings.modify.system") == "yes";
    }

    async Task ReadSettingsAsync(string path)
    {
        var read = await Calls.Run(() => GetSettingsAsync(path), _callTimeout);
        if (_disposed)
            return;
        if (read.Ok)
        {
            _objects.SetSettings(path, read.Value!);
            Dirty();
        }
        else if (_objects.Has(path, NetworkObjects.SavedInterface))
            Report($"cannot read {path}: {read.Problem}");
    }

    Task<Interfaces> GetSettingsAsync(string path) =>
        CallAsync(NetworkObjects.Name, path, NetworkObjects.SavedInterface, "GetSettings", null, null, static m =>
        {
            var reader = m.GetBodyReader();
            return Signal.ReadInterfaces(ref reader);
        });

    /// <summary>A signal from NetworkManager, on the context.</summary>
    void Heard(Signal signal)
    {
        if (_waiting is { } waiting)
        {
            waiting.Add(signal);
            return;
        }
        switch (signal)
        {
            case { Changed: { } changed }:
                _objects.Change(signal.Path, signal.Interface, changed);
                break;
            case { Added: { } added }:
                _objects.Add(signal.Path, added);
                if (added.ContainsKey(NetworkObjects.SavedInterface))
                    _ = ReadSettingsAsync(signal.Path);
                break;
            case { Removed: { } removed }:
                _objects.Remove(signal.Path, removed);
                if (removed.Contains(NetworkObjects.ActiveInterface))
                    _join?.Gone.Add(signal.Path);
                break;
            case { Interface: NetworkObjects.SavedInterface, Member: "Updated" }:
                _ = ReadSettingsAsync(signal.Path);
                return;
            case { Interface: NetworkObjects.DeviceInterface, Member: "StateChanged", Numbers: [DeviceFailed, _, var reason] }:
                if (_join is { } join && join.Device == signal.Path)
                    join.Reason ??= reason;
                break;
            case { Interface: NetworkObjects.Name, Member: "CheckPermissions" }:
                _ = ReadPermissionsAsync();
                return;
            default:
                return;
        }
        LookAtJoin();
        Dirty();
    }

    /// <summary>Tells of a change once for all signals that came together.</summary>
    void Dirty()
    {
        if (_dirty)
            return;
        _dirty = true;
        Post(() =>
        {
            _dirty = false;
            // Still being read, or gone.
            if (_waiting is null && _objects.Has(NetworkObjects.Root, NetworkObjects.Name))
                Flush();
        });
    }

    void Flush() => Publish(_objects.Read());

    // ---- Joining ----

    /// <summary>A network being joined.</summary>
    sealed class Join(string device)
    {
        readonly TaskCompletionSource<JoinResult> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string Device { get; } = device;

        /// <summary>The connection being made, once NetworkManager named it.</summary>
        public string? Active { get; set; }

        public bool Seen { get; set; }

        /// <summary>Why the device failed, as NetworkManager numbers it.</summary>
        public uint? Reason { get; set; }

        /// <summary>Connections that ended, perhaps before <see cref="Active"/> was known.</summary>
        public HashSet<string> Gone { get; } = [];

        public Task<JoinResult> Done => _done.Task;

        public void Finish(JoinResult result) => _done.TrySetResult(result);
    }

    /// <summary>
    /// Joins a network in range. A saved one needs no password; if it is
    /// not accepted (anymore), the answer is <see cref="JoinResult.PasswordNeeded"/>,
    /// and a call with a new one saves that instead. A new network that
    /// cannot be joined is not kept.
    /// </summary>
    /// <param name="network">The network's <see cref="WifiNetwork.Id"/>.</param>
    /// <param name="password">Its password, where needed.</param>
    public Task<JoinResult> JoinAsync(string network, string? password = null) => Here(async () =>
    {
        if (_objects.WifiDevice is not { } device || _objects.Strongest(device, network) is not { } point)
            return JoinResult.NotFound;
        var saved = _objects.SavedFor(network);
        if (saved is null)
        {
            if (point.Security is WifiSecurity.Enterprise or WifiSecurity.Unsupported)
                return JoinResult.NotSupported;
            if (point.Security == WifiSecurity.Password && !IsPassword(password, point.KeyManagement))
                return JoinResult.PasswordNeeded;
            return await JoinNewAsync(device, point.Path, NewSettings(point.Ssid, point.KeyManagement, password, hidden: false));
        }
        if (password is not null)
        {
            if (!IsPassword(password, point.KeyManagement))
                return JoinResult.PasswordNeeded;
            if (!await SavePasswordAsync(saved, password))
                return JoinResult.Failed;
        }
        return await JoinSavedAsync(device, saved, point.Path);
    });

    /// <summary>Joins a network that hides its name.</summary>
    /// <param name="name">Its name, exactly.</param>
    /// <param name="password">Its password; null for an open one.</param>
    /// <param name="wpa3Only">It takes only WPA3, which a hidden network does not tell.</param>
    public Task<JoinResult> JoinHiddenAsync(string name, string? password, bool wpa3Only = false) => Here(async () =>
    {
        var ssid = Encoding.UTF8.GetBytes(name);
        if (ssid.Length is 0 or > 32 || _objects.WifiDevice is not { } device)
            return JoinResult.NotFound;
        var key = password is null ? "" : wpa3Only ? "sae" : "wpa-psk";
        if (password is not null && !IsPassword(password, key))
            return JoinResult.PasswordNeeded;
        var saved = _objects.SavedFor(NetworkObjects.NetworkId(ssid, password is null ? WifiSecurity.Open : WifiSecurity.Password));
        if (saved is null)
            return await JoinNewAsync(device, "/", NewSettings(ssid, key, password, hidden: true));
        if (password is not null && !await SavePasswordAsync(saved, password))
            return JoinResult.Failed;
        return await JoinSavedAsync(device, saved, "/");
    });

    /// <summary>Joins a saved network, also a wired one.</summary>
    /// <param name="saved">The network's <see cref="SavedNetwork.Id"/>.</param>
    public Task<JoinResult> JoinSavedAsync(string saved) => Here(async () =>
    {
        if (State.Saved.FirstOrDefault(s => s.Id == saved) is not { } network)
            return JoinResult.NotFound;
        if (network.Kind == NetworkKind.Wifi)
            return _objects.WifiDevice is { } device ? await JoinSavedAsync(device, saved, "/") : JoinResult.NotFound;
        // NetworkManager chooses the adapter.
        return await JoinSavedAsync("/", saved, "/");
    });

    /// <summary>Gives up the network that is being joined, if any.</summary>
    public Task CancelJoinAsync() => Here(async () =>
    {
        if (_join is not { } join)
            return false;
        join.Finish(JoinResult.Canceled);
        if (join.Active is { } active)
            await DeactivateAsync(active);
        return true;
    });

    /// <summary>
    /// Whether NetworkManager takes this as a password: 8 to 63 characters,
    /// or 64 hexadecimal digits; anything for WPA3.
    /// </summary>
    /// <param name="network">The network in range, or null for a hidden one.</param>
    /// <param name="password">The password so far.</param>
    public bool IsPassword(WifiNetwork? network, string? password)
    {
        var key = network is not null && _objects.WifiDevice is { } device && _objects.Strongest(device, network.Id) is { } point ? point.KeyManagement : "wpa-psk";
        return IsPassword(password, key);
    }

    internal static bool IsPassword(string? password, string keyManagement)
    {
        if (string.IsNullOrEmpty(password) || password.Contains('\0', StringComparison.Ordinal))
            return false;
        if (keyManagement == "sae")
            return true;
        var length = Encoding.UTF8.GetByteCount(password);
        return length is >= 8 and <= 63 || (length == 64 && password.All(char.IsAsciiHexDigit));
    }

    Interfaces NewSettings(byte[] ssid, string key, string? password, bool hidden)
    {
        var settings = new Interfaces
        {
            ["connection"] = new() { ["type"] = NetworkObjects.WirelessSetting, ["id"] = NetworkObjects.Show(ssid) },
            [NetworkObjects.WirelessSetting] = new() { ["ssid"] = VariantValue.Array(ssid), ["mode"] = "infrastructure" },
        };
        if (hidden)
            settings[NetworkObjects.WirelessSetting]["hidden"] = true;
        if (!_saveForEveryone)
            settings["connection"]["permissions"] = VariantValue.Array(new[] { $"user:{Environment.UserName}:" });
        if (key.Length > 0)
            settings[NetworkObjects.SecuritySetting] = new() { ["key-mgmt"] = key };
        if (password is not null && key is "wpa-psk" or "sae")
            SetPassword(settings[NetworkObjects.SecuritySetting], password!);
        return settings;
    }

    /// <summary>The password is NetworkManager's to keep (flags 0), so it can join before a keyring is open.</summary>
    static void SetPassword(Dictionary<string, VariantValue> security, string password)
    {
        security["psk"] = password;
        security["psk-flags"] = 0u;
    }

    async Task<bool> SavePasswordAsync(string saved, string password)
    {
        var set = await UpdateAsync(saved, settings =>
        {
            if (!settings.TryGetValue(NetworkObjects.SecuritySetting, out var security))
                settings[NetworkObjects.SecuritySetting] = security = [];
            SetPassword(security, password);
        });
        return set;
    }

    Task<JoinResult> JoinNewAsync(string device, string point, Interfaces settings) =>
        JoinHereAsync(device, async () =>
        {
            var (path, active) = await CallAsync(NetworkObjects.Name, NetworkObjects.Root, NetworkObjects.Name, "AddAndActivateConnection2", "a{sa{sv}}ooa{sv}",
                (ref MessageWriter w) =>
                {
                    WriteSettings(ref w, settings);
                    w.WriteObjectPath(device);
                    w.WriteObjectPath(point);
                    w.WriteDictionary(new Dictionary<string, VariantValue> { ["persist"] = "disk" });
                },
                static m =>
                {
                    var reader = m.GetBodyReader();
                    return (reader.ReadObjectPathAsString(), reader.ReadObjectPathAsString());
                });
            return (active, path);
        });

    Task<JoinResult> JoinSavedAsync(string device, string saved, string point) =>
        JoinHereAsync(device, async () =>
        {
            var active = await CallAsync(NetworkObjects.Name, NetworkObjects.Root, NetworkObjects.Name, "ActivateConnection", "ooo",
                (ref MessageWriter w) =>
                {
                    w.WriteObjectPath(saved);
                    w.WriteObjectPath(device);
                    w.WriteObjectPath(point);
                },
                static m => m.GetBodyReader().ReadObjectPathAsString());
            return (active, null);
        });

    /// <summary>Asks NetworkManager to connect, and waits for how it ends. A new network that failed is deleted.</summary>
    async Task<JoinResult> JoinHereAsync(string device, Func<Task<(string Active, string? New)>> ask)
    {
        _join?.Finish(JoinResult.Canceled);
        var join = new Join(device);
        _join = join;
        string? made = null;
        try
        {
            var asked = await Calls.Run(ask, _callTimeout);
            if (!asked.Ok)
            {
                Report($"cannot join: {asked.Problem}");
                return JoinResult.Failed;
            }
            made = asked.Value.New;
            join.Active = asked.Value.Active;
            if (join.Done.IsCompleted)
                // Canceled before NetworkManager named it.
                await DeactivateAsync(join.Active);
            LookAtJoin();
            JoinResult result;
            try
            {
                result = await join.Done.WaitAsync(_joinTimeout);
            }
            catch (TimeoutException)
            {
                await DeactivateAsync(join.Active);
                result = JoinResult.NoAnswer;
            }
            Report($"join: {result}{(join.Reason is { } reason ? $" (the device's reason {reason})" : "")}");
            if (result == JoinResult.Joined)
                made = null;
            return result;
        }
        finally
        {
            if (_join == join)
                _join = null;
            if (made is not null && !_disposed)
                await DeleteAsync(made);
        }
    }

    void LookAtJoin()
    {
        if (_join is not { Active: { } active } join)
            return;
        var here = _objects.Has(active, NetworkObjects.ActiveInterface);
        join.Seen |= here;
        var state = here ? _objects.ActiveState(active) : 0;
        if (state == NetworkObjects.Activated)
            join.Finish(JoinResult.Joined);
        else if (state == NetworkObjects.Deactivated || (!here && (join.Seen || join.Gone.Contains(active))))
        {
            // The device's reason can come just after the connection's end.
            if (join.Reason is { } reason)
                join.Finish(Explain(reason));
            else
                _ = FinishLaterAsync(join);
        }
    }

    static async Task FinishLaterAsync(Join join)
    {
        await Task.Delay(200);
        join.Finish(join.Reason is { } reason ? Explain(reason) : JoinResult.Failed);
    }

    /// <summary>NMDeviceStateReason, as far as it helps the user.</summary>
    internal static JoinResult Explain(uint reason) => reason switch
    {
        // No secrets; the supplicant disconnected, or failed. NetworkManager
        // says "no secrets" once the network refused the password it had.
        7 or 8 or 10 => JoinResult.PasswordNeeded,
        // The supplicant took too long.
        11 => JoinResult.NoAnswer,
        // No address: none offered, or DHCP did not start or failed.
        5 or 6 or 15 or 16 or 17 => JoinResult.NoAddress,
        // The network is not in range.
        53 => JoinResult.NotFound,
        // The user disconnected it, or another connection took over.
        39 or 60 => JoinResult.Canceled,
        _ => JoinResult.Failed,
    };

    // ---- Everything else ----

    /// <summary>Leaves the Wi-Fi network. It is not joined again by itself until the user joins one.</summary>
    public Task DisconnectWifiAsync() => Here(async () =>
    {
        if (_objects.WifiDevice is not { } device)
            return false;
        return await DoAsync("disconnect", () => CallAsync(device, NetworkObjects.DeviceInterface, "Disconnect", null, null));
    });

    /// <summary>Turns Wi-Fi on or off, also for the next start.</summary>
    public Task<bool> SetWifiAsync(bool on) => Here(() => DoAsync("turn Wi-Fi on or off", () =>
        CallAsync(NetworkObjects.Root, PropertiesInterface, "Set", "ssv", (ref MessageWriter w) =>
        {
            w.WriteString(NetworkObjects.Name);
            w.WriteString("WirelessEnabled");
            w.WriteVariantBool(on);
        })));

    /// <summary>
    /// Looks for networks; what it finds arrives as changes. NetworkManager
    /// refuses when it just did, which is no problem.
    /// </summary>
    public Task ScanAsync() => Here(async () =>
    {
        if (_objects.WifiDevice is not { } device || !State.WifiEnabled)
            return false;
        var scan = await Calls.Run(() => CallAsync(device, NetworkObjects.WirelessInterface, "RequestScan", "a{sv}",
            static (ref MessageWriter w) => w.WriteDictionary(new Dictionary<string, VariantValue>())), _callTimeout);
        return scan.Ok;
    });

    /// <summary>Asks NetworkManager to check the internet now, such as after a sign-in page.</summary>
    public Task CheckInternetAsync() => Here(async () =>
    {
        // The check itself has 20 s; its result also arrives as a change.
        var check = await Calls.Run(() => CallAsync(NetworkObjects.Name, NetworkObjects.Root, NetworkObjects.Name, "CheckConnectivity", null, null,
            static m => m.GetBodyReader().ReadUInt32()), TimeSpan.FromSeconds(25));
        return check.Ok;
    });

    /// <summary>Forgets a saved network, and leaves it if it is connected.</summary>
    /// <param name="saved">The network's <see cref="SavedNetwork.Id"/>.</param>
    public Task<bool> ForgetAsync(string saved) => Here(async () => _objects.Has(saved, NetworkObjects.SavedInterface) && await DeleteAsync(saved));

    /// <summary>Whether a saved network is joined by itself.</summary>
    /// <param name="saved">The network's <see cref="SavedNetwork.Id"/>.</param>
    /// <param name="on">Joined by itself when in range.</param>
    public Task<bool> SetAutoConnectAsync(string saved, bool on) => Here(async () => _objects.Has(saved, NetworkObjects.SavedInterface)
        && await UpdateAsync(saved, settings =>
        {
            if (!settings.TryGetValue("connection", out var connection))
                settings["connection"] = connection = [];
            connection["autoconnect"] = on;
        }));

    /// <summary>
    /// Changes a saved connection. NetworkManager takes all settings or
    /// none, so they are read first; secrets that are left out stay.
    /// </summary>
    Task<bool> UpdateAsync(string saved, Action<Interfaces> change) => DoAsync("save the network", async () =>
    {
        var settings = await GetSettingsAsync(saved);
        change(settings);
        return await CallAsync(saved, NetworkObjects.SavedInterface, "Update2", "a{sa{sv}}ua{sv}", (ref MessageWriter w) =>
        {
            WriteSettings(ref w, settings);
            w.WriteUInt32(ToDisk);
            w.WriteDictionary(new Dictionary<string, VariantValue>());
        });
    });

    Task<bool> DeleteAsync(string saved) =>
        DoAsync("forget the network", () => CallAsync(saved, NetworkObjects.SavedInterface, "Delete", null, null));

    Task<bool> DeactivateAsync(string active) => DoAsync("end the connection", () =>
        CallAsync(NetworkObjects.Root, NetworkObjects.Name, "DeactivateConnection", "o", (ref MessageWriter w) => w.WriteObjectPath(active)));

    // ---- Shared ----

    delegate void Write(ref MessageWriter writer);

    internal static void WriteSettings(ref MessageWriter writer, Interfaces settings)
    {
        var start = writer.WriteDictionaryStart();
        foreach (var (name, values) in settings)
        {
            writer.WriteDictionaryEntryStart();
            writer.WriteString(name);
            WriteValues(ref writer, values);
        }
        writer.WriteDictionaryEnd(start);
    }

    /// <summary>
    /// Values of a{sv}. Tmds.DBus.Protocol 0.94 aligns a list of
    /// dictionaries (aa{sv}) as if it held structures. Whether that is wrong
    /// depends on the length of the key: it is for a connection's fixed
    /// routes (route-data), and the bus closes the connection for that. So
    /// those are written here.
    /// </summary>
    internal static void WriteValues(ref MessageWriter writer, Dictionary<string, VariantValue> values)
    {
        var start = writer.WriteDictionaryStart();
        foreach (var (name, value) in values)
        {
            writer.WriteDictionaryEntryStart();
            writer.WriteString(name);
            if (value is not { Type: VariantValueType.Array, ItemType: VariantValueType.Dictionary })
            {
                writer.WriteVariant(value);
                continue;
            }
            writer.WriteSignature("aa{sv}"u8);
            var list = writer.WriteArrayStart(DBusType.Array);
            for (var i = 0; i < value.Count; i++)
                writer.WriteDictionary(value.GetItem(i).GetDictionary<string, VariantValue>());
            writer.WriteArrayEnd(list);
        }
        writer.WriteDictionaryEnd(start);
    }

    async Task<T> CallAsync<T>(string service, string path, string name, string member, string? signature, Write? write, Func<Message, T> read)
    {
        try
        {
            return await _connection!.CallMethodAsync(Prepare(service, path, name, member, signature, write),
                static (Message m, object? s) => ((Func<Message, T>)s!)(m), read).ConfigureAwait(false);
        }
        catch (DBusErrorReplyException e)
        {
            // Its text can have a network's name in it, and this is logged.
            throw new InvalidOperationException(e.ErrorName);
        }
    }

    /// <summary>A call to NetworkManager without a result.</summary>
    Task<bool> CallAsync(string path, string name, string member, string? signature, Write? write) =>
        CallAsync(NetworkObjects.Name, path, name, member, signature, write, static _ => true);

    MessageBuffer Prepare(string service, string path, string name, string member, string? signature, Write? write)
    {
        // Not by ref to a using variable: the writer is a ref struct.
        var writer = _connection!.GetMessageWriter();
        try
        {
            writer.WriteMethodCallHeader(service, path, name, member, signature, MessageFlags.NoAutoStart);
            write?.Invoke(ref writer);
            return writer.CreateMessage();
        }
        finally
        {
            writer.Dispose();
        }
    }

    async Task<bool> DoAsync(string what, Func<Task<bool>> call)
    {
        if (_connection is null || _disposed)
            return false;
        var done = await Calls.Run(call, _callTimeout);
        if (!done.Ok)
            Report($"cannot {what}: {done.Problem}");
        return done.Ok;
    }

    /// <summary>Runs work on the context, and answers wherever it was asked.</summary>
    Task<T> Here<T>(Func<Task<T>> work)
    {
        if (_disposed)
            return Task.FromResult<T>(default!);
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _context.Post(async _ =>
        {
            try
            {
                done.SetResult(_disposed ? default! : await work());
            }
            catch (Exception e)
            {
                done.SetException(e);
            }
        }, null);
        return done.Task;
    }

    void Post(Action act) => _context.Post(_ =>
    {
        if (!_disposed)
            act();
    }, null);

    /// <summary>On the context.</summary>
    void Publish(NetworkState state)
    {
        if (state.Equals(State))
            return;
        State = state;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    void Report(string what) => _context.Post(_ => Diagnostic?.Invoke(this, what), null);

    /// <summary>Disconnects from the bus. Networks stay as they are.</summary>
    public ValueTask DisposeAsync()
    {
        if (_disposed)
            return default;
        _disposed = true;
        _join?.Finish(JoinResult.Canceled);
        foreach (var s in _subscriptions)
            s.Dispose();
        _connection?.Dispose();
        _ownContext?.Dispose();
        return default;
    }
}

/// <summary>A signal of NetworkManager's, read on the bus's thread.</summary>
sealed record Signal(string Path, string Interface, string Member)
{
    /// <summary>Of PropertiesChanged; <see cref="Interface"/> is the one whose properties they are.</summary>
    public Dictionary<string, VariantValue>? Changed { get; init; }

    /// <summary>Of InterfacesAdded; <see cref="Path"/> is the new object's.</summary>
    public Interfaces? Added { get; init; }

    /// <summary>Of InterfacesRemoved; <see cref="Path"/> is the object's.</summary>
    public string[]? Removed { get; init; }

    /// <summary>Of StateChanged.</summary>
    public uint[]? Numbers { get; init; }

    /// <summary>The signal, or null if it is not of use or not as documented.</summary>
    public static Signal? Read(Message message)
    {
        var path = message.PathAsString ?? "";
        var name = message.InterfaceAsString ?? "";
        var member = message.MemberAsString ?? "";
        var signature = message.SignatureAsString ?? "";
        try
        {
            var reader = message.GetBodyReader();
            switch (member, signature)
            {
                case ("PropertiesChanged", "sa{sv}as"):
                    return new Signal(path, reader.ReadString(), member) { Changed = reader.ReadDictionaryOfStringToVariantValue() };
                case ("InterfacesAdded", "oa{sa{sv}}"):
                    return new Signal(reader.ReadObjectPathAsString(), name, member) { Added = ReadInterfaces(ref reader) };
                case ("InterfacesRemoved", "oas"):
                    return new Signal(reader.ReadObjectPathAsString(), name, member) { Removed = reader.ReadArrayOfString() };
                case ("StateChanged", "uuu"):
                    return new Signal(path, name, member) { Numbers = [reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32()] };
                case ("Updated" or "CheckPermissions", ""):
                    return new Signal(path, name, member);
                default:
                    return null;
            }
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static Interfaces ReadInterfaces(ref Reader reader)
    {
        var interfaces = new Interfaces();
        var end = reader.ReadDictionaryStart();
        while (reader.HasNext(end))
        {
            var name = reader.ReadString();
            interfaces[name] = reader.ReadDictionaryOfStringToVariantValue();
        }
        return interfaces;
    }
}
