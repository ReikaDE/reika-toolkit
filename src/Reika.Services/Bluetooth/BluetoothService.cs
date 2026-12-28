// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Reika.Services.Network;
using Tmds.DBus.Protocol;

namespace Reika.Services.Bluetooth;

using Interfaces = Dictionary<string, Dictionary<string, VariantValue>>;

/// <summary>
/// Bluetooth through BlueZ on the system bus: devices that are paired and
/// nearby, with their batteries; pairing, connecting, and forgetting; on,
/// off, and visible. Without BlueZ the state is
/// <see cref="BluetoothState.None"/>, until it starts. Events are raised on
/// the context given to the constructor, and methods can be called from any
/// thread. Devices' names and addresses, and codes, are never in
/// <see cref="Diagnostic"/>.
/// </summary>
public sealed class BluetoothService : IAsyncDisposable
{
    const string PropertiesInterface = "org.freedesktop.DBus.Properties", ObjectManager = "org.freedesktop.DBus.ObjectManager";
    const string Bus = "org.freedesktop.DBus", BusPath = "/org/freedesktop/DBus";
    const int SnapshotTries = 4;
    // BlueZ's own default. It also ends when the program does not.
    const uint VisibleSeconds = 180;

    readonly string? _address;
    readonly SynchronizationContext _context;
    readonly SerialContext? _ownContext;
    readonly RadioSwitch? _radios;
    readonly TimeSpan _callTimeout, _pairTimeout, _searchTime;
    readonly List<IDisposable> _subscriptions = [];
    readonly BluetoothObjects _objects = new();
    readonly Dictionary<string, Working> _work = [];
    // Nearby devices in the order they were found, as last seen: BlueZ drops
    // them half a minute after a search, but the user still looks at them.
    readonly List<string> _found = [];
    readonly Dictionary<string, BluetoothDevice> _seen = [];
    readonly HashSet<string> _unnamed = [];
    // Pairings the user allowed to devices that asked, and whether the link
    // was seen since.
    readonly Dictionary<string, bool> _allowed = [];
    // Signals that came while the objects were read; they count after them.
    List<Signal>? _waiting;
    DBusConnection? _connection;
    // BlueZ's own name on the bus; also read on the bus's thread.
    volatile string? _owner;
    Pairing? _pairing;
    Question? _question;
    // Which reading of the objects, and which search, is the current one.
    int _generation, _search;
    bool _ready, _collecting, _searching, _finding, _accept, _dirty, _disposed;

    /// <summary>A service; it starts with <see cref="StartAsync"/>.</summary>
    /// <param name="busAddress">The system bus; null for the machine's.</param>
    /// <param name="context">Where events are raised: the UI thread's context. Without one, a thread of its own.</param>
    /// <param name="radios">
    /// The kernel's radio switch, on the same context. With it, off is kept
    /// for the next start, and Bluetooth can be turned on again on computers
    /// whose adapter disappears when it is off.
    /// </param>
    /// <param name="callTimeout">How long a call may take; 5 s by default.</param>
    /// <param name="pairTimeout">How long pairing or connecting may take, with what the user does for it; 90 s by default.</param>
    /// <param name="searchTime">How long a search takes; 30 s by default.</param>
    public BluetoothService(string? busAddress = null, SynchronizationContext? context = null, RadioSwitch? radios = null,
        TimeSpan? callTimeout = null, TimeSpan? pairTimeout = null, TimeSpan? searchTime = null)
    {
        _address = busAddress;
        _radios = radios;
        _callTimeout = callTimeout ?? TimeSpan.FromSeconds(5);
        _pairTimeout = pairTimeout ?? TimeSpan.FromSeconds(90);
        _searchTime = searchTime ?? TimeSpan.FromSeconds(30);
        if (context is null)
        {
            _ownContext = new SerialContext("bluetooth service", e => Report($"unexpected failure: {e}"));
            context = _ownContext;
        }
        _context = context;
    }

    /// <summary>Everything as last heard; read on the context.</summary>
    public BluetoothState State { get; private set; } = BluetoothState.None;

    /// <summary>Something changed.</summary>
    public event EventHandler? Changed;

    /// <summary>What happened, in English, for logs.</summary>
    public event EventHandler<string>? Diagnostic;

