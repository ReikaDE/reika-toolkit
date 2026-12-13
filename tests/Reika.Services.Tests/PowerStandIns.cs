// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.IO.Pipes;
using Reika.Services.Tests.StandIns;
using Tmds.DBus.Protocol;

namespace Reika.Services.Tests;

// Stand-ins for UPower, power-profiles-daemon, and logind, for a private
// bus: the power service's tests, and the shell's.

sealed record DeviceValues : IDeviceProperties
{
    public string NativePath { get; init; } = "";
    public string Vendor { get; init; } = "";
    public string Model { get; init; } = "";
    public uint Type { get; init; }
    public bool PowerSupply { get; init; }
    public bool IsPresent { get; init; }
    public double Percentage { get; init; }
    public uint State { get; init; }
    public long TimeToEmpty { get; init; }
    public long TimeToFull { get; init; }
    public string IconName { get; init; } = "";
    public bool ChargeThresholdSupported { get; init; }
    public bool ChargeThresholdEnabled { get; init; }
    public uint ChargeStartThreshold { get; init; }
    public uint ChargeEndThreshold { get; init; }
}

sealed class DeviceStandIn : DBusHandler, IDeviceHandler
{
    public DeviceStandIn(DBusConnection connection, string path, DeviceValues values)
        : base(connection, path, false, handleOnCapturedContext: false)
    {
        DevicePath = path;
        Values = values;
    }

    public DeviceValues Values { get; set; }

    public string DevicePath { get; }

    public void Changed() => Connection.EmitDevicePropertiesChanged(DevicePath, percentage: Values.Percentage, state: Values.State,
        timeToEmpty: Values.TimeToEmpty, timeToFull: Values.TimeToFull);

    /// <summary>What <c>EnableChargeThreshold</c> was asked, in order.</summary>
    public List<bool> ChargeLimitCalls { get; } = [];

    public ValueTask EnableChargeThresholdAsync(bool chargeThreshold)
    {
        lock (ChargeLimitCalls)
            ChargeLimitCalls.Add(chargeThreshold);
        Values = Values with { ChargeThresholdEnabled = chargeThreshold };
        Changed();
        return ValueTask.CompletedTask;
    }

    public ValueTask HandleGetPropertyAsync(IDeviceHandler.GetPropertyContext context) => context.Handle(Values);

    public ValueTask HandleGetAllPropertiesAsync(IDeviceHandler.GetAllPropertiesContext context) => context.Handle(Values);
}

sealed class UPowerStandIn : DBusHandler, IUPowerHandler, IUPowerProperties
{
    readonly List<DeviceStandIn> _devices = [];

    public UPowerStandIn(DBusConnection connection) : base(connection, "/org/freedesktop/UPower", false, handleOnCapturedContext: false) =>
        connection.AddMethodHandler(this);

    public bool OnBattery => false;

    public bool LidIsPresent { get; set; }

    public DeviceStandIn Add(string name, DeviceValues values)
    {
        var device = new DeviceStandIn(Connection, "/org/freedesktop/UPower/devices/" + name, values);
        Connection.AddMethodHandler(device);
        _devices.Add(device);
        return device;
    }

    public ValueTask<ObjectPath[]> EnumerateDevicesAsync() =>
        new([.. _devices.Where(d => !d.DevicePath.EndsWith("DisplayDevice", StringComparison.Ordinal)).Select(d => new ObjectPath(d.DevicePath))]);

    public ValueTask<ObjectPath> GetDisplayDeviceAsync() => new(new ObjectPath("/org/freedesktop/UPower/devices/DisplayDevice"));

    public ValueTask HandleGetPropertyAsync(IUPowerHandler.GetPropertyContext context) => context.Handle(this);

    public ValueTask HandleGetAllPropertiesAsync(IUPowerHandler.GetAllPropertiesContext context) => context.Handle(this);
}

