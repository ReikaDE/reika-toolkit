// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Services.Network;

/// <summary>What a connection runs over.</summary>
public enum NetworkKind
{
    /// <summary>A cable.</summary>
    Wired,
    /// <summary>Wi-Fi.</summary>
    Wifi,
}

/// <summary>How far a connection is.</summary>
public enum LinkStage
{
    /// <summary>Not connected.</summary>
    Disconnected,
    /// <summary>On its way.</summary>
    Connecting,
    /// <summary>Connected, with an address.</summary>
    Connected,
}

/// <summary>What NetworkManager's check found out about the internet, as it numbers it.</summary>
public enum InternetAccess
{
    /// <summary>Not checked.</summary>
    Unknown = 0,
    /// <summary>Not connected to anything.</summary>
    None = 1,
    /// <summary>A sign-in page is in the way.</summary>
    SignIn = 2,
    /// <summary>Connected, but not to the internet.</summary>
    Limited = 3,
    /// <summary>The internet can be reached.</summary>
    Full = 4,
}

/// <summary>What a Wi-Fi network asks for.</summary>
public enum WifiSecurity
{
    /// <summary>Nothing (also encrypted ones without a password).</summary>
    Open,
    /// <summary>A password (WPA2 or WPA3).</summary>
    Password,
    /// <summary>An account (802.1X), which this service cannot join for the first time.</summary>
    Enterprise,
    /// <summary>Something too old to be safe (WEP).</summary>
    Unsupported,
}

/// <summary>A Wi-Fi network in range: all access points with one name and one kind of security.</summary>
/// <param name="Id">Names it for <see cref="NetworkService.JoinAsync"/>; the same as long as it is in range.</param>
/// <param name="Name">Its name, to show.</param>
/// <param name="Security">What it asks for.</param>
/// <param name="Strength">Its strongest access point's signal, 0 to 100; the one in use for the connected network.</param>
/// <param name="SavedId">The saved network it belongs to (<see cref="SavedNetwork.Id"/>), or null.</param>
/// <param name="Stage">Whether it is the connected one.</param>
public sealed record WifiNetwork(string Id, string Name, WifiSecurity Security, int Strength, string? SavedId, LinkStage Stage);

/// <summary>A network NetworkManager has saved.</summary>
/// <param name="Id">Names it for this service.</param>
/// <param name="Name">Its name, to show.</param>
/// <param name="Kind">Wired or Wi-Fi.</param>
/// <param name="Security">What it asks for (open for a wired one).</param>
/// <param name="AutoConnect">Joined by itself when in range.</param>
/// <param name="Hidden">Does not announce its name.</param>
public sealed record SavedNetwork(string Id, string Name, NetworkKind Kind, WifiSecurity Security, bool AutoConnect, bool Hidden);

/// <summary>A connection there is, or that is being made.</summary>
public sealed record NetworkConnection
{
    /// <summary>Wired or Wi-Fi.</summary>
    public NetworkKind Kind { get; init; }

    /// <summary>Its name, to show.</summary>
    public string Name { get; init; } = "";

    /// <summary>How far it is.</summary>
    public LinkStage Stage { get; init; }

    /// <summary>The saved network it uses, or null.</summary>
    public string? SavedId { get; init; }

    /// <summary>The network interface, such as <c>wlan0</c>.</summary>
    public string Interface { get; init; } = "";

    /// <summary>The adapter's own address.</summary>
    public string HardwareAddress { get; init; } = "";

    /// <summary>IPv4, then IPv6 addresses, with their prefix length.</summary>
    public IReadOnlyList<string> Addresses { get; init; } = [];

    /// <summary>The gateways, IPv4 first.</summary>
    public IReadOnlyList<string> Gateways { get; init; } = [];

    /// <summary>The DNS servers, IPv4 first.</summary>
    public IReadOnlyList<string> NameServers { get; init; } = [];

    /// <summary>The same in every part.</summary>
    public bool Equals(NetworkConnection? other) =>
        other is not null && Kind == other.Kind && Name == other.Name && Stage == other.Stage && SavedId == other.SavedId
        && Interface == other.Interface && HardwareAddress == other.HardwareAddress && Addresses.SequenceEqual(other.Addresses)
        && Gateways.SequenceEqual(other.Gateways) && NameServers.SequenceEqual(other.NameServers);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Kind, Name, Stage, Interface);
}

/// <summary>Everything the network service knows, at one moment.</summary>
public sealed record NetworkState
{
    /// <summary>Nothing known: NetworkManager does not run.</summary>
    public static NetworkState None { get; } = new();

    /// <summary>NetworkManager runs.</summary>
    public bool Available { get; init; }

    /// <summary>There is a Wi-Fi adapter.</summary>
    public bool HasWifi { get; init; }

    /// <summary>Wi-Fi is on.</summary>
    public bool WifiEnabled { get; init; }

    /// <summary>Wi-Fi is held off by a switch on the computer, which no program can change.</summary>
    public bool WifiSwitchedOff { get; init; }

    /// <summary>What is known about the internet.</summary>
    public InternetAccess Internet { get; init; }

    /// <summary>The address NetworkManager checks; behind a sign-in page, it leads there. Empty without a check.</summary>
    public string CheckAddress { get; init; } = "";

    /// <summary>The Wi-Fi networks in range: the connected one first, then by signal.</summary>
    public IReadOnlyList<WifiNetwork> Networks { get; init; } = [];

    /// <summary>The saved networks, by name.</summary>
    public IReadOnlyList<SavedNetwork> Saved { get; init; } = [];

    /// <summary>What is connected or connecting: wired first.</summary>
    public IReadOnlyList<NetworkConnection> Connections { get; init; } = [];

    /// <summary>The same in every part.</summary>
    public bool Equals(NetworkState? other) =>
        other is not null && Available == other.Available && HasWifi == other.HasWifi && WifiEnabled == other.WifiEnabled
        && WifiSwitchedOff == other.WifiSwitchedOff && Internet == other.Internet && CheckAddress == other.CheckAddress
        && Networks.SequenceEqual(other.Networks) && Saved.SequenceEqual(other.Saved) && Connections.SequenceEqual(other.Connections);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Available, HasWifi, WifiEnabled, Internet, Networks.Count, Saved.Count, Connections.Count);
}

/// <summary>How joining a network ended.</summary>
public enum JoinResult
{
    /// <summary>Anything not below; the log says more.</summary>
    Failed,
    /// <summary>Connected.</summary>
    Joined,
    /// <summary>The password is missing or was not accepted: ask for it (again).</summary>
    PasswordNeeded,
    /// <summary>The network is not in range (anymore).</summary>
    NotFound,
    /// <summary>The network did not answer in time.</summary>
    NoAnswer,
    /// <summary>Joined, but it gave no address.</summary>
    NoAddress,
    /// <summary>It asks for something this service does not offer.</summary>
    NotSupported,
    /// <summary>Given up: by the user, or for another network.</summary>
    Canceled,
}