    /// <summary>Connects, and reads everything if BlueZ runs. False when the bus cannot be reached.</summary>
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
        connection.AddMethodHandler(new PairingAgent(() => _owner, call => Post(() => Asked(call))));
        if (_radios is not null)
            _radios.KindChanged += OnRadio;
        var watching = await Calls.Run(async () =>
        {
            _subscriptions.Add(await connection.AddMatchAsync(
                new MatchRule
                {
                    Type = MessageType.Signal,
                    Sender = Bus,
                    Interface = Bus,
                    Member = "NameOwnerChanged",
                    Arg0 = BluetoothObjects.Name,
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
                        Post(() => OwnerChanged(owner));
                    }
                },
                emitOnCapturedContext: false, ObserverFlags.None, null));
            _subscriptions.Add(await connection.AddMatchAsync(
                // Everything it says: Tmds.DBus.Protocol 0.94 misspells
                // path_namespace, which the bus refuses.
                new MatchRule { Type = MessageType.Signal, Sender = BluetoothObjects.Name },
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
        var owner = await Calls.Run(() => CallAsync(Bus, BusPath, Bus, "GetNameOwner", "s",
            static (ref MessageWriter w) => w.WriteString(BluetoothObjects.Name), static m => m.GetBodyReader().ReadString()), _callTimeout);
        if (owner is { Ok: true, Value: { Length: > 0 } name })
        {
            // It may have started, and been read, in the meantime.
            if (_owner != name)
            {
                _owner = name;
                await ReadObjectsAsync();
            }
        }
        else if (_owner is null)
            Report("BlueZ does not run");
        return true;
    });

    void OwnerChanged(string owner)
    {
        if (owner == (_owner ?? ""))
            return;
        _generation++;
        _waiting = null;
        _ready = false;
        _objects.Clear();
        EndSearchHere();
        Drop();
        _allowed.Clear();
        _owner = owner.Length > 0 ? owner : null;
        Report(_owner is not null ? "BlueZ started" : "BlueZ left");
        Publish(BluetoothState.None);
        if (_owner is not null)
            _ = ReadObjectsAsync();
    }

    /// <summary>Reads all objects at once, and offers to answer pairings. Signals from then on are changes.</summary>
    async Task ReadObjectsAsync()
    {
        var generation = ++_generation;
        for (var attempt = 1; ; attempt++)
        {
            _waiting = [];
            var read = await Calls.Run(() => CallAsync(BluetoothObjects.Name, "/", ObjectManager, "GetManagedObjects", null, null, ReadManaged), _callTimeout);
            if (generation != _generation || _disposed)
                return;
            if (read.Ok)
            {
                foreach (var (path, interfaces) in read.Value!)
                    _objects.Add(path, interfaces);
                break;
            }
            Report($"cannot read the devices: {read.Problem}");
            if (attempt == SnapshotTries)
            {
                _waiting = null;
                return;
            }
            await Task.Delay(TimeSpan.FromSeconds(attempt));
            if (generation != _generation || _disposed)
                return;
        }
        var problem = await TryAsync(BluetoothObjects.Root, BluetoothObjects.ManagerInterface, "RegisterAgent", "os", static (ref MessageWriter w) =>
        {
            w.WriteObjectPath(PairingAgent.ObjectPath);
            w.WriteString(PairingAgent.Capability);
        }, _callTimeout);
        if (generation != _generation || _disposed)
            return;
        if (problem is not null and not { Name: "AlreadyExists" })
            Report($"cannot answer pairings: {problem}");
        if (_accept)
            await OfferAsync();
        if (generation != _generation || _disposed)
            return;
        // One that is in the objects already is the same again: the last of
        // each property counts, here and there.
        var waiting = _waiting;
        _waiting = null;
        _ready = true;
        foreach (var signal in waiting ?? [])
            Heard(signal);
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

    /// <summary>A signal from BlueZ, on the context.</summary>
    void Heard(Signal signal)
    {
        if (_waiting is { } waiting)
        {
            waiting.Add(signal);
            return;
        }
        if (!_ready)
            return;
        if (signal.Changed is not null)
            _objects.Change(signal);
        else if (signal.Added is { } added)
            _objects.Add(signal.Path, added);
        else if (signal.Removed is { } removed)
            _objects.Remove(signal.Path, removed);
        else
            return;
        Collect(signal.Path);
        Look();
        Dirty();
    }

    void OnRadio(object? sender, RadioKind kind)
    {
        if (kind == RadioKind.Bluetooth)
            Dirty();
    }

    /// <summary>A device that the search heard is nearby.</summary>
    void Collect(string device)
    {
        if (!_collecting || !_objects.IsHeard(device) || _objects.IsPaired(device)
            || _objects.Adapter is not { } adapter || !device.StartsWith(adapter + "/", StringComparison.Ordinal))
            return;
        if (!_objects.IsNamed(device))
            _unnamed.Add(device);
        else if (!_found.Contains(device))
        {
            _unnamed.Remove(device);
            _found.Add(device);
        }
    }

    /// <summary>What a change means for the search and for pairings.</summary>
    void Look()
    {
        if (!IsOn)
        {
            // BlueZ ended them.
            EndSearchHere();
            Drop();
        }
        if (_question is { } question)
        {
            var device = question.Request.Device;
            if (!_objects.HasDevice(device) || (question.Request.Step == PairingStep.TypeCode && _objects.IsPaired(device)))
                Drop();
        }
        foreach (var (device, linked) in _allowed.ToList())
        {
            if (_objects.HasDevice(device) && _objects.IsPaired(device))
            {
                _allowed.Remove(device);
                Report("a device that asked is paired");
                _ = TrustAsync(device);
            }
            else if (!_objects.HasDevice(device) || (linked && !_objects.IsLinked(device)))
            {
                _allowed.Remove(device);
                Report("a device that asked is not paired");
            }
            else
                _allowed[device] = _objects.IsLinked(device);
        }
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
            Flush();
        });
    }

