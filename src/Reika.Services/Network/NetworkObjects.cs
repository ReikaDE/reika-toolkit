// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Text;
using Tmds.DBus.Protocol;

namespace Reika.Services.Network;

using Properties = Dictionary<string, VariantValue>;
using Interfaces = Dictionary<string, Dictionary<string, VariantValue>>;

/// <summary>
/// NetworkManager's objects as last heard, and what they mean. Its values
/// are untrusted: one that is missing or of another type is its default.
/// </summary>
sealed class NetworkObjects
{
    public const string Name = "org.freedesktop.NetworkManager", Root = "/org/freedesktop/NetworkManager";
    public const string DeviceInterface = Name + ".Device", WirelessInterface = DeviceInterface + ".Wireless";
    public const string AccessPointInterface = Name + ".AccessPoint", ActiveInterface = Name + ".Connection.Active";
    public const string SettingsInterface = Name + ".Settings", SavedInterface = SettingsInterface + ".Connection";
    public const string WirelessSetting = "802-11-wireless", SecuritySetting = "802-11-wireless-security", WiredSetting = "802-3-ethernet";
    const string Ip4Interface = Name + ".IP4Config", Ip6Interface = Name + ".IP6Config";

    public const uint Activated = 2, Deactivated = 4;
    const uint Ethernet = 1, Wifi = 2, Infrastructure = 2;
    const uint Unmanaged = 10, Preparing = 40, DeviceActivated = 100;

    const uint Privacy = 0x1;
    const uint KeyPsk = 0x100, KeyEnterprise = 0x200, KeySae = 0x400, KeyOwe = 0x800, KeyEnterprise192 = 0x2000;

    readonly Dictionary<string, Interfaces> _objects = [];
    readonly Dictionary<string, Interfaces> _settings = [];

