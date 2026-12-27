// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Tmds.DBus.Protocol;

namespace Reika.Services.Tests;

using Interfaces = Dictionary<string, Dictionary<string, VariantValue>>;

/// <summary>How a stand-in device pairs.</summary>
enum PairWith
{
    /// <summary>Without a code.</summary>
    Nothing,
    /// <summary>With a code that both show.</summary>
    Compare,
    /// <summary>With a code that is typed on it.</summary>
    Type,
    /// <summary>With a PIN that would have to be typed on the computer.</summary>
    Pin,
    /// <summary>It never answers.</summary>
    Silence,
}

/// <summary>
/// A stand-in for BlueZ with one adapter, for a private bus: the Bluetooth
/// service's tests, and the shell's. It searches, pairs, and asks the
/// caller's agent as BlueZ does.
/// </summary>
sealed class BlueZStandIn : IPathMethodHandler
{
    public const string Name = "org.bluez", AdapterPath = "/org/bluez/hci0";
    const string Adapter = Name + ".Adapter1", Device = Name + ".Device1", Battery = Name + ".Battery1", Agent = Name + ".Agent1";

    readonly DBusConnection _connection;
    readonly Dictionary<string, Interfaces> _objects = [];
    // What a search finds: the device as it is then, and how it pairs.
    readonly List<(string Path, Interfaces Is)> _nearby = [];
    readonly Dictionary<string, PairWith> _pairs = [];
    readonly Dictionary<string, string> _agents = [];
    readonly Dictionary<string, TaskCompletionSource> _canceled = [];
    readonly object _lock = new();
    string? _defaultAgent;
    int _next = 1;

    public BlueZStandIn(DBusConnection connection, bool on = true)
    {
        _connection = connection;
        _objects["/org/bluez"] = new() { [Name + ".AgentManager1"] = [] };
        _objects[AdapterPath] = new()
        {
            [Adapter] = new()
            {
                ["Address"] = "02:00:00:00:00:01",
                ["Alias"] = "reika-01",
                ["Powered"] = on,
                ["Discoverable"] = false,
                ["DiscoverableTimeout"] = 0u,
                ["Discovering"] = false,
            },
        };
    }

    /// <summary>The next GetManagedObjects fails this often.</summary>
    public int Unready { get; set; }

    /// <summary>The next attempts to turn the adapter on fail this often.</summary>
    public int Busy { get; set; }

    /// <summary>The error of Connect, and its text; null: it connects.</summary>
    public (string Name, string Text)? ConnectError { get; set; }

    /// <summary>The error of Pair, once the user did their part; null: it pairs.</summary>
    public (string Name, string Text)? PairError { get; set; }

    /// <summary>How long the user takes for a digit on a device.</summary>
    public TimeSpan TypeEvery { get; set; } = TimeSpan.FromMilliseconds(30);

    /// <summary>Connect does not end until Disconnect.</summary>
    public bool Hang { get; set; }

    /// <summary>The calls that change something, in order.</summary>
    public List<string> Asked { get; } = [];

    /// <summary>What the last agent said to a question: yes or the error.</summary>
    public string? Answer { get; private set; }

    public string[] Calls()
    {
        lock (_lock)
            return [.. Asked];
    }

    public string Path => "/";

    public bool HandlesChildPaths => true;

    // ---- What happens around it ----

    static string PathOf(int number) => $"{AdapterPath}/dev_02_00_00_00_01_{number:X2}";

    Interfaces NewDevice(int number, string? name, string icon, bool paired, bool connected, int? battery)
    {
        var address = $"02:00:00:00:01:{number:X2}";
        var values = new Dictionary<string, VariantValue>
        {
            ["Address"] = address,
            ["Alias"] = name ?? address.Replace(':', '-'),
            ["Paired"] = paired,
            ["Trusted"] = paired,
            ["Connected"] = connected,
            ["Adapter"] = new ObjectPath(AdapterPath),
        };
        if (name is not null)
            values["Name"] = name;
        if (icon.Length > 0)
            values["Icon"] = icon;
        var device = new Interfaces { [Device] = values };
        if (battery is { } percent)
            device[Battery] = new() { ["Percentage"] = (byte)percent };
        return device;
    }

    /// <summary>A device that is paired already.</summary>
    public string AddPaired(string name, string icon, bool connected = false, int? battery = null)
    {
        lock (_lock)
        {
            var path = PathOf(_next);
            Add(path, NewDevice(_next++, name, icon, true, connected, battery));
            return path;
        }
    }

