// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Reika.Services.Power.Proxies;
using Tmds.DBus.Protocol;

namespace Reika.Services.Power;

/// <summary>A battery's state, as UPower names it.</summary>
public enum ChargeState
{
    /// <summary>Not known.</summary>
    Unknown = 0,
    /// <summary>Charging.</summary>
    Charging = 1,
    /// <summary>Running on it.</summary>
    Discharging = 2,
    /// <summary>Empty.</summary>
    Empty = 3,
    /// <summary>Full.</summary>
    Full = 4,
    /// <summary>On power, waiting to charge.</summary>
    PendingCharge = 5,
    /// <summary>Waiting to discharge.</summary>
    PendingDischarge = 6,
}

/// <summary>What kind of device a battery is in, as UPower numbers them (the ones the applet names).</summary>
public enum PowerDeviceKind
{
    /// <summary>Anything else.</summary>
    Other = 0,
    /// <summary>The computer's own battery.</summary>
    Battery = 2,
    /// <summary>A mouse.</summary>
    Mouse = 5,
    /// <summary>A keyboard.</summary>
    Keyboard = 6,
    /// <summary>A phone.</summary>
    Phone = 8,
    /// <summary>A game controller.</summary>
    GamingInput = 12,
    /// <summary>A pen.</summary>
    Pen = 13,
    /// <summary>A touchpad.</summary>
    Touchpad = 14,
    /// <summary>A headset.</summary>
    Headset = 17,
    /// <summary>Speakers.</summary>
    Speakers = 18,
    /// <summary>Headphones.</summary>
    Headphones = 19,
}

/// <summary>The computer's battery: charge in percent, state, and the estimates UPower gives (null when it gives none).</summary>
public sealed record BatteryStatus(int Percent, ChargeState State, TimeSpan? TimeToFull, TimeSpan? TimeToEmpty);

/// <summary>A connected device's battery, such as a mouse's.</summary>
public sealed record PowerDevice(string Path, string Name, PowerDeviceKind Kind, int Percent);

/// <summary>
/// The battery's charge limit (UPower 1.90 and later, where the battery
/// supports one): charging stops at <paramref name="End"/> percent while it is
/// on, and starts again below <paramref name="Start"/>.
/// </summary>
public sealed record ChargeLimit(bool Enabled, int Start, int End);

/// <summary>Everything the power service knows, at one moment.</summary>
public sealed record PowerState
{
    /// <summary>Nothing known.</summary>
    public static PowerState None { get; } = new();

    /// <summary>The computer's battery; null on a computer without one.</summary>
    public BatteryStatus? Battery { get; init; }

    /// <summary>Running on the battery.</summary>
    public bool OnBattery { get; init; }

    /// <summary>Other devices with a battery.</summary>
    public IReadOnlyList<PowerDevice> Devices { get; init; } = [];

    /// <summary>The power profiles power-profiles-daemon offers (<c>power-saver</c>, <c>balanced</c>, <c>performance</c>); empty without it.</summary>
    public IReadOnlyList<string> Profiles { get; init; } = [];

    /// <summary>The active profile, or empty.</summary>
    public string Profile { get; init; } = "";

    /// <summary>Why performance is held back (such as <c>lap-detected</c>), or empty.</summary>
    public string PerformanceDegraded { get; init; } = "";

    /// <summary>The keyboard backlight in percent; null without one.</summary>
    public int? Keyboard { get; init; }

    /// <summary>The keyboard backlight's steps (its maximum); 0 without one.</summary>
    public int KeyboardSteps { get; init; }

    /// <summary>Sleep and idle are blocked by this service's own inhibitor.</summary>
    public bool SleepBlocked { get; init; }

    /// <summary>The computer has a lid (a laptop).</summary>
    public bool HasLid { get; init; }

    /// <summary>The computer's battery's charge limit; null where it has none.</summary>
    public ChargeLimit? ChargeLimit { get; init; }