    void Flush()
    {
        if (_ready)
            Publish(Read());
    }

    bool IsOn => _objects.Adapter is { } adapter && _objects.IsOn(adapter);

    BluetoothState Read()
    {
        var adapter = _objects.Adapter;
        if (adapter is null && _radios?.Has(RadioKind.Bluetooth) != true)
            return BluetoothState.None;
        var state = new BluetoothState { Available = true, SwitchedOff = _radios?.IsHeld(RadioKind.Bluetooth) == true };
        if (adapter is null)
            return state;
        var on = _objects.IsOn(adapter);
        return state with
        {
            On = on,
            Name = _objects.NameOf(adapter),
            Visible = on && _objects.IsVisible(adapter),
            Searching = _searching,
            Unnamed = _unnamed.Count,
            Request = _question?.Request,
            Devices =
            [
                .. _objects.Devices(adapter).Where(_objects.IsPaired).Select(d => _objects.Read(d, WorkOf(d)))
                    .OrderByDescending(d => d.Connected).ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(d => d.Id, StringComparer.Ordinal),
                .. ReadNearby(),
            ],
        };
    }

    IEnumerable<BluetoothDevice> ReadNearby()
    {
        // One that is being paired stays, also when it was not found by a search.
        var others = _work.Keys.Concat(_allowed.Keys);
        if (_question is { } question)
            others = others.Append(question.Request.Device);
        foreach (var device in _found.Concat(others).Distinct())
        {
            if (_objects.HasDevice(device))
            {
                if (_objects.IsPaired(device))
                    continue;
                _seen[device] = _objects.Read(device, WorkOf(device));
            }
            if (_seen.TryGetValue(device, out var seen))
                yield return seen with { Work = WorkOf(device) };
        }
    }

    BluetoothWork WorkOf(string device) =>
        _work.TryGetValue(device, out var working) ? working.Kind
        : _allowed.ContainsKey(device) || _question?.Request.Device == device ? BluetoothWork.Pairing
        : BluetoothWork.None;

    // ---- On, off, and visible ----

    /// <summary>Turns Bluetooth on or off, also for the next start where the radio switch can.</summary>
    /// <param name="on">On.</param>
    public Task<bool> SetOnAsync(bool on) => Here(async () =>
    {
        if (!_ready)
            return false;
        var switched = _radios?.Set(RadioKind.Bluetooth, on) == true;
        if (!on)
            return switched || await SetAsync("turn Bluetooth off", "Powered", static (ref MessageWriter w) => w.WriteVariantBool(false));
        if (_radios?.IsHeld(RadioKind.Bluetooth) == true)
        {
            Report("cannot turn Bluetooth on: a switch holds it off");
            return false;
        }
        // After the switch, the adapter needs a moment, or has to come back.
        var until = DateTime.UtcNow + _callTimeout;
        while (true)
        {
            Failure? problem = null;
            if (_objects.Adapter is { } adapter)
            {
                if (_objects.IsOn(adapter))
                    return true;
                problem = await TrySetAsync(adapter, "Powered", static (ref MessageWriter w) => w.WriteVariantBool(true));
                if (problem is null)
                    return true;
            }
            if (_disposed || !_ready || DateTime.UtcNow > until)
            {
                Report($"cannot turn Bluetooth on: {problem?.ToString() ?? "no adapter"}");
                return false;
            }
            await Task.Delay(200);
        }
    });