sealed class ProfilesStandIn(DBusConnection connection)
    : DBusHandler(connection, "/net/hadess/PowerProfiles", false, handleOnCapturedContext: false), IPowerProfilesHandler, IPowerProfilesProperties
{
    public string Active { get; private set; } = "balanced";

    public string ActiveProfile
    {
        get => Active;
        set => Active = value;
    }

    public Dictionary<string, VariantValue>[] Profiles =>
        [.. new[] { "power-saver", "balanced", "performance" }.Select(p => new Dictionary<string, VariantValue> { ["Profile"] = p, ["Driver"] = "stand-in" })];

    public string PerformanceDegraded => "";

    public ValueTask HandleGetPropertyAsync(IPowerProfilesHandler.GetPropertyContext context) => context.Handle(this);

    public ValueTask HandleGetAllPropertiesAsync(IPowerProfilesHandler.GetAllPropertiesContext context) => context.Handle(this);

    public ValueTask HandleSetPropertyAsync(IPowerProfilesHandler.SetPropertyContext context)
    {
        Active = context.ReadActiveProfile();
        context.Reply();
        Connection.EmitPropertyChanged("/net/hadess/PowerProfiles", this, PowerProfilesProperty.ActiveProfile);
        return default;
    }
}

sealed class KeyboardStandIn(DBusConnection connection)
    : DBusHandler(connection, "/org/freedesktop/UPower/KbdBacklight", false, handleOnCapturedContext: false), IKbdBacklightHandler
{
    public int Value { get; set; } = 1;

    public ValueTask<int> GetMaxBrightnessAsync() => new(3);

    public ValueTask<int> GetBrightnessAsync() => new(Value);

    public ValueTask SetBrightnessAsync(int value)
    {
        Value = value;
        return default;
    }
}

sealed class LoginStandIn(DBusConnection connection)
    : DBusHandler(connection, "/org/freedesktop/login1", false, handleOnCapturedContext: false), IManagerHandler
{
    public string What { get; private set; } = "";

    public string Mode { get; private set; } = "";

    /// <summary>The write end of the lock's pipe; the caller holds the read end.</summary>
    public AnonymousPipeServerStream? Pipe { get; private set; }

    public ValueTask<System.Runtime.InteropServices.SafeHandle> InhibitAsync(string what, string who, string why, string mode)
    {
        What = what;
        Mode = mode;
        Pipe = new AnonymousPipeServerStream(PipeDirection.Out);
        // Sent and closed here: only the caller's copy keeps a reader.
        return new(Pipe.ClientSafePipeHandle);
    }
}

sealed class SessionStandIn(DBusConnection connection)
    : DBusHandler(connection, "/org/freedesktop/login1/session/auto", false, handleOnCapturedContext: false), ISessionHandler
{
    public (string, string, uint) Last { get; private set; }

    public ValueTask SetBrightnessAsync(string subsystem, string name, uint brightness)
    {
        Last = (subsystem, name, brightness);
        return default;
    }
}

/// <summary>A laptop's set, as the design shows it: every stand-in on one connection, with the names taken.</summary>
static class PowerStandIns
{
    public static async Task<UPowerStandIn> LaptopAsync(DBusConnection connection)
    {
        var upower = new UPowerStandIn(connection);
        upower.Add("DisplayDevice", new DeviceValues { Type = 2, IsPresent = true, Percentage = 64, State = 1, TimeToFull = 4320 });
        upower.Add("mouse_hid", new DeviceValues { Type = 5, IsPresent = true, Percentage = 38, Model = "Hosaka mouse" });
        upower.Add("keyboard_hid", new DeviceValues { Type = 6, IsPresent = true, Percentage = 12, Model = "Ono-Sendai deck" });
        connection.AddMethodHandler(new ProfilesStandIn(connection));
        connection.AddMethodHandler(new KeyboardStandIn(connection));
        connection.AddMethodHandler(new LoginStandIn(connection));
        connection.AddMethodHandler(new SessionStandIn(connection));
        foreach (var name in (string[])["org.freedesktop.UPower", "net.hadess.PowerProfiles", "org.freedesktop.login1"])
            await connection.RequestNameAsync(name);
        return upower;
    }
}
