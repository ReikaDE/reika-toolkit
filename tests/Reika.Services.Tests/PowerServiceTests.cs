// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using System.IO.Pipes;
using Reika.Services.Power;
using Reika.Services.Tests.StandIns;
using Tmds.DBus.Protocol;

namespace Reika.Services.Tests;

/// <summary>
/// The power service against stand-ins for UPower, power-profiles-daemon,
/// and logind on a private bus, never the machine's.
/// </summary>
public sealed class PowerServiceTests : IAsyncLifetime
{
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    static CancellationToken Token => TestContext.Current.CancellationToken;

    PrivateBus? _bus;
    DBusConnection? _standIns;
    PowerService? _power;
    readonly List<string> _log = [];

    public async ValueTask InitializeAsync()
    {
        Assert.SkipWhen(PrivateBus.Daemon is null, "No dbus-daemon.");
        _bus = await PrivateBus.StartAsync();
        _standIns = new DBusConnection(_bus.Address);
        await _standIns.ConnectAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_power is not null)
            await _power.DisposeAsync();
        _standIns?.Dispose();
        if (_bus is not null)
            await _bus.DisposeAsync();
    }

    DBusConnection StandIns => _standIns!;

    async Task Own(string name) => await StandIns.RequestNameAsync(name);

    async Task<PowerService> StartAsync()
    {
        _power = new PowerService(_bus!.Address);
        _power.Diagnostic += (_, what) =>
        {
            lock (_log)
                _log.Add(what);
        };
        Assert.True(await _power.StartAsync());
        return _power;
    }

    async Task<PowerState> UntilAsync(Func<PowerState, bool> condition, string what)
    {
        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < Patience)
        {
            var state = _power!.State;
            if (condition(state))
                return state;
            await Task.Delay(20, Token);
        }
        string log;
        lock (_log)
            log = string.Join("\n", _log);
        Assert.Fail($"{what} did not happen in {Patience.TotalSeconds} s. Last: {_power!.State}. Log:\n{log}");
        return null!;
    }

    /// <summary>A device can leave before it is read. The error names its path, which has a Bluetooth device's address.</summary>
    [Fact]
    public async Task ADeviceThatLeftIsLoggedWithoutItsAddress()
    {
        _ = new UPowerStandIn(StandIns);
        await Own("org.freedesktop.UPower");
        await StartAsync();
        StandIns.EmitDeviceAdded("/org/freedesktop/UPower", "/org/freedesktop/UPower/devices/battery_hid_00o1ao7dodao71o13_battery_4");
        var waited = Stopwatch.StartNew();
        string? line = null;
        while (line is null && waited.Elapsed < Patience)
        {
            await Task.Delay(20, Token);
            lock (_log)
                line = _log.Find(l => l.StartsWith("cannot read ", StringComparison.Ordinal) && l.Contains("battery_4", StringComparison.Ordinal));
        }
        Assert.NotNull(line);
        Assert.Contains("battery_hid_(address)_battery_4", line, StringComparison.Ordinal);
        lock (_log)
            Assert.DoesNotContain(_log, l => l.Contains("1ao7d", StringComparison.Ordinal));
    }

    [Fact]
    public async Task NothingRunningLeavesEverythingEmpty()
    {
        var power = await StartAsync();
        await Task.Delay(300, Token);
        Assert.Null(power.State.Battery);
        Assert.Empty(power.State.Profiles);
        Assert.Null(power.State.Keyboard);
    }

    [Fact]
    public async Task TheBatteryAndDevicesAreReadAndFollowed()
    {
        var upower = new UPowerStandIn(StandIns);
        var display = upower.Add("DisplayDevice", new DeviceValues { Type = 2, IsPresent = true, Percentage = 64.4, State = 1, TimeToFull = 4320 });
        upower.Add("battery_BAT0", new DeviceValues { Type = 2, IsPresent = true, PowerSupply = true, Percentage = 64.4, State = 1 });
        upower.Add("line_power_AC", new DeviceValues { Type = 1, IsPresent = true, PowerSupply = true });
        var mouse = upower.Add("mouse_hid", new DeviceValues { Type = 5, IsPresent = true, Percentage = 38, Model = "Hosaka mouse" });
        await Own("org.freedesktop.UPower");

        var power = await StartAsync();
        var state = await UntilAsync(s => s.Battery is not null && s.Devices.Count == 1, "the battery and the mouse");
        Assert.Equal(new BatteryStatus(64, ChargeState.Charging, TimeSpan.FromMinutes(72), null), state.Battery);
        Assert.Equal(new PowerDevice(mouse.DevicePath, "Hosaka mouse", PowerDeviceKind.Mouse, 38), state.Devices.Single());

        display.Values = display.Values with { State = 2, TimeToFull = 0, TimeToEmpty = 7200, Percentage = 60 };
        display.Changed();
        await UntilAsync(s => s.Battery is { State: ChargeState.Discharging, Percent: 60 } b && b.TimeToEmpty == TimeSpan.FromHours(2), "discharging");

        var keyboard = upower.Add("keyboard_hid", new DeviceValues { Type = 6, IsPresent = true, Percentage = 12, Model = "Ono-Sendai deck" });
        StandIns.EmitDeviceAdded("/org/freedesktop/UPower", keyboard.DevicePath);
        state = await UntilAsync(s => s.Devices.Count == 2, "the keyboard");
        Assert.Equal(["Hosaka mouse", "Ono-Sendai deck"], state.Devices.Select(d => d.Name));

        StandIns.EmitDeviceRemoved("/org/freedesktop/UPower", mouse.DevicePath);
        await UntilAsync(s => s.Devices.Count == 1 && s.Devices[0].Kind == PowerDeviceKind.Keyboard, "the mouse gone");
        Assert.NotNull(power.State.Battery);
        // This battery has no charge limit.
        Assert.Null(power.State.ChargeLimit);
        Assert.False(await power.SetChargeLimitAsync(true));
    }

    [Fact]
    public async Task TheChargeLimitIsReadAndSet()
    {
        var upower = new UPowerStandIn(StandIns) { LidIsPresent = true };
        upower.Add("DisplayDevice", new DeviceValues { Type = 2, IsPresent = true, Percentage = 90, State = 4 });
        var battery = upower.Add("battery_BAT0", new DeviceValues
        {
            Type = 2,
            IsPresent = true,
            PowerSupply = true,
            Percentage = 90,
            State = 4,
            ChargeThresholdSupported = true,
            ChargeStartThreshold = 75,
            ChargeEndThreshold = 80,
        });
        await Own("org.freedesktop.UPower");

        var power = await StartAsync();
        var state = await UntilAsync(s => s.ChargeLimit is not null, "the charge limit");
        Assert.Equal(new ChargeLimit(false, 75, 80), state.ChargeLimit);
        await UntilAsync(s => s.HasLid, "the lid");
        Assert.True(await power.SetChargeLimitAsync(true));
        lock (battery.ChargeLimitCalls)
            Assert.Equal([true], battery.ChargeLimitCalls);
        await UntilAsync(s => s.ChargeLimit is { Enabled: true }, "the limit on");
        Assert.True(await power.SetChargeLimitAsync(false));
        await UntilAsync(s => s.ChargeLimit is { Enabled: false }, "the limit off");
        lock (battery.ChargeLimitCalls)
            Assert.Equal([true, false], battery.ChargeLimitCalls);
    }

    [Fact]
    public async Task ADesktopHasNoBattery()
    {
        var upower = new UPowerStandIn(StandIns);
        upower.Add("DisplayDevice", new DeviceValues { Type = 0, IsPresent = false });
        upower.Add("mouse_hid", new DeviceValues { Type = 5, IsPresent = true, Percentage = 90, Model = "Mouse" });
        await Own("org.freedesktop.UPower");
        await StartAsync();
        var state = await UntilAsync(s => s.Devices.Count == 1, "the mouse");
        Assert.Null(state.Battery);
        Assert.False(state.HasLid);
    }

    [Fact]
    public async Task TheProfileIsReadAndSet()
    {
        var profiles = new ProfilesStandIn(StandIns);
        StandIns.AddMethodHandler(profiles);
        await Own("net.hadess.PowerProfiles");
        var power = await StartAsync();
        var state = await UntilAsync(s => s.Profile == "balanced", "the profile");
        Assert.Equal(["power-saver", "balanced", "performance"], state.Profiles);
        await power.SetProfileAsync("performance");
        await UntilAsync(s => s.Profile == "performance", "performance");
        Assert.Equal("performance", profiles.Active);
        // One it does not offer is not sent.
        await power.SetProfileAsync("turbo");
        Assert.Equal("performance", profiles.Active);
    }

    [Fact]
    public async Task TheKeyboardBacklightIsReadAndSetInSteps()
    {
        var keyboard = new KeyboardStandIn(StandIns);
        StandIns.AddMethodHandler(keyboard);
        await Own("org.freedesktop.UPower");
        var power = await StartAsync();
        await UntilAsync(s => s is { Keyboard: 33, KeyboardSteps: 3 }, "1 of 3");
        await power.SetKeyboardAsync(70);
        Assert.Equal(2, keyboard.Value);
        await UntilAsync(s => s.Keyboard == 67, "2 of 3");
        // A change from the keys.
        keyboard.Value = 0;
        StandIns.EmitBrightnessChanged("/org/freedesktop/UPower/KbdBacklight", 0);
        await UntilAsync(s => s.Keyboard == 0, "off");
    }

    [Fact]
    public async Task BrightnessAndTheInhibitorGoThroughLogind()
    {
        var manager = new LoginStandIn(StandIns);
        var session = new SessionStandIn(StandIns);
        StandIns.AddMethodHandler(manager);
        StandIns.AddMethodHandler(session);
        await Own("org.freedesktop.login1");
        var power = await StartAsync();

        Assert.True(await power.SetBacklightAsync("intel_backlight", 4800));
        Assert.Equal(("backlight", "intel_backlight", 4800u), session.Last);

        await power.SetSleepBlockedAsync(true);
        Assert.True(power.State.SleepBlocked || (await UntilAsync(s => s.SleepBlocked, "blocked")).SleepBlocked);
        Assert.Equal(("sleep:idle", "block"), (manager.What, manager.Mode));
        // The lock is held: its pipe still has a reader.
        manager.Pipe!.WriteByte(1);
        manager.Pipe.Flush();

        await power.SetSleepBlockedAsync(false);
        await UntilAsync(s => !s.SleepBlocked, "allowed");
        Assert.Throws<IOException>(() =>
        {
            manager.Pipe.WriteByte(1);
            manager.Pipe.Flush();
        });
    }
}