    /// <summary>
    /// Whether other devices can find this computer. It ends by itself after
    /// three minutes, and when Bluetooth is turned off.
    /// </summary>
    /// <param name="on">Visible.</param>
    public Task<bool> SetVisibleAsync(bool on) => Here(async () =>
    {
        if (!IsOn)
            return false;
        if (on && !await SetAsync("limit how long it is visible", "DiscoverableTimeout", static (ref MessageWriter w) => w.WriteVariantUInt32(VisibleSeconds)))
            return false;
        return await SetAsync("change whether it is visible", "Discoverable", (ref MessageWriter w) => w.WriteVariantBool(on));
    });

    /// <summary>
    /// Whether devices may ask to be paired, which then arrives as
    /// <see cref="BluetoothState.Request"/>. Otherwise they are refused
    /// without a word, as from the start. A pairing that is asked for here
    /// needs none of this.
    /// </summary>
    /// <param name="accept">They may.</param>
    public Task AcceptRequestsAsync(bool accept) => Here(async () =>
    {
        _accept = accept;
        if (!accept && _question is { Request.Incoming: true })
        {
            Drop();
            Dirty();
        }
        return !accept || !_ready || await OfferAsync();
    });

    /// <summary>Devices' own questions come here, also when another program answers pairings.</summary>
    async Task<bool> OfferAsync()
    {
        var problem = await TryAsync(BluetoothObjects.Root, BluetoothObjects.ManagerInterface, "RequestDefaultAgent", "o",
            static (ref MessageWriter w) => w.WriteObjectPath(PairingAgent.ObjectPath), _callTimeout);
        if (problem is not null)
            Report($"cannot answer devices that ask: {problem}");
        return problem is null;
    }

    // ---- Searching ----

    /// <summary>
    /// Looks for devices for half a minute; what it finds arrives as
    /// changes, and stays until the next search or <see cref="EndSearchAsync"/>.
    /// False while a device is being paired or connected.
    /// </summary>
    public Task<bool> SearchAsync() => Here(async () =>
    {
        if (!IsOn)
            return false;
        if (_searching)
            return true;
        // It would get in the way of a device that is being connected.
        if (_work.Count > 0)
            return false;
        _found.Clear();
        _seen.Clear();
        _unnamed.Clear();
        _collecting = true;
        // Another program may be searching already.
        foreach (var device in _objects.Devices(_objects.Adapter!).ToList())
            Collect(device);
        return await StartDiscoveryAsync();
    });

    /// <summary>Ends the search, and forgets what it found: nobody looks anymore.</summary>
    public Task EndSearchAsync() => Here(async () =>
    {
        _collecting = false;
        _found.Clear();
        _unnamed.Clear();
        Dirty();
        if (!_finding)
            await StopDiscoveryAsync();
        return true;
    });

    async Task<bool> StartDiscoveryAsync()
    {
        if (_searching)
            return true;
        if (_objects.Adapter is not { } adapter)
            return false;
        _searching = true;
        var search = ++_search;
        Dirty();
        var problem = await TryAsync(adapter, BluetoothObjects.AdapterInterface, "StartDiscovery", null, null, _callTimeout);
        if (search != _search)
        {
            // Ended meanwhile, perhaps before BlueZ heard of it.
            if (problem is null && !_searching)
                await TryAsync(adapter, BluetoothObjects.AdapterInterface, "StopDiscovery", null, null, _callTimeout);
            return false;
        }
        if (problem is not null and not { Name: "InProgress" })
        {
            Report($"cannot search: {problem}");
            _searching = false;
            _search++;
            Dirty();
            return false;
        }
        _ = StopLaterAsync(search);
        return true;
    }

    async Task StopLaterAsync(int search)
    {
        await Task.Delay(_searchTime);
        if (search == _search && !_disposed)
            await StopDiscoveryAsync();
    }

