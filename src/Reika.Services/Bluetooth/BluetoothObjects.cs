// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Tmds.DBus.Protocol;

namespace Reika.Services.Bluetooth;

using Interfaces = Dictionary<string, Dictionary<string, VariantValue>>;

/// <summary>
/// BlueZ's objects as last heard, and what they mean. Its values, and above
/// all the devices' own, are untrusted: one that is missing or of another
/// type is its default.
/// </summary>
sealed class BluetoothObjects
{
    public const string Name = "org.bluez", Root = "/org/bluez";
    public const string AdapterInterface = Name + ".Adapter1", DeviceInterface = Name + ".Device1", BatteryInterface = Name + ".Battery1";
    public const string ManagerInterface = Name + ".AgentManager1", AgentInterface = Name + ".Agent1";

    readonly Dictionary<string, Interfaces> _objects = [];

    public void Clear() => _objects.Clear();

    public void Add(string path, Interfaces interfaces)
    {
        if (!_objects.TryGetValue(path, out var known))
            _objects[path] = known = [];
        foreach (var (name, properties) in interfaces)
            known[name] = properties;
    }

    public void Remove(string path, IEnumerable<string> interfaces)
    {
        if (!_objects.TryGetValue(path, out var known))
            return;
        foreach (var name in interfaces)
            known.Remove(name);
        if (known.Count == 0)
            _objects.Remove(path);
    }

    public void Change(Signal signal)
    {
        // An object that was not announced (yet) comes whole later.
        if (!_objects.TryGetValue(signal.Path, out var known) || !known.TryGetValue(signal.Interface, out var properties))
            return;
        foreach (var (key, value) in signal.Changed!)
            properties[key] = value;
        // BlueZ says so of what is gone, such as the signal after a search.
        foreach (var key in signal.Invalidated)
            properties.Remove(key);
    }

    VariantValue? Get(string path, string name, string key) =>
        _objects.TryGetValue(path, out var known) && known.TryGetValue(name, out var properties) && properties.TryGetValue(key, out var value)
            ? value
            : default(VariantValue?);

    string Text(string path, string name, string key) => Get(path, name, key) is { Type: VariantValueType.String } v ? v.GetString() : "";

    bool Flag(string path, string name, string key) => Get(path, name, key) is { Type: VariantValueType.Bool } v && v.GetBool();

    /// <summary>The adapter that is used: one that is on, if there are more.</summary>
    public string? Adapter => _objects.Where(o => o.Value.ContainsKey(AdapterInterface)).Select(o => o.Key)
        .OrderByDescending(IsOn).ThenBy(a => a, StringComparer.Ordinal).FirstOrDefault();

    public bool IsOn(string adapter) => Flag(adapter, AdapterInterface, "Powered");

    public bool IsVisible(string adapter) => Flag(adapter, AdapterInterface, "Discoverable");

    public string NameOf(string adapter) => Names.Clean(Text(adapter, AdapterInterface, "Alias"));

    public bool HasDevice(string device) => _objects.TryGetValue(device, out var known) && known.ContainsKey(DeviceInterface);

    /// <summary>The devices of an adapter.</summary>
    public IEnumerable<string> Devices(string adapter) =>
        _objects.Where(o => o.Value.ContainsKey(DeviceInterface) && o.Key.StartsWith(adapter + "/", StringComparison.Ordinal)).Select(o => o.Key);

    /// <summary>
    /// Known to this computer. An old mouse can be in use without a
    /// pairing; then it is trusted.
    /// </summary>
    public bool IsPaired(string device) => Flag(device, DeviceInterface, "Paired") || Flag(device, DeviceInterface, "Trusted");

    /// <summary>The link is there, which it also is while pairing.</summary>
    public bool IsLinked(string device) => Flag(device, DeviceInterface, "Connected");

    /// <summary>A search heard it.</summary>
    public bool IsHeard(string device) => Get(device, DeviceInterface, "RSSI") is not null;

    /// <summary>It has a name of its own: without one, BlueZ gives its address as its alias.</summary>
    public bool IsNamed(string device)
    {
        var alias = Text(device, DeviceInterface, "Alias");
        return alias.Length > 0 && !alias.Equals(Text(device, DeviceInterface, "Address").Replace(':', '-'), StringComparison.OrdinalIgnoreCase);
    }

    public BluetoothDevice Read(string device, BluetoothWork work)
    {
        var paired = IsPaired(device);
        var alias = Text(device, DeviceInterface, "Alias");
        return new BluetoothDevice(device, Names.Clean(alias.Length > 0 ? alias : Text(device, DeviceInterface, "Address")),
            KindOf(Text(device, DeviceInterface, "Icon")), paired, paired && IsLinked(device),
            Get(device, BatteryInterface, "Percentage") is { Type: VariantValueType.Byte } battery ? Math.Min((int)battery.GetByte(), 100) : null, work);
    }

    /// <summary>BlueZ's icon names, which it makes from the device's class.</summary>
    internal static BluetoothDeviceKind KindOf(string icon) => icon switch
    {
        "input-mouse" => BluetoothDeviceKind.Mouse,
        "input-keyboard" => BluetoothDeviceKind.Keyboard,
        "audio-headset" or "audio-headphones" => BluetoothDeviceKind.Headphones,
        // Every other audio device, loudspeakers among them.
        "audio-card" or "audio-speakers" => BluetoothDeviceKind.Speaker,
        "phone" => BluetoothDeviceKind.Phone,
        "computer" => BluetoothDeviceKind.Computer,
        "input-gaming" => BluetoothDeviceKind.Gamepad,
        "input-tablet" => BluetoothDeviceKind.Tablet,
        _ => BluetoothDeviceKind.Other,
    };
}
