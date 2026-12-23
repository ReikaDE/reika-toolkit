// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Text;
using Tmds.DBus.Protocol;

namespace Reika.Services.Tests;

using Interfaces = Dictionary<string, Dictionary<string, VariantValue>>;

/// <summary>
/// A stand-in for NetworkManager with a Wi-Fi adapter and a cable, for a
/// private bus: the network service's tests, and the shell's. It joins as
/// NetworkManager does, with the states and reasons it reports.
/// </summary>
sealed class NetworkManagerStandIn : IPathMethodHandler
{
    public const string Name = "org.freedesktop.NetworkManager", Root = "/org/freedesktop/NetworkManager";
    public const string Wifi = Root + "/Devices/3", Cable = Root + "/Devices/2";
    const string Device = Name + ".Device", Wireless = Device + ".Wireless", Point = Name + ".AccessPoint";
    const string Active = Name + ".Connection.Active", Saved = Name + ".Settings.Connection";
    const string Security = "802-11-wireless-security", WifiSetting = "802-11-wireless";

    readonly DBusConnection _connection;
    readonly Dictionary<string, Interfaces> _objects = [];
    readonly Dictionary<string, Interfaces> _saved = [];
    readonly object _lock = new();
    int _next = 10;

    public NetworkManagerStandIn(DBusConnection connection, bool wifi = true)
    {
        _connection = connection;
        _objects[Root] = new()
        {
            [Name] = new()
            {
                ["WirelessEnabled"] = true,
                ["WirelessHardwareEnabled"] = true,
                ["Connectivity"] = 1u,
                ["ConnectivityCheckUri"] = "http://check.example/",
            },
        };
        _objects[Cable] = new() { [Device] = DeviceValues("enp1s0", 1) };
        if (wifi)
            _objects[Wifi] = new()
            {
                [Device] = DeviceValues("wlan0", 2),
                [Wireless] = new() { ["AccessPoints"] = VariantValue.Array(Array.Empty<ObjectPath>()), ["ActiveAccessPoint"] = new ObjectPath("/") },
            };
        // Not a network of the user's: a virtual machine's.
        _objects[Root + "/Devices/4"] = new() { [Device] = DeviceValues("virbr0", 13) };
        _objects[Root + "/Devices/4"][Device]["State"] = 100u;
    }

    static Dictionary<string, VariantValue> DeviceValues(string name, uint type) => new()
    {
        ["Interface"] = name,
        ["DeviceType"] = type,
        ["State"] = 30u,
        ["HwAddress"] = "02:00:00:00:00:0" + type,
        ["ActiveConnection"] = new ObjectPath("/"),
        ["Ip4Config"] = new ObjectPath("/"),
        ["Ip6Config"] = new ObjectPath("/"),
    };

    /// <summary>What each network's password is, by name; one that is missing takes any.</summary>
    public Dictionary<string, string> Passwords { get; } = [];

    /// <summary>The reason the adapter gives instead of connecting.</summary>
    public uint? Fail { get; set; }

    /// <summary>Starts to connect, and stays there.</summary>
    public bool Hang { get; set; }

    /// <summary>Refuses to connect, with this text.</summary>
    public string? Refuse { get; set; }

    /// <summary>What the permission to save for everyone is.</summary>
    public string ForEveryone { get; set; } = "yes";

    /// <summary>The next GetManagedObjects fails this often.</summary>
    public int Unready { get; set; }

    /// <summary>What a check of the internet finds; null: it fails.</summary>
    public uint? Checked { get; set; }

    /// <summary>The calls that change something, in order.</summary>
    public List<string> Asked { get; } = [];

    public string[] Calls()
    {
        lock (_lock)
            return [.. Asked];
    }

    public Interfaces[] SavedSettings()
    {
        lock (_lock)
            return [.. _saved.Values];
    }

    public string Path => "/org/freedesktop";

    public bool HandlesChildPaths => true;

    // ---- What happens around it ----

    public string AddPoint(string ssid, byte strength, uint rsn = 0x188, uint flags = 1) => AddPoint(Encoding.UTF8.GetBytes(ssid), strength, rsn, flags);