    async Task StopDiscoveryAsync()
    {
        if (!_searching)
            return;
        _searching = false;
        _search++;
        Dirty();
        if (_objects.Adapter is { } adapter)
            await TryAsync(adapter, BluetoothObjects.AdapterInterface, "StopDiscovery", null, null, _callTimeout);
    }

    /// <summary>The search is over without a call: Bluetooth is off, or BlueZ is gone.</summary>
    void EndSearchHere()
    {
        if (_searching)
            _search++;
        _searching = false;
        _collecting = false;
        _found.Clear();
        _seen.Clear();
        _unnamed.Clear();
    }

    // ---- Pairing ----

    sealed class Working(BluetoothWork kind)
    {
        public BluetoothWork Kind { get; set; } = kind;

        public bool Canceled { get; set; }
    }

    /// <summary>A pairing that was asked for here.</summary>
    sealed class Pairing(string device)
    {
        public string Device { get; } = device;

        /// <summary>The user gave it up.</summary>
        public TaskCompletionSource Stop { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<BluetoothResult> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>The device wants a PIN typed here.</summary>
        public bool WantsPin { get; set; }

        public bool Canceled => Stop.Task.IsCompleted;
    }

    /// <summary>What the user is asked, and BlueZ's call that waits for it, if one does.</summary>
    sealed record Question(PairingRequest Request, AgentCall? Call);

    /// <summary>
    /// Pairs a device that was found, and connects it. What the user has to
    /// do for it arrives as <see cref="BluetoothState.Request"/>. A pairing
    /// of another device is given up.
    /// </summary>
    /// <param name="device">The device's <see cref="BluetoothDevice.Id"/>.</param>
    public Task<BluetoothResult> PairAsync(string device) => Here(async () =>
    {
        while (_pairing is { } other)
        {
            if (other.Device == device && !other.Canceled)
                return await other.Done.Task;
            Cancel(other);
            await other.Done.Task;
        }
        if (!IsOn || (!_objects.HasDevice(device) && !_seen.ContainsKey(device)))
            return BluetoothResult.NotFound;
        if (_work.ContainsKey(device))
            return BluetoothResult.Failed;
        var pairing = _pairing = new Pairing(device);
        var working = _work[device] = new Working(BluetoothWork.Pairing);
        Dirty();
        var result = BluetoothResult.Failed;
        try
        {
            result = await PairHereAsync(pairing, working);
            return result;
        }
        finally
        {
            _pairing = null;
            _work.Remove(device);
            if (_question?.Request.Device == device)
                Drop();
            Report($"pair: {result}");
            Dirty();
            pairing.Done.TrySetResult(result);
        }
    });

    async Task<BluetoothResult> PairHereAsync(Pairing pairing, Working working)
    {
        var device = pairing.Device;
        if (!_objects.HasDevice(device) && !await FindAgainAsync(pairing))
            return pairing.Canceled ? BluetoothResult.Canceled : BluetoothResult.NotFound;
        // Searching gets in the way of the link.
        await StopDiscoveryAsync();
        if (pairing.Canceled)
            return BluetoothResult.Canceled;
        var asking = TryAsync(device, BluetoothObjects.DeviceInterface, "Pair", null, null, _pairTimeout);
        await Task.WhenAny(asking, pairing.Stop.Task);
        if (!asking.IsCompleted)
        {
            // Unknown to BlueZ if it did not get that far; then the link's end ends it.
            if (await TryAsync(device, BluetoothObjects.DeviceInterface, "CancelPairing", null, null, _callTimeout) is not null)
                await TryAsync(device, BluetoothObjects.DeviceInterface, "Disconnect", null, null, _callTimeout);
            await Task.WhenAny(asking, Task.Delay(_callTimeout));
        }
        if (pairing.Canceled)
        {
            // Given up means not paired, also when it was through already.
            if (asking.IsCompleted && await asking is null)
                await RemoveAsync(device);
            return BluetoothResult.Canceled;
        }
        var problem = await asking;
        if (problem is { TimedOut: true })
            await TryAsync(device, BluetoothObjects.DeviceInterface, "CancelPairing", null, null, _callTimeout);
        if (problem is not null and not { Name: "AlreadyExists" })
        {
            Report($"cannot pair: {problem}");
            return pairing.WantsPin ? BluetoothResult.NotSupported : Explain(problem);
        }
        await TrustAsync(device);
        working.Kind = BluetoothWork.Connecting;
        if (_question?.Request.Device == device)
            Drop();
        Dirty();
        // Many devices connect by themselves now, and some never do, such as
        // a phone without anything this computer uses. They are paired anyway.
        if (await TryAsync(device, BluetoothObjects.DeviceInterface, "Connect", null, null, _pairTimeout) is { } later and not { Name: "AlreadyConnected" or "InProgress" })
            Report($"paired, but cannot connect: {later}");
        return BluetoothResult.Done;
    }