    public void Clear()
    {
        _objects.Clear();
        _settings.Clear();
    }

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
        if (known.Count > 0)
            return;
        _objects.Remove(path);
        _settings.Remove(path);
    }

    public void Change(string path, string name, Properties changed)
    {
        // An object that was not announced (yet) comes whole later.
        if (!_objects.TryGetValue(path, out var known) || !known.TryGetValue(name, out var properties))
            return;
        foreach (var (key, value) in changed)
            properties[key] = value;
    }

    /// <summary>What a saved connection says, without its secrets.</summary>
    public void SetSettings(string path, Interfaces settings)
    {
        if (Has(path, SavedInterface))
            _settings[path] = settings;
    }

    public bool Has(string path, string name) => _objects.TryGetValue(path, out var known) && known.ContainsKey(name);

    public IEnumerable<string> With(string name) => _objects.Where(o => o.Value.ContainsKey(name)).Select(o => o.Key);

    VariantValue? Get(string path, string name, string key) =>
        _objects.TryGetValue(path, out var known) && known.TryGetValue(name, out var properties) && properties.TryGetValue(key, out var value)
            ? value
            : default(VariantValue?);

    static uint Number(VariantValue? value) => value switch
    {
        { Type: VariantValueType.UInt32 } v => v.GetUInt32(),
        { Type: VariantValueType.Byte } v => v.GetByte(),
        _ => 0,
    };

    static string Text(VariantValue? value) => value is { Type: VariantValueType.String } v ? v.GetString() : "";

    static bool Flag(VariantValue? value, bool otherwise = false) => value is { Type: VariantValueType.Bool } v ? v.GetBool() : otherwise;

    static string Path(VariantValue? value) => value is { Type: VariantValueType.ObjectPath } v && v.GetObjectPathAsString() is not "/" and var path ? path : "";

    static byte[] Bytes(VariantValue? value) =>
        value is { Type: VariantValueType.Array, ItemType: VariantValueType.Byte } v ? v.GetArray<byte>() : [];

    public uint ActiveState(string active) => Number(Get(active, ActiveInterface, "State"));

    public string ActiveConnection(string device) => Path(Get(device, DeviceInterface, "ActiveConnection"));

    /// <summary>The Wi-Fi adapter: the connected one, if there are more.</summary>
    public string? WifiDevice => With(WirelessInterface)
        .Where(d => Number(Get(d, DeviceInterface, "State")) != Unmanaged)
        .OrderByDescending(d => Number(Get(d, DeviceInterface, "State")) is >= Preparing and <= DeviceActivated)
        .ThenBy(d => d, StringComparer.Ordinal)
        .FirstOrDefault();

    public static string NetworkId(byte[] ssid, WifiSecurity security) => $"{Convert.ToHexStringLower(ssid)}:{security}";

    /// <summary>
    /// A network's name for people: UTF-8 as nearly all are, or byte by
    /// byte; without characters that would break the text around it.
    /// </summary>
    public static string Show(byte[] ssid)
    {
        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(ssid);
        }
        catch (DecoderFallbackException)
        {
            text = Encoding.Latin1.GetString(ssid);
        }
        var shown = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            // Format characters can turn the direction of the text after them.
            if (Rune.IsControl(rune) || Rune.GetUnicodeCategory(rune) is System.Globalization.UnicodeCategory.Format
                or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator)
                shown.Append('\uFFFD');
            else
                shown.Append(rune.ToString());
        }
        return shown.ToString();
    }

    /// <summary>The access points of the adapter, each with its network.</summary>
    IEnumerable<AccessPoint> AccessPoints(string device)
    {
        if (Get(device, WirelessInterface, "AccessPoints") is not { Type: VariantValueType.Array, ItemType: VariantValueType.ObjectPath } paths)
            yield break;
        for (var i = 0; i < paths.Count; i++)
        {
            var path = paths.GetItem(i).GetObjectPathAsString();
            var ssid = Bytes(Get(path, AccessPointInterface, "Ssid"));
            // One that hides its name is joined by typing it.
            if (ssid.Length == 0 || ssid.All(b => b == 0) || Number(Get(path, AccessPointInterface, "Mode")) != Infrastructure)
                continue;
            var keys = Number(Get(path, AccessPointInterface, "WpaFlags")) | Number(Get(path, AccessPointInterface, "RsnFlags"));
            var secret = (Number(Get(path, AccessPointInterface, "Flags")) & Privacy) != 0;
            var (security, key) = keys switch
            {
                _ when (keys & KeyPsk) != 0 => (WifiSecurity.Password, "wpa-psk"),
                _ when (keys & KeySae) != 0 => (WifiSecurity.Password, "sae"),
                _ when (keys & (KeyEnterprise | KeyEnterprise192)) != 0 => (WifiSecurity.Enterprise, ""),
                _ when (keys & KeyOwe) != 0 => (WifiSecurity.Open, "owe"),
                _ => secret ? (WifiSecurity.Unsupported, "") : (WifiSecurity.Open, ""),
            };
            var strength = (int)Math.Min(Number(Get(path, AccessPointInterface, "Strength")), 100u);
            yield return new AccessPoint(path, ssid, security, key, strength);
        }
    }

    /// <summary>The strongest access point of a network in range.</summary>
    public AccessPoint? Strongest(string device, string network) =>
        AccessPoints(device).Where(a => a.Network == network).MaxBy(a => a.Strength);

    public Interfaces? Settings(string path) => _settings.GetValueOrDefault(path);

    static VariantValue? Setting(Interfaces settings, string name, string key) =>
        settings.TryGetValue(name, out var properties) && properties.TryGetValue(key, out var value) ? value : default(VariantValue?);

    static WifiSecurity SecurityOf(Interfaces settings) => Text(Setting(settings, SecuritySetting, "key-mgmt")) switch
    {
        "" => WifiSecurity.Open,
        "owe" => WifiSecurity.Open,
        "wpa-psk" or "sae" => WifiSecurity.Password,
        "none" => WifiSecurity.Unsupported,
        _ => WifiSecurity.Enterprise,
    };

    static string? NetworkOf(Interfaces settings) =>
        settings.ContainsKey(WirelessSetting) && Text(Setting(settings, WirelessSetting, "mode")) is "" or "infrastructure"
            ? NetworkId(Bytes(Setting(settings, WirelessSetting, "ssid")), SecurityOf(settings))
            : null;

    /// <summary>The saved connection for a network: the one used last, if there are more.</summary>
    public string? SavedFor(string network) => _settings
        .Where(s => NetworkOf(s.Value) == network)
        .OrderByDescending(s => Setting(s.Value, "connection", "timestamp") is { Type: VariantValueType.UInt64 } t ? t.GetUInt64() : 0)
        .ThenBy(s => s.Key, StringComparer.Ordinal)
        .Select(s => s.Key)
        .FirstOrDefault();

    /// <summary>What the objects mean now.</summary>
    public NetworkState Read()
    {
        var wifi = WifiDevice;
        return new NetworkState
        {
            Available = true,
            HasWifi = wifi is not null,
            WifiEnabled = Flag(Get(Root, Name, "WirelessEnabled")),
            WifiSwitchedOff = wifi is not null && !Flag(Get(Root, Name, "WirelessHardwareEnabled"), true),
            Internet = Number(Get(Root, Name, "Connectivity")) is <= 4 and var access ? (InternetAccess)access : InternetAccess.Unknown,
            CheckAddress = Text(Get(Root, Name, "ConnectivityCheckUri")),
            Networks = wifi is null ? [] : ReadNetworks(wifi),
            Saved = [.. ReadSaved().OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(s => s.Id, StringComparer.Ordinal)],
            Connections = [.. ReadConnections().OrderBy(c => c.Kind).ThenBy(c => c.Interface, StringComparer.Ordinal)],
        };
    }

    static LinkStage StageOf(uint device) => device switch
    {
        DeviceActivated => LinkStage.Connected,
        >= Preparing and < DeviceActivated => LinkStage.Connecting,
        _ => LinkStage.Disconnected,
    };

    IReadOnlyList<WifiNetwork> ReadNetworks(string device)
    {
        var saved = _settings.Keys.Select(p => (Path: p, Network: NetworkOf(_settings[p]))).Where(s => s.Network is not null)
            .Select(s => s.Network!).Distinct().ToDictionary(n => n, SavedFor);
        var stage = StageOf(Number(Get(device, DeviceInterface, "State")));
        var used = Path(Get(device, WirelessInterface, "ActiveAccessPoint"));
        // While it is still looking for one, only the connection names the network.
        var active = Path(Get(ActiveConnection(device), ActiveInterface, "Connection"));
        var wanted = stage != LinkStage.Disconnected && _settings.TryGetValue(active, out var settings) ? NetworkOf(settings) : null;
        return
        [
            .. AccessPoints(device).GroupBy(a => a.Network).Select(group =>
            {
                var strongest = group.MaxBy(a => a.Strength)!;
                var own = group.FirstOrDefault(a => a.Path == used);
                var current = stage != LinkStage.Disconnected && (own is not null || group.Key == wanted);
                return new WifiNetwork(group.Key, Show(strongest.Ssid), strongest.Security, (current ? own ?? strongest : strongest).Strength,
                    saved.GetValueOrDefault(group.Key), current ? stage : LinkStage.Disconnected);
            })
            .OrderByDescending(n => n.Stage != LinkStage.Disconnected)
            .ThenByDescending(n => n.Strength)
            .ThenBy(n => n.Id, StringComparer.Ordinal),
        ];
    }

    IEnumerable<SavedNetwork> ReadSaved()
    {
        foreach (var (path, settings) in _settings)
        {
            var type = Text(Setting(settings, "connection", "type"));
            var auto = Flag(Setting(settings, "connection", "autoconnect"), true);
            if (type == WiredSetting)
                yield return new SavedNetwork(path, Text(Setting(settings, "connection", "id")), NetworkKind.Wired, WifiSecurity.Open, auto, false);
            else if (type == WirelessSetting && NetworkOf(settings) is not null)
                yield return new SavedNetwork(path, Show(Bytes(Setting(settings, WirelessSetting, "ssid"))), NetworkKind.Wifi, SecurityOf(settings), auto,
                    Flag(Setting(settings, WirelessSetting, "hidden")));
        }
    }

    IEnumerable<NetworkConnection> ReadConnections()
    {
        foreach (var device in With(DeviceInterface))
        {
            var kind = Number(Get(device, DeviceInterface, "DeviceType"));
            var stage = StageOf(Number(Get(device, DeviceInterface, "State")));
            if (kind is not (Ethernet or Wifi) || stage == LinkStage.Disconnected)
                continue;
            var active = ActiveConnection(device);
            var saved = Path(Get(active, ActiveInterface, "Connection"));
            var name = kind == Wifi && _settings.TryGetValue(saved, out var settings) && Bytes(Setting(settings, WirelessSetting, "ssid")) is { Length: > 0 } ssid
                ? Show(ssid)
                : Text(Get(active, ActiveInterface, "Id"));
            var ip4 = Path(Get(device, DeviceInterface, "Ip4Config"));
            var ip6 = Path(Get(device, DeviceInterface, "Ip6Config"));
            yield return new NetworkConnection
            {
                Kind = kind == Wifi ? NetworkKind.Wifi : NetworkKind.Wired,
                Name = name,
                Stage = stage,
                SavedId = saved.Length > 0 ? saved : null,
                Interface = Text(Get(device, DeviceInterface, "Interface")),
                HardwareAddress = Text(Get(device, DeviceInterface, "HwAddress")),
                Addresses = [.. Addresses(ip4, Ip4Interface), .. Addresses(ip6, Ip6Interface)],
                Gateways = [.. new[] { Text(Get(ip4, Ip4Interface, "Gateway")), Text(Get(ip6, Ip6Interface, "Gateway")) }.Where(g => g.Length > 0)],
                NameServers = [.. NameServers4(ip4), .. NameServers6(ip6)],
            };
        }
    }

    static IEnumerable<Properties> Entries(VariantValue? list)
    {
        if (list is not { Type: VariantValueType.Array, ItemType: VariantValueType.Dictionary } entries)
            yield break;
        for (var i = 0; i < entries.Count; i++)
            yield return entries.GetItem(i).GetDictionary<string, VariantValue>();
    }

    IEnumerable<string> Addresses(string config, string name) =>
        Entries(Get(config, name, "AddressData"))
            .Select(a => (Address: Text(a.GetValueOrDefault("address")), Prefix: Number(a.GetValueOrDefault("prefix"))))
            .Where(a => a.Address.Length > 0)
            .Select(a => $"{a.Address}/{a.Prefix}");

    IEnumerable<string> NameServers4(string config) =>
        Entries(Get(config, Ip4Interface, "NameserverData")).Select(n => Text(n.GetValueOrDefault("address"))).Where(a => a.Length > 0);

    IEnumerable<string> NameServers6(string config)
    {
        if (Get(config, Ip6Interface, "Nameservers") is not { Type: VariantValueType.Array, ItemType: VariantValueType.Array } servers)
            yield break;
        for (var i = 0; i < servers.Count; i++)
            if (Bytes(servers.GetItem(i)) is { Length: 16 } address)
                yield return new System.Net.IPAddress(address).ToString();
    }
}

/// <summary>An access point: one radio of a network.</summary>
sealed record AccessPoint(string Path, byte[] Ssid, WifiSecurity Security, string KeyManagement, int Strength)
{
    public string Network { get; } = NetworkObjects.NetworkId(Ssid, Security);
}
