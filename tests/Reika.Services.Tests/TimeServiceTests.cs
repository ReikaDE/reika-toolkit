// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using Reika.Services.Time;
using Tmds.DBus.Protocol;

namespace Reika.Services.Tests;

/// <summary>The time service against a stand-in for timedated on a private bus. Never the machine's: that would move its clock.</summary>
public sealed class TimeServiceTests : IAsyncLifetime
{
    PrivateBus? _bus;
    DBusConnection? _standIns;
    TimeService? _time;
    readonly string? _zone = Environment.GetEnvironmentVariable("TZ");

    static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        Assert.SkipWhen(PrivateBus.Daemon is null, "No dbus-daemon.");
        _bus = await PrivateBus.StartAsync();
        _standIns = new DBusConnection(_bus.Address);
        await _standIns.ConnectAsync();
    }

    public async ValueTask DisposeAsync()
    {
        Environment.SetEnvironmentVariable("TZ", _zone);
        TimeZoneInfo.ClearCachedData();
        if (_time is not null)
            await _time.DisposeAsync();
        _standIns?.Dispose();
        if (_bus is not null)
            await _bus.DisposeAsync();
    }

    async Task<(TimeService, TimeStandIn)> StartAsync()
    {
        var standIn = new TimeStandIn(_standIns!);
        _standIns!.AddMethodHandler(standIn);
        await _standIns.RequestNameAsync(TimeStandIn.Name);
        _time = new TimeService(_bus!.Address);
        Assert.True(await _time.StartAsync());
        return (_time, standIn);
    }

    async Task UntilAsync(Func<TimeState, bool> condition)
    {
        var waited = Stopwatch.StartNew();
        while (!condition(_time!.State))
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(10), $"last: {_time.State}");
            await Task.Delay(20, Token);
        }
    }

    [Fact]
    public async Task TheZoneIsInEffectAtOnce()
    {
        // .NET reads the zone from here, or from /etc/localtime.
        Environment.SetEnvironmentVariable("TZ", "America/New_York");
        TimeZoneInfo.ClearCachedData();
        var (time, standIn) = await StartAsync();
        Assert.Equal(new TimeState("America/New_York", true, true, true), time.State);
        Assert.Equal("America/New_York", TimeZoneInfo.Local.Id);
        Assert.Equal(["America/New_York", "Asia/Tokyo"], await time.ListZonesAsync());

        standIn.OnZone = zone => Environment.SetEnvironmentVariable("TZ", zone);
        string? seen = null;
        time.Changed += (_, _) => seen ??= TimeZoneInfo.Local.Id;
        Assert.Equal(TimeResult.Done, await time.SetZoneAsync("Asia/Tokyo"));
        Assert.Equal("Asia/Tokyo", time.State.Zone);
        Assert.Equal("Asia/Tokyo", seen);
        Assert.True(standIn.Interactive, "timedated may ask for a password");

        // From elsewhere, such as timedatectl.
        Environment.SetEnvironmentVariable("TZ", "Europe/Berlin");
        standIn.Zone = "Europe/Berlin";
        standIn.Changed();
        await UntilAsync(s => s.Zone == "Europe/Berlin");
        Assert.Equal("Europe/Berlin", TimeZoneInfo.Local.Id);
    }

    [Fact]
    public async Task WithoutThePasswordNothingChanges()
    {
        var (time, standIn) = await StartAsync();
        standIn.Refuse = "org.freedesktop.DBus.Error.AccessDenied";
        Assert.Equal(TimeResult.NotAllowed, await time.SetZoneAsync("Asia/Tokyo"));
        Assert.Equal(TimeResult.NotAllowed, await time.SetNetworkTimeAsync(false));
        standIn.Refuse = "org.freedesktop.DBus.Error.InvalidArgs";
        Assert.Equal(TimeResult.Failed, await time.SetZoneAsync("Mars/Base"));
        Assert.Equal(new TimeState("America/New_York", true, true, true), time.State);
        standIn.Refuse = null;
        Assert.Equal(TimeResult.Done, await time.SetNetworkTimeAsync(false));
        Assert.False(time.State.NetworkTime);
    }

    [Fact]
    public async Task WithoutTheServiceNothingIsKnown()
    {
        _time = new TimeService(_bus!.Address);
        Assert.False(await _time.StartAsync());
        Assert.Equal(TimeState.None, _time.State);
        Assert.Equal(TimeResult.Failed, await _time.SetZoneAsync("Asia/Tokyo"));
        Assert.Contains("Asia/Tokyo", await _time.ListZonesAsync());
    }
}