    public string AddPoint(byte[] ssid, byte strength, uint rsn = 0x188, uint flags = 1)
    {
        lock (_lock)
        {
            var path = $"{Root}/AccessPoint/{_next++}";
            Add(path, new()
            {
                [Point] = new()
                {
                    ["Ssid"] = VariantValue.Array(ssid),
                    ["Strength"] = strength,
                    ["Flags"] = flags,
                    ["WpaFlags"] = 0u,
                    ["RsnFlags"] = rsn,
                    ["Mode"] = 2u,
                },
            });
            ListPoints();
            return path;
        }
    }

    public void RemovePoint(string path)
    {
        lock (_lock)
        {
            Remove(path, Point);
            ListPoints();
        }
    }

    public void SetStrength(string path, byte strength)
    {
        lock (_lock)
            Change(path, Point, "Strength", strength);
    }

    void ListPoints() => Change(Wifi, Wireless, "AccessPoints",
        VariantValue.Array(_objects.Where(o => o.Value.ContainsKey(Point)).Select(o => new ObjectPath(o.Key)).ToArray()));

    public void SetInternet(uint connectivity)
    {
        lock (_lock)
            Change(Root, Name, "Connectivity", connectivity);
    }

    public string AddSaved(string ssid, string? password, string? id = null, ulong used = 0, bool fixedRoute = false)
    {
        lock (_lock)
        {
            var settings = new Interfaces
            {
                ["connection"] = new() { ["id"] = id ?? ssid, ["type"] = WifiSetting, ["timestamp"] = used },
                [WifiSetting] = new() { ["ssid"] = VariantValue.Array(Encoding.UTF8.GetBytes(ssid)), ["mode"] = "infrastructure" },
            };
            if (password is not null)
                settings[Security] = new() { ["key-mgmt"] = "wpa-psk", ["psk"] = password };
            if (fixedRoute)
                settings["ipv4"] = new() { ["address-data"] = Entries(("10.9.8.7", 24), ("10.9.8.8", 24)), ["route-data"] = Route() };
            return Save(settings);
        }
    }

    string Save(Interfaces settings)
    {
        var path = $"{Root}/Settings/{_next++}";
        _saved[path] = settings;
        Add(path, new() { [Saved] = new() { ["Unsaved"] = false } });
        return path;
    }

    /// <summary>The cable is plugged in, and connects with these addresses.</summary>
    public void PlugIn()
    {
        lock (_lock)
        {
            var saved = Save(new() { ["connection"] = new() { ["id"] = "Wired connection 1", ["type"] = "802-3-ethernet" } });
            var active = NewActive(saved, Cable, "Wired connection 1");
            Connected(Cable, active);
        }
    }

    // ---- Objects ----

    void Add(string path, Interfaces interfaces)
    {
        _objects[path] = interfaces;
        var writer = _connection.GetMessageWriter();
        writer.WriteSignalHeader(null, "/org/freedesktop", "org.freedesktop.DBus.ObjectManager", "InterfacesAdded", "oa{sa{sv}}");
        writer.WriteObjectPath(path);
        WriteInterfaces(ref writer, interfaces);
        Send(ref writer);
    }

    void Remove(string path, string name)
    {
        if (!_objects.Remove(path))
            return;
        var writer = _connection.GetMessageWriter();
        writer.WriteSignalHeader(null, "/org/freedesktop", "org.freedesktop.DBus.ObjectManager", "InterfacesRemoved", "oas");
        writer.WriteObjectPath(path);
        writer.WriteArray(new[] { name });
        Send(ref writer);
    }

    void Change(string path, string name, string key, VariantValue value)
    {
        _objects[path][name][key] = value;
        var writer = _connection.GetMessageWriter();
        writer.WriteSignalHeader(null, path, "org.freedesktop.DBus.Properties", "PropertiesChanged", "sa{sv}as");
        writer.WriteString(name);
        writer.WriteDictionary(new Dictionary<string, VariantValue> { [key] = value });
        writer.WriteArray(Array.Empty<string>());
        Send(ref writer);
    }

    void SetDevice(string device, uint state, uint reason = 0)
    {
        var old = _objects[device][Device]["State"].GetUInt32();
        Change(device, Device, "State", state);
        var writer = _connection.GetMessageWriter();
        writer.WriteSignalHeader(null, device, Device, "StateChanged", "uuu");
        writer.WriteUInt32(state);
        writer.WriteUInt32(old);
        writer.WriteUInt32(reason);
        Send(ref writer);
    }