    /// <summary>The same in every part.</summary>
    public bool Equals(PowerState? other) =>
        other is not null && Battery == other.Battery && OnBattery == other.OnBattery && Profile == other.Profile
        && PerformanceDegraded == other.PerformanceDegraded && Keyboard == other.Keyboard && KeyboardSteps == other.KeyboardSteps
        && SleepBlocked == other.SleepBlocked && HasLid == other.HasLid && ChargeLimit == other.ChargeLimit && Devices.SequenceEqual(other.Devices) && Profiles.SequenceEqual(other.Profiles);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Battery, OnBattery, Profile, Keyboard, SleepBlocked, Devices.Count);
}

/// <summary>
/// Battery, power profile, keyboard backlight, screen brightness, and a
/// sleep inhibitor, through UPower, power-profiles-daemon, and logind on
/// the system bus. Each is optional: a part whose service is missing stays
/// empty. Events are raised on the context given to the constructor.
/// </summary>
public sealed class PowerService : IAsyncDisposable
{
    const string UPowerName = "org.freedesktop.UPower", UPowerPath = "/org/freedesktop/UPower";
    const string KeyboardPath = "/org/freedesktop/UPower/KbdBacklight";
    const string ProfilesName = "net.hadess.PowerProfiles", ProfilesPath = "/net/hadess/PowerProfiles";
    const string LoginName = "org.freedesktop.login1", LoginPath = "/org/freedesktop/login1";
    const string SessionPath = "/org/freedesktop/login1/session/auto";
    const uint LinePower = 1;

    readonly string? _address;
    readonly SynchronizationContext _context;
    readonly SerialContext? _ownContext;
    readonly TimeSpan _callTimeout;
    readonly List<IDisposable> _subscriptions = [];
    readonly Dictionary<string, IDisposable> _deviceWatches = [];
    readonly Dictionary<string, PowerDevice> _devices = [];
    DBusConnection? _connection;
    ObjectPath _display;
    KbdBacklight? _keyboard;
    // The battery whose charge limit is offered.
    ObjectPath? _chargeBattery;
    PowerProfiles? _profiles;
    System.Runtime.InteropServices.SafeHandle? _inhibitor;
    bool _disposed;

    /// <summary>A service; it starts with <see cref="StartAsync"/>.</summary>
    /// <param name="busAddress">The system bus; null for the machine's.</param>
    /// <param name="context">Where events are raised: the UI thread's context. Without one, a thread of its own.</param>
    /// <param name="callTimeout">How long a call may take; 5 s by default.</param>
    public PowerService(string? busAddress = null, SynchronizationContext? context = null, TimeSpan? callTimeout = null)
    {
        _address = busAddress;
        _callTimeout = callTimeout ?? TimeSpan.FromSeconds(5);
        if (context is null)
        {
            _ownContext = new SerialContext("power service", e => Report($"unexpected failure: {e}"));
            context = _ownContext;
        }
        _context = context;
    }

    /// <summary>Everything as last heard; read on the context.</summary>
    public PowerState State { get; private set; } = PowerState.None;

    /// <summary>Something changed.</summary>
    public event EventHandler? Changed;

    /// <summary>What happened, in English, for logs.</summary>
    public event EventHandler<string>? Diagnostic;

    /// <summary>Connects and reads everything. False when the bus cannot be reached.</summary>
    public async Task<bool> StartAsync()
    {
        var connection = new DBusConnection(_address ?? DBusAddress.System ?? "unix:path=/run/dbus/system_bus_socket");
        var connected = await Calls.Run(async () => await connection.ConnectAsync(), _callTimeout);
        if (!connected.Ok)
        {
            Report($"cannot reach the system bus: {connected.Problem}");
            connection.Dispose();
            return false;
        }
        _connection = connection;
        await Task.WhenAll(StartBatteryAsync(), StartKeyboardAsync(), StartProfilesAsync());
        return true;
    }

    // ---- UPower ----