    /// <summary>BlueZ dropped the device since the search: looks for it once more.</summary>
    async Task<bool> FindAgainAsync(Pairing pairing)
    {
        _finding = true;
        try
        {
            if (!await StartDiscoveryAsync())
                return false;
            while (_searching && !pairing.Canceled && !_disposed)
            {
                if (_objects.HasDevice(pairing.Device))
                    return true;
                await Task.WhenAny(pairing.Stop.Task, Task.Delay(100));
            }
            return !pairing.Canceled && _objects.HasDevice(pairing.Device);
        }
        finally
        {
            _finding = false;
            if (pairing.Canceled || !_collecting)
                await StopDiscoveryAsync();
        }
    }

    /// <summary>Gives up the pairing that was asked for here, if any.</summary>
    public Task CancelPairingAsync() => Here(() =>
    {
        if (_pairing is not { } pairing)
            return Task.FromResult(false);
        Cancel(pairing);
        return Task.FromResult(true);
    });

    void Cancel(Pairing pairing)
    {
        pairing.Stop.TrySetResult();
        if (_question?.Request.Device == pairing.Device)
            Drop();
        Dirty();
    }

    /// <summary>
    /// Answers <see cref="BluetoothState.Request"/>. No also gives up a
    /// pairing that was asked for here. False when it is not asked anymore.
    /// </summary>
    /// <param name="request">The one that is answered.</param>
    /// <param name="yes">The codes match, or the device is allowed.</param>
    public Task<bool> AnswerAsync(PairingRequest request, bool yes) => Here(async () =>
    {
        // The number of digits typed may have changed since.
        if (_question is not { } question || question.Request with { Typed = 0 } != request with { Typed = 0 } || (yes && question.Call is null))
            return false;
        if (yes)
        {
            _question = null;
            if (request.Incoming)
                _allowed[request.Device] = _objects.IsLinked(request.Device);
            question.Call!.Reply(true);
            Dirty();
            return true;
        }
        if (_pairing is { } pairing && pairing.Device == request.Device)
        {
            Cancel(pairing);
            return true;
        }
        Drop();
        Dirty();
        if (question.Call is null)
            await TryAsync(request.Device, BluetoothObjects.DeviceInterface, "Disconnect", null, null, _callTimeout);
        return true;
    });

    /// <summary>Takes the question back; BlueZ hears no.</summary>
    void Drop()
    {
        var question = _question;
        _question = null;
        question?.Call?.Reply(false);
    }

    /// <summary>BlueZ asks its agent, on the context.</summary>
    void Asked(AgentCall call)
    {
        var own = _pairing is { } pairing && pairing.Device == call.Device ? pairing : null;
        switch (call.Member)
        {
            case "Cancel":
                Drop();
                Dirty();
                call.Reply(true);
                return;
            case "Release":
                call.Reply(true);
                return;
            case "AuthorizeService":
                // Paired is allowed: the user did that.
                call.Reply(own is { Canceled: false } || (_objects.HasDevice(call.Device) && _objects.IsPaired(call.Device)));
                return;
            case "RequestPinCode" or "RequestPasskey":
                own?.WantsPin = true;
                Report("a device wants a PIN typed here, which is not supported");
                call.Reply(false);
                return;
            case "RequestAuthorization" when own is not null:
                call.Reply(!own.Canceled);
                return;
        }
        var step = call.Member switch
        {
            "RequestConfirmation" => PairingStep.CompareCode,
            "RequestAuthorization" => PairingStep.Allow,
            _ => PairingStep.TypeCode,
        };
        var mayAsk = own is not null ? !own.Canceled : _accept && _pairing is null && _objects.HasDevice(call.Device) && IsOn;
        // One question at a time; a code that is shown is updated.
        if (!mayAsk || (_question is { } open && (open.Request.Device != call.Device || open.Call is not null)))
        {
            if (own is null)
                Report("refused a device that asked to be paired");
            call.Reply(false);
            return;
        }
        var device = _objects.HasDevice(call.Device) ? _objects.Read(call.Device, BluetoothWork.Pairing) : _seen.GetValueOrDefault(call.Device);
        var request = new PairingRequest(call.Device, device?.Name ?? "", device?.Kind ?? BluetoothDeviceKind.Other, step, call.Code, call.Typed, own is null);
        if (step == PairingStep.TypeCode)
        {
            _question = new Question(request, null);
            call.Reply(true);
        }
        else
            _question = new Question(request, call);
        if (call.Typed == 0)
            Report($"asked to pair: {step}{(own is null ? ", by the device" : "")}");
        Dirty();
    }