    void Send(ref MessageWriter writer)
    {
        _connection.TrySendMessage(writer.CreateMessage());
        writer.Dispose();
    }

    // The service has its own: the shell's tests, which use this too, do not
    // see it.
    static Interfaces ReadInterfaces(ref Reader reader)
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

    static void WriteInterfaces(ref MessageWriter writer, Interfaces interfaces)
    {
        var start = writer.WriteDictionaryStart();
        foreach (var (name, values) in interfaces)
        {
            writer.WriteDictionaryEntryStart();
            writer.WriteString(name);
            var inner = writer.WriteDictionaryStart();
            foreach (var (key, value) in values)
            {
                writer.WriteDictionaryEntryStart();
                writer.WriteString(key);
                if (value is not { Type: VariantValueType.Array, ItemType: VariantValueType.Dictionary })
                {
                    writer.WriteVariant(value);
                    continue;
                }
                // The library aligns these wrongly.
                writer.WriteSignature("aa{sv}"u8);
                var list = writer.WriteArrayStart(DBusType.Array);
                for (var i = 0; i < value.Count; i++)
                    writer.WriteDictionary(value.GetItem(i).GetDictionary<string, VariantValue>());
                writer.WriteArrayEnd(list);
            }
            writer.WriteDictionaryEnd(inner);
        }
        writer.WriteDictionaryEnd(start);
    }

    // ---- Connecting ----

    string NewActive(string saved, string device, string id)
    {
        var active = $"{Root}/ActiveConnection/{_next++}";
        Add(active, new() { [Active] = new() { ["Connection"] = new ObjectPath(saved), ["State"] = 1u, ["Id"] = id } });
        Change(device, Device, "ActiveConnection", new ObjectPath(active));
        SetDevice(device, 40);
        return active;
    }

    void Connected(string device, string active)
    {
        var number = _next++;
        Add($"{Root}/IP4Config/{number}", new()
        {
            [Name + ".IP4Config"] = new()
            {
                ["AddressData"] = Entries(("10.0.0.7", 24u)),
                ["Gateway"] = "10.0.0.1",
                ["NameserverData"] = Entries(("10.0.0.1", null), ("10.0.0.2", null)),
            },
        });
        Add($"{Root}/IP6Config/{number}", new()
        {
            [Name + ".IP6Config"] = new() { ["AddressData"] = Entries(("2001:db8::7", 64u)), ["Gateway"] = "" },
        });
        Change(device, Device, "Ip4Config", new ObjectPath($"{Root}/IP4Config/{number}"));
        Change(device, Device, "Ip6Config", new ObjectPath($"{Root}/IP6Config/{number}"));
        SetDevice(device, 100);
        Change(active, Active, "State", 2u);
        Change(Root, Name, "Connectivity", 4u);
    }

    /// <summary>Addresses as NetworkManager lists them, with or without a prefix.</summary>
    static VariantValue Entries(params (string Address, uint? Prefix)[] entries)
    {
        var list = new Array<Dict<string, VariantValue>>();
        foreach (var (address, prefix) in entries)
        {
            var entry = new Dict<string, VariantValue> { ["address"] = address };
            if (prefix is { } bits)
                entry["prefix"] = bits;
            list.Add(entry);
        }
        return list.AsVariantValue();
    }

    static VariantValue Route() => new Array<Dict<string, VariantValue>>
    {
        new Dict<string, VariantValue> { ["dest"] = "10.1.0.0", ["prefix"] = 16u, ["next-hop"] = "10.9.8.1" },
    }.AsVariantValue();

    void End(string device, uint? reason)
    {
        var active = _objects[device][Device]["ActiveConnection"].GetObjectPathAsString();
        if (reason is { } failed)
            SetDevice(device, 120, failed);
        if (_objects.ContainsKey(active))
        {
            Change(active, Active, "State", 4u);
            Remove(active, Active);
        }
        Change(device, Device, "ActiveConnection", new ObjectPath("/"));
        if (device == Wifi)
            Change(device, Wireless, "ActiveAccessPoint", new ObjectPath("/"));
        SetDevice(device, 30, reason is null ? 39u : 0u);
    }