    /// <summary>A device that a search finds.</summary>
    public string AddNearby(string? name, string icon = "", PairWith pairs = PairWith.Nothing)
    {
        lock (_lock)
        {
            var number = _next++;
            var path = PathOf(number);
            _nearby.Add((path, NewDevice(number, name, icon, false, false, null)));
            _pairs[path] = pairs;
            if (_objects[AdapterPath][Adapter]["Discovering"].GetBool())
                Find(path);
            return path;
        }
    }

    /// <summary>A device that was found tells its name.</summary>
    public void SetName(string path, string name)
    {
        lock (_lock)
            Change(path, Device, ("Alias", name), ("Name", name));
    }

    public void SetBattery(string path, byte percent)
    {
        lock (_lock)
            Change(path, Battery, ("Percentage", percent));
    }

    public void SetConnected(string path, bool connected)
    {
        lock (_lock)
            Change(path, Device, ("Connected", connected));
    }

    /// <summary>BlueZ drops what it found, as it does half a minute after a search.</summary>
    public void DropFound()
    {
        lock (_lock)
        {
            foreach (var (path, _) in _nearby)
            {
                if (_objects.TryGetValue(path, out var found) && !found[Device]["Paired"].GetBool())
                    Remove(path);
            }
        }
    }

    /// <summary>A device that was near is not anymore.</summary>
    public void Leave(string path)
    {
        lock (_lock)
        {
            _nearby.RemoveAll(n => n.Path == path);
            Remove(path);
        }
    }

    /// <summary>The kernel's radio switch blocks the adapter; some computers take it away.</summary>
    public void SetBlocked(bool blocked, bool away = false)
    {
        lock (_lock)
        {
            if (blocked)
                TurnOff();
            if (away && blocked)
                Remove(AdapterPath);
            else if (away)
                Add(AdapterPath, new() { [Adapter] = new() { ["Alias"] = "reika-01", ["Powered"] = false, ["Discoverable"] = false, ["Discovering"] = false } });
        }
    }

    /// <summary>A device wants to pair with the computer. Its agent's answer: yes, or the error.</summary>
    public async Task<string> AskAsync(string path, PairWith with, uint code = 7)
    {
        string? agent;
        lock (_lock)
        {
            if (!_objects.ContainsKey(path))
                Find(path);
            Change(path, Device, ("Connected", true));
            agent = _defaultAgent ?? _agents.Keys.FirstOrDefault();
        }
        if (agent is null)
            return "no agent";
        var answer = with switch
        {
            PairWith.Compare => await AskAgentAsync(agent, "RequestConfirmation", path, code),
            _ => await AskAgentAsync(agent, "RequestAuthorization", path),
        };
        lock (_lock)
        {
            if (answer == "yes")
                Change(path, Device, ("Paired", true));
            else
                Change(path, Device, ("Connected", false));
        }
        return answer;
    }

    /// <summary>A device wants to use a service. The agent's answer.</summary>
    public Task<string> AuthorizeAsync(string path)
    {
        string agent;
        lock (_lock)
            agent = _agents.Keys.First();
        return AskAgentAsync(agent, "AuthorizeService", path);
    }

    /// <summary>The agent is told that its question is over.</summary>
    public Task<string> CancelAskingAsync()
    {
        string agent;
        lock (_lock)
            agent = _agents.Keys.First();
        return AskAgentAsync(agent, "Cancel", null);
    }

    // ---- Objects ----

    void Add(string path, Interfaces interfaces)
    {
        _objects[path] = interfaces;
        var writer = _connection.GetMessageWriter();
        writer.WriteSignalHeader(null, "/", "org.freedesktop.DBus.ObjectManager", "InterfacesAdded", "oa{sa{sv}}");
        writer.WriteObjectPath(path);
        WriteInterfaces(ref writer, interfaces);
        Send(ref writer);
    }

    void Remove(string path)
    {
        if (!_objects.Remove(path, out var interfaces))
            return;
        var writer = _connection.GetMessageWriter();
        writer.WriteSignalHeader(null, "/", "org.freedesktop.DBus.ObjectManager", "InterfacesRemoved", "oas");
        writer.WriteObjectPath(path);
        writer.WriteArray(interfaces.Keys.ToArray());
        Send(ref writer);
    }