    /// <summary>Lets a paired device connect by itself.</summary>
    async Task TrustAsync(string device)
    {
        if (await TryPropertyAsync(device, BluetoothObjects.DeviceInterface, "Trusted", static (ref MessageWriter w) => w.WriteVariantBool(true)) is { } problem)
            Report($"cannot trust a device: {problem}");
    }

    // ---- Paired devices ----

    /// <summary>Connects a paired device.</summary>
    /// <param name="device">The device's <see cref="BluetoothDevice.Id"/>.</param>
    public Task<BluetoothResult> ConnectAsync(string device) => Here(async () =>
    {
        if (!IsOn || !_objects.HasDevice(device))
            return BluetoothResult.NotFound;
        if (_work.ContainsKey(device))
            return BluetoothResult.Failed;
        var working = _work[device] = new Working(BluetoothWork.Connecting);
        Dirty();
        try
        {
            await StopDiscoveryAsync();
            var problem = working.Canceled ? null : await TryAsync(device, BluetoothObjects.DeviceInterface, "Connect", null, null, _pairTimeout);
            var result = working.Canceled ? BluetoothResult.Canceled
                : problem is null or { Name: "AlreadyConnected" } ? BluetoothResult.Done
                : Explain(problem);
            Report($"connect: {result}{(problem is null ? "" : $" ({problem})")}");
            return result;
        }
        finally
        {
            _work.Remove(device);
            Dirty();
        }
    });

    /// <summary>Disconnects a device, or gives up connecting it. It stays paired.</summary>
    /// <param name="device">The device's <see cref="BluetoothDevice.Id"/>.</param>
    public Task<bool> DisconnectAsync(string device) => Here(async () =>
    {
        if (!_objects.HasDevice(device))
            return false;
        var connecting = _work.GetValueOrDefault(device);
        if (connecting is { Kind: not BluetoothWork.Connecting })
            return false;
        connecting?.Canceled = true;
        if (connecting is null)
            _work[device] = new Working(BluetoothWork.Disconnecting);
        Dirty();
        try
        {
            var problem = await TryAsync(device, BluetoothObjects.DeviceInterface, "Disconnect", null, null, _callTimeout);
            if (problem is null or { Name: "NotConnected" })
                return true;
            Report($"cannot disconnect: {problem}");
            return false;
        }
        finally
        {
            if (connecting is null)
                _work.Remove(device);
            Dirty();
        }
    });

    /// <summary>Forgets a paired device, and disconnects it.</summary>
    /// <param name="device">The device's <see cref="BluetoothDevice.Id"/>.</param>
    public Task<bool> ForgetAsync(string device) => Here(async () => _objects.HasDevice(device) && await RemoveAsync(device));

    async Task<bool> RemoveAsync(string device)
    {
        if (_objects.Adapter is not { } adapter)
            return false;
        var problem = await TryAsync(adapter, BluetoothObjects.AdapterInterface, "RemoveDevice", "o", (ref MessageWriter w) => w.WriteObjectPath(device), _callTimeout);
        if (problem is not null)
            Report($"cannot forget a device: {problem}");
        return problem is null;
    }