    string Connect(string saved, string point)
    {
        if (_objects[Wifi][Device]["State"].GetUInt32() > 30)
            End(Wifi, null);
        var settings = _saved[saved];
        var ssid = Encoding.UTF8.GetString(settings[WifiSetting]["ssid"].GetArray<byte>());
        var active = NewActive(saved, Wifi, settings["connection"]["id"].GetString());
        if (point != "/")
            Change(Wifi, Wireless, "ActiveAccessPoint", new ObjectPath(point));
        if (Hang)
            return active;
        var given = settings.TryGetValue(Security, out var security) && security.TryGetValue("psk", out var psk) ? psk.GetString() : null;
        if (Fail is { } reason)
            End(Wifi, reason);
        else if (Passwords.TryGetValue(ssid, out var password) && password != given)
            End(Wifi, 7);
        else
            Connected(Wifi, active);
        return active;
    }

    // ---- Calls ----

    public ValueTask HandleMethodAsync(MethodContext context)
    {
        var request = context.Request;
        var path = request.PathAsString!;
        var member = request.MemberAsString!;
        var reader = request.GetBodyReader();
        lock (_lock)
        {
            if (member is not ("GetManagedObjects" or "GetSettings" or "GetPermissions"))
                Asked.Add(member);
            switch (member)
            {
                case "GetManagedObjects":
                    if (Unready > 0)
                    {
                        Unready--;
                        context.ReplyError("org.freedesktop.DBus.Error.UnknownMethod", "not yet");
                        break;
                    }
                    {
                        var writer = context.CreateReplyWriter("a{oa{sa{sv}}}");
                        var start = writer.WriteDictionaryStart();
                        foreach (var (name, interfaces) in _objects)
                        {
                            writer.WriteDictionaryEntryStart();
                            writer.WriteObjectPath(name);
                            WriteInterfaces(ref writer, interfaces);
                        }
                        writer.WriteDictionaryEnd(start);
                        context.Reply(writer.CreateMessage());
                        writer.Dispose();
                        break;
                    }
                case "GetPermissions":
                    {
                        var writer = context.CreateReplyWriter("a{ss}");
                        var start = writer.WriteDictionaryStart();
                        writer.WriteDictionaryEntryStart();
                        writer.WriteString(Name + ".settings.modify.system");
                        writer.WriteString(ForEveryone);
                        writer.WriteDictionaryEnd(start);
                        context.Reply(writer.CreateMessage());
                        writer.Dispose();
                        break;
                    }
                case "GetSettings" when _saved.TryGetValue(path, out var known):
                    {
                        // Without the secrets, as NetworkManager does.
                        var shown = known.ToDictionary(s => s.Key, s => s.Value.Where(v => v.Key != "psk").ToDictionary());
                        var writer = context.CreateReplyWriter("a{sa{sv}}");
                        WriteInterfaces(ref writer, shown);
                        context.Reply(writer.CreateMessage());
                        writer.Dispose();
                        break;
                    }
                case "Update2" when _saved.TryGetValue(path, out var old):
                    {
                        var settings = ReadInterfaces(ref reader);
                        // Secrets that are left out stay.
                        if (settings.TryGetValue(Security, out var security) && !security.ContainsKey("psk") && old[Security].TryGetValue("psk", out var kept))
                            security["psk"] = kept;
                        _saved[path] = settings;
                        var signal = _connection.GetMessageWriter();
                        signal.WriteSignalHeader(null, path, Saved, "Updated", null);
                        Send(ref signal);
                        ReplyEmptyDictionary(context);
                        break;
                    }
                case "Delete" when _saved.Remove(path):
                    Remove(path, Saved);
                    Reply(context);
                    break;
                case "AddAndActivateConnection2" when Refuse is { } text:
                    context.ReplyError(Name + ".UnknownConnection", text);
                    break;
                case "AddAndActivateConnection2":
                    {
                        var settings = ReadInterfaces(ref reader);
                        reader.ReadObjectPathAsString();
                        var saved = Save(settings);
                        var active = Connect(saved, reader.ReadObjectPathAsString());
                        // After its signals, as can happen: the service must know what it missed.
                        var writer = context.CreateReplyWriter("ooa{sv}");
                        writer.WriteObjectPath(saved);
                        writer.WriteObjectPath(active);
                        writer.WriteDictionary(new Dictionary<string, VariantValue>());
                        context.Reply(writer.CreateMessage());
                        writer.Dispose();
                        break;
                    }
                case "ActivateConnection":
                    {
                        var saved = reader.ReadObjectPathAsString();
                        reader.ReadObjectPathAsString();
                        var active = Connect(saved, reader.ReadObjectPathAsString());
                        var writer = context.CreateReplyWriter("o");
                        writer.WriteObjectPath(active);
                        context.Reply(writer.CreateMessage());
                        writer.Dispose();
                        break;
                    }
                case "DeactivateConnection" or "Disconnect":
                    End(Wifi, null);
                    Reply(context);
                    break;
                case "CheckConnectivity" when Checked is { } found:
                    {
                        Change(Root, Name, "Connectivity", found);
                        var writer = context.CreateReplyWriter("u");
                        writer.WriteUInt32(found);
                        context.Reply(writer.CreateMessage());
                        writer.Dispose();
                        break;
                    }
                case "RequestScan":
                    Reply(context);
                    break;
                case "Set":
                    reader.ReadString();
                    var key = reader.ReadString();
                    Change(Root, Name, key, reader.ReadVariantValue());
                    Reply(context);
                    break;
                default:
                    context.ReplyUnknownMethodError();
                    break;
            }
        }
        return default;
    }