    void Change(string path, string name, params (string Key, VariantValue Value)[] values)
    {
        if (!_objects.TryGetValue(path, out var known))
            return;
        foreach (var (key, value) in values)
            known[name][key] = value;
        SendChange(path, name, values.ToDictionary(v => v.Key, v => v.Value), []);
    }

    void SendChange(string path, string name, Dictionary<string, VariantValue> changed, string[] gone)
    {
        var writer = _connection.GetMessageWriter();
        writer.WriteSignalHeader(null, path, "org.freedesktop.DBus.Properties", "PropertiesChanged", "sa{sv}as");
        writer.WriteString(name);
        writer.WriteDictionary(changed);
        writer.WriteArray(gone);
        Send(ref writer);
    }

    void Send(ref MessageWriter writer)
    {
        _connection.TrySendMessage(writer.CreateMessage());
        writer.Dispose();
    }

    static void WriteInterfaces(ref MessageWriter writer, Interfaces interfaces)
    {
        var start = writer.WriteDictionaryStart();
        foreach (var (name, values) in interfaces)
        {
            writer.WriteDictionaryEntryStart();
            writer.WriteString(name);
            writer.WriteDictionary(values);
        }
        writer.WriteDictionaryEnd(start);
    }

    void Find(string path)
    {
        if (_objects.TryGetValue(path, out var known))
        {
            if (!known[Device]["Paired"].GetBool())
                Change(path, Device, ("RSSI", (short)-60));
            return;
        }
        var device = _nearby.First(n => n.Path == path).Is.ToDictionary(i => i.Key, i => new Dictionary<string, VariantValue>(i.Value));
        device[Device]["RSSI"] = (short)-60;
        Add(path, device);
    }

    void EndDiscovery()
    {
        Change(AdapterPath, Adapter, ("Discovering", false));
        foreach (var (path, _) in _nearby)
        {
            // It says so of the signal's strength.
            if (_objects.TryGetValue(path, out var found) && found[Device].Remove("RSSI"))
                SendChange(path, Device, [], ["RSSI"]);
        }
    }

    void TurnOff()
    {
        if (!_objects.ContainsKey(AdapterPath))
            return;
        EndDiscovery();
        foreach (var (path, interfaces) in _objects.ToList())
        {
            if (interfaces.TryGetValue(Device, out var device) && device["Connected"].GetBool())
                Change(path, Device, ("Connected", false));
        }
        Change(AdapterPath, Adapter, ("Powered", false), ("Discoverable", false));
    }

    // ---- Pairing ----

    async Task<string> AskAgentAsync(string agent, string member, string? device, uint? code = null, ushort? typed = null)
    {
        string path;
        lock (_lock)
            path = _agents[agent];
        var writer = _connection.GetMessageWriter();
        MessageBuffer message;
        try
        {
            writer.WriteMethodCallHeader(agent, path, Agent, member,
                device is null ? null : member == "AuthorizeService" ? "os" : typed is not null ? "ouq" : code is not null ? "ou" : "o");
            if (device is not null)
                writer.WriteObjectPath(device);
            if (member == "AuthorizeService")
                writer.WriteString("0000110b-0000-1000-8000-00805f9b34fb");
            if (code is { } number)
                writer.WriteUInt32(number);
            if (typed is { } count)
                writer.WriteUInt16(count);
            message = writer.CreateMessage();
        }
        finally
        {
            writer.Dispose();
        }
        try
        {
            await _connection.CallMethodAsync(message);
            return "yes";
        }
        catch (DBusErrorReplyException e)
        {
            return e.ErrorName;
        }
    }

