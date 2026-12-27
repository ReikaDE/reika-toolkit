// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Services.Bluetooth;

/// <summary>What a device is, as far as it says.</summary>
public enum BluetoothDeviceKind
{
    /// <summary>Anything not below, or not known.</summary>
    Other,
    /// <summary>A mouse.</summary>
    Mouse,
    /// <summary>A keyboard.</summary>
    Keyboard,
    /// <summary>Headphones, earbuds, or a headset.</summary>
    Headphones,
    /// <summary>A speaker.</summary>
    Speaker,
    /// <summary>A phone.</summary>
    Phone,
    /// <summary>A computer.</summary>
    Computer,
    /// <summary>A game controller.</summary>
    Gamepad,
    /// <summary>A drawing tablet.</summary>
    Tablet,
}

/// <summary>What is being done with a device.</summary>
public enum BluetoothWork
{
    /// <summary>Nothing.</summary>
    None,
    /// <summary>It is being connected.</summary>
    Connecting,
    /// <summary>It is being disconnected.</summary>
    Disconnecting,
    /// <summary>It is being paired.</summary>
    Pairing,
}

/// <summary>A device: paired, or found nearby.</summary>
/// <param name="Id">Names it for <see cref="BluetoothService"/>.</param>
/// <param name="Name">Its name, to show.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Paired">Known to this computer; otherwise it was only found nearby.</param>
/// <param name="Connected">Connected now. Only a paired one counts.</param>
/// <param name="Battery">Its battery in percent, or null when it does not say.</param>
/// <param name="Work">What is being done with it.</param>
public sealed record BluetoothDevice(string Id, string Name, BluetoothDeviceKind Kind, bool Paired, bool Connected, int? Battery, BluetoothWork Work);

/// <summary>What the user has to do for a pairing.</summary>
public enum PairingStep
{
    /// <summary>Check that the device shows the same code, and answer.</summary>
    CompareCode,
    /// <summary>Type the code on the device. There is nothing to answer, but it can be given up.</summary>
    TypeCode,
    /// <summary>Allow the device, which has no code, and answer.</summary>
    Allow,
}

/// <summary>A question of a pairing, for <see cref="BluetoothService.AnswerAsync"/>.</summary>
/// <param name="Device">The device's <see cref="BluetoothDevice.Id"/>.</param>
/// <param name="Name">Its name, to show.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Step">What the user has to do.</param>
/// <param name="Code">The code: six digits, or empty.</param>
/// <param name="Typed">How many of its digits were typed on the device, as far as it tells.</param>
/// <param name="Incoming">The device asked for the pairing, not the user here.</param>
public sealed record PairingRequest(string Device, string Name, BluetoothDeviceKind Kind, PairingStep Step, string Code, int Typed, bool Incoming);

/// <summary>Everything the Bluetooth service knows, at one moment.</summary>
public sealed record BluetoothState
{
    /// <summary>Nothing known: BlueZ does not run, or there is no adapter.</summary>
    public static BluetoothState None { get; } = new();

    /// <summary>BlueZ runs, and the computer has Bluetooth, on or off.</summary>
    public bool Available { get; init; }

    /// <summary>Bluetooth is on.</summary>
    public bool On { get; init; }

    /// <summary>Bluetooth is held off by a switch on the computer, which no program can change.</summary>
    public bool SwitchedOff { get; init; }

    /// <summary>The name other devices see.</summary>
    public string Name { get; init; } = "";

    /// <summary>Other devices can find this computer.</summary>
    public bool Visible { get; init; }

    /// <summary>This service looks for devices.</summary>
    public bool Searching { get; init; }

    /// <summary>The devices: connected and then paired ones by name, then those nearby as they were found.</summary>
    public IReadOnlyList<BluetoothDevice> Devices { get; init; } = [];

    /// <summary>How many devices were found that have no name, and are not in <see cref="Devices"/>.</summary>
    public int Unnamed { get; init; }

    /// <summary>What a pairing waits for, or null.</summary>
    public PairingRequest? Request { get; init; }

    /// <summary>The same in every part.</summary>
    public bool Equals(BluetoothState? other) =>
        other is not null && Available == other.Available && On == other.On && SwitchedOff == other.SwitchedOff && Name == other.Name
        && Visible == other.Visible && Searching == other.Searching && Unnamed == other.Unnamed && Request == other.Request
        && Devices.SequenceEqual(other.Devices);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Available, On, Name, Visible, Searching, Devices.Count, Unnamed, Request);
}

/// <summary>How pairing or connecting a device ended.</summary>
public enum BluetoothResult
{
    /// <summary>Anything not below; the log says more.</summary>
    Failed,
    /// <summary>Paired, or connected.</summary>
    Done,
    /// <summary>Given up here.</summary>
    Canceled,
    /// <summary>The device is not nearby (anymore), or Bluetooth is off.</summary>
    NotFound,
    /// <summary>The device did not answer in time.</summary>
    NoAnswer,
    /// <summary>The device said no, or the code was wrong.</summary>
    Refused,
    /// <summary>The device forgot this computer: forget it here too, and pair again.</summary>
    Forgotten,
    /// <summary>It asks for something this service does not offer.</summary>
    NotSupported,
}