    static void Reply(MethodContext context)
    {
        var writer = context.CreateReplyWriter(null);
        context.Reply(writer.CreateMessage());
        writer.Dispose();
    }

    static void ReplyEmptyDictionary(MethodContext context)
    {
        var writer = context.CreateReplyWriter("a{sv}");
        writer.WriteDictionary(new Dictionary<string, VariantValue>());
        context.Reply(writer.CreateMessage());
        writer.Dispose();
    }
}

/// <summary>A stand-in for systemd's timedated.</summary>
sealed class TimeStandIn(DBusConnection connection) : IPathMethodHandler
{
    public const string Name = "org.freedesktop.timedate1";

    public string Zone { get; set; } = "America/New_York";

    public bool NetworkTime { get; set; } = true;

    /// <summary>The error instead of a change: the password was not given.</summary>
    public string? Refuse { get; set; }

    /// <summary>What happens as the zone changes.</summary>
    public Action<string>? OnZone { get; set; }

    public bool Interactive { get; private set; }

    public string Path => "/org/freedesktop/timedate1";

    public bool HandlesChildPaths => false;

    public void Changed()
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteSignalHeader(null, Path, "org.freedesktop.DBus.Properties", "PropertiesChanged", "sa{sv}as");
        writer.WriteString(Name);
        writer.WriteDictionary(new Dictionary<string, VariantValue> { ["Timezone"] = Zone });
        writer.WriteArray(Array.Empty<string>());
        connection.TrySendMessage(writer.CreateMessage());
    }

    public ValueTask HandleMethodAsync(MethodContext context)
    {
        var reader = context.Request.GetBodyReader();
        switch (context.Request.MemberAsString)
        {
            case "GetAll":
                using (var writer = context.CreateReplyWriter("a{sv}"))
                {
                    writer.WriteDictionary(new Dictionary<string, VariantValue> { ["Timezone"] = Zone, ["NTP"] = NetworkTime, ["CanNTP"] = true, ["NTPSynchronized"] = NetworkTime, ["TimeUSec"] = 1ul });
                    context.Reply(writer.CreateMessage());
                }
                break;
            case "ListTimezones":
                using (var writer = context.CreateReplyWriter("as"))
                {
                    writer.WriteArray(new[] { "America/New_York", "Asia/Tokyo" });
                    context.Reply(writer.CreateMessage());
                }
                break;
            case "SetTimezone" or "SetNTP" when Refuse is { } error:
                context.ReplyError(error, "refused");
                break;
            case "SetTimezone":
                Zone = reader.ReadString();
                Interactive = reader.ReadBool();
                OnZone?.Invoke(Zone);
                Done(context);
                break;
            case "SetNTP":
                NetworkTime = reader.ReadBool();
                Interactive = reader.ReadBool();
                Done(context);
                break;
            default:
                context.ReplyUnknownMethodError();
                break;
        }
        return default;
    }

    void Done(MethodContext context)
    {
        Changed();
        using var writer = context.CreateReplyWriter(null);
        context.Reply(writer.CreateMessage());
    }
}