    async Task PairAsync(MethodContext context, string agent, string path)
    {
        using (context)
        {
            PairWith with;
            var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_lock)
            {
                with = _pairs.GetValueOrDefault(path);
                _canceled[path] = canceled;
                Change(path, Device, ("Connected", true));
            }
            var pairing = with switch
            {
                PairWith.Compare => AskAgentAsync(agent, "RequestConfirmation", path, 42),
                PairWith.Type => TypeAsync(agent, path),
                PairWith.Pin => AskAgentAsync(agent, "RequestPinCode", path),
                PairWith.Silence => new TaskCompletionSource<string>().Task,
                _ => Task.FromResult("yes"),
            };
            var first = await Task.WhenAny(pairing, canceled.Task);
            lock (_lock)
            {
                _canceled.Remove(path);
                Answer = first == pairing ? pairing.Result : null;
                if (Answer == "yes" && PairError is null && _objects.ContainsKey(path))
                {
                    Change(path, Device, ("Paired", true));
                    Reply(context);
                    return;
                }
                Change(path, Device, ("Connected", false));
            }
            if (first != pairing)
                context.ReplyError(Name + ".Error.AuthenticationCanceled", "Authentication Canceled");
            else if (Answer != "yes")
                context.ReplyError(Name + ".Error.AuthenticationRejected", "Authentication Rejected");
            else
                context.ReplyError(Name + ".Error." + (PairError?.Name ?? "ConnectionAttemptFailed"), PairError?.Text ?? "Page Timeout");
        }
    }

    /// <summary>The user types the code on the device, digit by digit.</summary>
    async Task<string> TypeAsync(string agent, string path)
    {
        for (ushort typed = 0; typed <= 6; typed++)
        {
            var shown = await AskAgentAsync(agent, "DisplayPasskey", path, 1234, typed);
            if (shown != "yes")
                return shown;
            await Task.Delay(TypeEvery);
        }
        return "yes";
    }

    static void Reply(MethodContext context)
    {
        using var writer = context.CreateReplyWriter(null);
        context.Reply(writer.CreateMessage());
    }

    // ---- Calls ----

    public ValueTask HandleMethodAsync(MethodContext context)
    {
        var request = context.Request;
        var path = request.PathAsString!;
        var member = request.MemberAsString!;
        var sender = request.SenderAsString!;
        var reader = request.GetBodyReader();
        lock (_lock)
        {
            if (member is not ("GetManagedObjects" or "Set"))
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
                case "RegisterAgent":
                    _agents[sender] = reader.ReadObjectPathAsString();
                    Asked[^1] += " " + reader.ReadString();
                    Reply(context);
                    break;
                case "RequestDefaultAgent":
                    _defaultAgent = sender;
                    Reply(context);
                    break;
                case "Set":
                    {
                        var name = reader.ReadString();
                        var key = reader.ReadString();
                        var value = reader.ReadVariantValue();
                        Asked.Add($"{key}={value}");
                        if (key == "Powered" && value.GetBool() && Busy > 0)
                        {
                            Busy--;
                            context.ReplyError(Name + ".Error.Busy", "");
                            break;
                        }
                        if (key == "Powered" && !value.GetBool())
                            TurnOff();
                        else
                            Change(path, name, (key, value));
                        Reply(context);
                        break;
                    }
                case "StartDiscovery":
                    if (!_objects[AdapterPath][Adapter]["Powered"].GetBool())
                    {
                        context.ReplyError(Name + ".Error.NotReady", "Resource Not Ready");
                        break;
                    }
                    Change(AdapterPath, Adapter, ("Discovering", true));
                    Reply(context);
                    foreach (var (found, _) in _nearby)
                        Find(found);
                    break;
                case "StopDiscovery":
                    EndDiscovery();
                    Reply(context);
                    break;
                case "RemoveDevice":
                    Remove(reader.ReadObjectPathAsString());
                    Reply(context);
                    break;
                case "Pair" when _objects.ContainsKey(path):
                    context.DisposesAsynchronously = true;
                    _ = Task.Run(() => PairAsync(context, sender, path));
                    break;
                case "CancelPairing":
                    if (_canceled.TryGetValue(path, out var pairing))
                    {
                        pairing.TrySetResult();
                        Reply(context);
                    }
                    else
                        context.ReplyError(Name + ".Error.DoesNotExist", "Does Not Exist");
                    break;
                case "Connect" when _objects.ContainsKey(path):
                    if (ConnectError is { } error)
                        context.ReplyError(Name + ".Error." + error.Name, error.Text);
                    else if (Hang)
                    {
                        context.DisposesAsynchronously = true;
                        _hanging = context;
                    }
                    else
                    {
                        Change(path, Device, ("Connected", true));
                        Reply(context);
                    }
                    break;
                case "Disconnect" when _objects.ContainsKey(path):
                    if (_hanging is { } hanging)
                    {
                        _hanging = null;
                        using (hanging)
                            hanging.ReplyError(Name + ".Error.Failed", "br-connection-canceled");
                    }
                    Change(path, Device, ("Connected", false));
                    Reply(context);
                    break;
                default:
                    context.ReplyUnknownMethodError();
                    break;
            }
        }
        return default;
    }

    MethodContext? _hanging;
}