    /// <summary>BlueZ's errors, as far as they help the user.</summary>
    static BluetoothResult Explain(Failure problem) => problem switch
    {
        { TimedOut: true } or { Name: "AuthenticationTimeout" or "ConnectionAttemptFailed" } => BluetoothResult.NoAnswer,
        { Name: "AuthenticationFailed" or "AuthenticationRejected" or "AuthenticationCanceled" } => BluetoothResult.Refused,
        { Name: "DoesNotExist" or "NotReady" or "UnknownObject" } => BluetoothResult.NotFound,
        { Name: "BREDR.ProfileUnavailable" or "NotSupported" or "NotAvailable" } => BluetoothResult.NotSupported,
        { Detail: "br-connection-page-timeout" or "br-connection-timeout" or "le-connection-timeout" or "le-connection-abort-by-local" } => BluetoothResult.NoAnswer,
        { Detail: "br-connection-key-missing" or "le-connection-key-missing" } => BluetoothResult.Forgotten,
        { Detail: "br-connection-refused" or "le-connection-refused" } => BluetoothResult.Refused,
        _ => BluetoothResult.Failed,
    };

    // ---- Shared ----

    delegate void Write(ref MessageWriter writer);

    /// <summary>Why a call failed: the error's last part, and BlueZ's own word for it.</summary>
    sealed record Failure(string Name, string Detail, bool TimedOut = false)
    {
        public static Failure Of(DBusErrorReplyException e)
        {
            var name = e.ErrorName;
            foreach (var prefix in new[] { BluetoothObjects.Name + ".Error.", "org.freedesktop.DBus.Error." })
            {
                if (name.StartsWith(prefix, StringComparison.Ordinal))
                    name = name[prefix.Length..];
            }
            // Only words such as "br-connection-page-timeout": other text can
            // have a device's address in it, and this is logged.
            var detail = e.ErrorMessage ?? "";
            return new(name, detail.Length < 60 && detail.All(c => char.IsAsciiLetterLower(c) || c == '-') ? detail : "");
        }

        public override string ToString() => Detail.Length > 0 ? $"{Name}, {Detail}" : Name;
    }

    /// <summary>A call to BlueZ without a result: null, or why it failed.</summary>
    async Task<Failure?> TryAsync(string path, string name, string member, string? signature, Write? write, TimeSpan limit)
    {
        if (_connection is null || _disposed)
            return new Failure("no connection", "");
        var done = await Calls.Run(async () =>
        {
            try
            {
                await CallAsync(BluetoothObjects.Name, path, name, member, signature, write, static _ => true).ConfigureAwait(false);
                return null;
            }
            catch (DBusErrorReplyException e)
            {
                return Failure.Of(e);
            }
        }, limit);
        return done.Outcome switch
        {
            CallOutcome.Ok => done.Value,
            CallOutcome.TimedOut => new Failure("no answer", "", TimedOut: true),
            _ => new Failure(done.Problem ?? "unknown", ""),
        };
    }

    Task<Failure?> TryPropertyAsync(string path, string name, string property, Write value) =>
        TryAsync(path, PropertiesInterface, "Set", "ssv", (ref MessageWriter w) =>
        {
            w.WriteString(name);
            w.WriteString(property);
            value(ref w);
        }, _callTimeout);

    Task<Failure?> TrySetAsync(string adapter, string property, Write value) => TryPropertyAsync(adapter, BluetoothObjects.AdapterInterface, property, value);

    async Task<bool> SetAsync(string what, string property, Write value)
    {
        if (_objects.Adapter is not { } adapter)
            return false;
        var problem = await TrySetAsync(adapter, property, value);
        if (problem is not null)
            Report($"cannot {what}: {problem}");
        return problem is null;
    }

    async Task<T> CallAsync<T>(string service, string path, string name, string member, string? signature, Write? write, Func<Message, T> read) =>
        await _connection!.CallMethodAsync(Prepare(service, path, name, member, signature, write),
            static (Message m, object? s) => ((Func<Message, T>)s!)(m), read).ConfigureAwait(false);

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
    void Publish(BluetoothState state)
    {
        if (state.Equals(State))
            return;
        State = state;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    void Report(string what) => _context.Post(_ => Diagnostic?.Invoke(this, Names.WithoutAddresses(what)), null);

    /// <summary>Disconnects from the bus, which ends a search and refuses what is asked. Devices stay as they are.</summary>
    public ValueTask DisposeAsync()
    {
        if (_disposed)
            return default;
        _disposed = true;
        if (_radios is not null)
            _radios.KindChanged -= OnRadio;
        _pairing?.Stop.TrySetResult();
        Drop();
        foreach (var s in _subscriptions)
            s.Dispose();
        _connection?.Dispose();
        _ownContext?.Dispose();
        return default;
    }
}