    async Task StartBatteryAsync()
    {
        var upower = new UPower(_connection!, UPowerName, UPowerPath);
        var display = await Calls.Run(upower.GetDisplayDeviceAsync, _callTimeout);
        if (!display.Ok)
        {
            Report($"no UPower: {display.Problem}");
            return;
        }
        _display = display.Value;
        await Watch(async () => await upower.WatchDeviceAddedAsync((ObjectPath path) => { _ = AddDeviceAsync(path); }, emitOnCapturedContext: false));
        await Watch(async () => await upower.WatchDeviceRemovedAsync(path => Post(() => RemoveDevice(path)), emitOnCapturedContext: false));
        await Watch(async () => await upower.WatchPropertiesChangedAsync((IChangedUPowerProperties changed) => { _ = ReadOnBatteryAsync(upower); }, emitOnCapturedContext: false));
        await ReadOnBatteryAsync(upower);
        var lid = await Calls.Run(upower.GetLidIsPresentAsync, _callTimeout);
        if (lid.Ok)
            Post(() => Publish(State with { HasLid = lid.Value }));
        await AddDeviceAsync(_display);
        var devices = await Calls.Run(upower.EnumerateDevicesAsync, _callTimeout);
        if (devices.Ok)
            foreach (var path in devices.Value!)
                await AddDeviceAsync(path);
    }

    async Task ReadOnBatteryAsync(UPower upower)
    {
        var onBattery = await Calls.Run(upower.GetOnBatteryAsync, _callTimeout);
        if (onBattery.Ok)
            Post(() => Publish(State with { OnBattery = onBattery.Value }));
    }

    async Task AddDeviceAsync(ObjectPath path)
    {
        var key = path.ToString();
        if (_disposed || _deviceWatches.ContainsKey(key))
            return;
        var device = new Device(_connection!, UPowerName, path);
        var watch = await Calls.Run(async () => await device.WatchPropertiesChangedAsync((IChangedDeviceProperties changed) => { _ = ReadDeviceAsync(device, path); }, emitOnCapturedContext: false), _callTimeout);
        if (watch.Ok)
        {
            lock (_deviceWatches)
                _deviceWatches[key] = watch.Value!;
        }
        await ReadDeviceAsync(device, path);
    }

    async Task ReadDeviceAsync(Device device, ObjectPath path)
    {
        var read = await Calls.Run(device.GetPropertiesAsync, _callTimeout);
        if (!read.Ok)
        {
            Report($"cannot read {path}: {read.Problem}");
            return;
        }
        var p = read.Value!;
        var percent = (int)Math.Round(Math.Clamp(p.Percentage, 0, 100));
        if (path == _display)
        {
            // The display device: the computer's battery, if it has one.
            var battery = p.IsPresent && p.Type == (uint)PowerDeviceKind.Battery
                ? new BatteryStatus(percent, (ChargeState)Math.Min(p.State, 6u), Seconds(p.TimeToFull), Seconds(p.TimeToEmpty))
                : null;
            Post(() => Publish(State with { Battery = battery }));
            return;
        }
        // The computer's own battery: its charge limit, where it has one.
        if (p.PowerSupply && p.Type == (uint)PowerDeviceKind.Battery && p.IsPresent && (_chargeBattery is null || _chargeBattery == path))
        {
            var limit = p.ChargeThresholdSupported
                ? new ChargeLimit(p.ChargeThresholdEnabled, (int)p.ChargeStartThreshold, (int)p.ChargeEndThreshold)
                : null;
            if (limit is not null)
                _chargeBattery = path;
            Post(() => Publish(State with { ChargeLimit = limit }));
            // Still watched, for its limit; its level is in the display device.
            if (limit is not null)
                return;
        }
        // The computer's own batteries are in the display device already; line power has no level.
        if (p.PowerSupply || p.Type == LinePower || p.Type == (uint)PowerDeviceKind.Battery || !p.IsPresent && p.Percentage <= 0)
        {
            Post(() => RemoveDevice(path));
            return;
        }
        var name = p.Model.Length > 0 ? p.Model : p.Vendor.Length > 0 ? p.Vendor : p.NativePath;
        var kind = Enum.IsDefined(typeof(PowerDeviceKind), (int)p.Type) ? (PowerDeviceKind)p.Type : PowerDeviceKind.Other;
        var powered = new PowerDevice(path.ToString(), name, kind, percent);
        Post(() =>
        {
            _devices[powered.Path] = powered;
            PublishDevices();
        });
    }

    static TimeSpan? Seconds(long seconds) => seconds > 0 ? TimeSpan.FromSeconds(seconds) : null;

    /// <summary>On the context.</summary>
    void RemoveDevice(ObjectPath path)
    {
        var key = path.ToString();
        lock (_deviceWatches)
        {
            if (_deviceWatches.Remove(key, out var watch))
                watch.Dispose();
        }
        if (_devices.Remove(key))
            PublishDevices();
    }

    void PublishDevices() =>
        Publish(State with { Devices = [.. _devices.Values.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)] });

    // ---- Keyboard backlight ----

    async Task StartKeyboardAsync()
    {
        var keyboard = new KbdBacklight(_connection!, UPowerName, KeyboardPath);
        var max = await Calls.Run(keyboard.GetMaxBrightnessAsync, _callTimeout);
        if (!max.Ok || max.Value <= 0)
            return;
        _keyboard = keyboard;
        var steps = max.Value;
        await Watch(async () => await keyboard.WatchBrightnessChangedAsync(value => Post(() => PublishKeyboard(value, steps)), emitOnCapturedContext: false));
        var now = await Calls.Run(keyboard.GetBrightnessAsync, _callTimeout);
        if (now.Ok)
            Post(() => PublishKeyboard(now.Value, steps));
    }

    void PublishKeyboard(int value, int steps) =>
        Publish(State with { Keyboard = (int)Math.Round(Math.Clamp(value, 0, steps) * 100.0 / steps), KeyboardSteps = steps });

    /// <summary>Sets the keyboard backlight, rounded to its nearest step.</summary>
    public async Task SetKeyboardAsync(int percent)
    {
        if (_keyboard is not { } keyboard || State.KeyboardSteps <= 0)
            return;
        var steps = State.KeyboardSteps;
        var value = (int)Math.Round(Math.Clamp(percent, 0, 100) * steps / 100.0);
        var set = await Calls.Run(() => keyboard.SetBrightnessAsync(value), _callTimeout);
        if (!set.Ok)
            Report($"cannot set the keyboard backlight: {set.Problem}");
        else
            // UPower sends BrightnessChanged only for changes it did not make.
            Post(() => PublishKeyboard(value, steps));
    }

    // ---- Power profiles ----

    async Task StartProfilesAsync()
    {
        var profiles = new PowerProfiles(_connection!, ProfilesName, ProfilesPath);
        if (!await ReadProfilesAsync(profiles))
            return;
        _profiles = profiles;
        await Watch(async () => await profiles.WatchPropertiesChangedAsync((IChangedPowerProfilesProperties changed) => { _ = ReadProfilesAsync(profiles); }, emitOnCapturedContext: false));
    }

    async Task<bool> ReadProfilesAsync(PowerProfiles profiles)
    {
        var read = await Calls.Run(profiles.GetPropertiesAsync, _callTimeout);
        if (!read.Ok)
        {
            Report($"no power profiles: {read.Problem}");
            return false;
        }
        var properties = read.Value!;
        var names = properties.Profiles
            .Select(p => p.TryGetValue("Profile", out var name) && name.Type == VariantValueType.String ? name.GetString() : "")
            .Where(n => n.Length > 0)
            .ToList();
        var active = properties.ActiveProfile;
        var degraded = properties.PerformanceDegraded;
        Post(() => Publish(State with { Profiles = names, Profile = active, PerformanceDegraded = degraded }));
        return true;
    }

    /// <summary>
    /// Turns the battery's charge limit on or off (polkit's
    /// <c>org.freedesktop.UPower.enable-charging-limit</c>, allowed for the
    /// active login). False where it cannot.
    /// </summary>
    public async Task<bool> SetChargeLimitAsync(bool enabled)
    {
        if (_connection is not { } connection || _chargeBattery is not { } path)
            return false;
        var device = new Device(connection, UPowerName, path);
        var set = await Calls.Run(() => device.EnableChargeThresholdAsync(enabled), _callTimeout);
        if (!set.Ok)
            Report($"cannot turn the charge limit {(enabled ? "on" : "off")}: {set.Problem}");
        return set.Ok;
    }

    /// <summary>Makes a profile the active one.</summary>
    public async Task SetProfileAsync(string profile)
    {
        if (_profiles is not { } profiles || !State.Profiles.Contains(profile))
            return;
        var set = await Calls.Run(() => profiles.SetActiveProfileAsync(profile), _callTimeout);
        if (!set.Ok)
            Report($"cannot set the power profile: {set.Problem}");
    }

    // ---- logind ----

    /// <summary>Sets a backlight's raw level through logind (no root needed for the session's own seat).</summary>
    public async Task<bool> SetBacklightAsync(string device, uint value, string subsystem = "backlight")
    {
        if (_connection is not { } connection)
            return false;
        var session = new Session(connection, LoginName, SessionPath);
        var set = await Calls.Run(() => session.SetBrightnessAsync(subsystem, device, value), _callTimeout);
        if (!set.Ok)
            Report($"cannot set {device}: {set.Problem}");
        return set.Ok;
    }

    /// <summary>
    /// Blocks or allows sleep and idle with logind's inhibitor lock, held
    /// until it is allowed again or this service ends.
    /// </summary>
    public async Task SetSleepBlockedAsync(bool blocked, string why = "Blocked from the power applet")
    {
        if (_connection is not { } connection)
            return;
        if (!blocked)
        {
            _inhibitor?.Dispose();
            _inhibitor = null;
            Post(() => Publish(State with { SleepBlocked = false }));
            return;
        }
        if (_inhibitor is not null)
            return;
        var manager = new Manager(connection, LoginName, LoginPath);
        var taken = await Calls.Run(() => manager.InhibitAsync("sleep:idle", "Reika", why, "block"), _callTimeout);
        if (!taken.Ok)
        {
            Report($"cannot block sleep: {taken.Problem}");
            return;
        }
        _inhibitor = taken.Value;
        Post(() => Publish(State with { SleepBlocked = true }));
    }

    // ---- Shared ----

    async Task Watch(Func<Task<IDisposable>> subscribe)
    {
        var watch = await Calls.Run(subscribe, _callTimeout);
        if (!watch.Ok)
        {
            Report($"cannot watch: {watch.Problem}");
            return;
        }
        lock (_subscriptions)
            _subscriptions.Add(watch.Value!);
    }

    void Post(Action act) => _context.Post(_ =>
    {
        if (!_disposed)
            act();
    }, null);

    /// <summary>On the context.</summary>
    void Publish(PowerState state)
    {
        if (state.Equals(State))
            return;
        State = state;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    void Report(string what) => _context.Post(_ => Diagnostic?.Invoke(this, Names.WithoutAddresses(what)), null);

    /// <summary>Lets the inhibitor go and disconnects.</summary>
    public ValueTask DisposeAsync()
    {
        if (_disposed)
            return default;
        _disposed = true;
        _inhibitor?.Dispose();
        lock (_subscriptions)
            foreach (var s in _subscriptions)
                s.Dispose();
        lock (_deviceWatches)
            foreach (var s in _deviceWatches.Values)
                s.Dispose();
        _connection?.Dispose();
        _ownContext?.Dispose();
        return default;
    }
}
