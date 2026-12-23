// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using Reika.Services.Network;
using Tmds.DBus.Protocol;

namespace Reika.Services.Tests;

/// <summary>
/// The network service against a stand-in for NetworkManager on a private
/// bus. Never the machine's: that could cut its connection.
/// </summary>
public sealed class NetworkServiceTests : IAsyncLifetime
{
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    static CancellationToken Token => TestContext.Current.CancellationToken;

    PrivateBus? _bus;
    DBusConnection? _standIns;
    NetworkService? _network;
    readonly List<string> _log = [];

    public async ValueTask InitializeAsync()
    {
        Assert.SkipWhen(PrivateBus.Daemon is null, "No dbus-daemon.");
        _bus = await PrivateBus.StartAsync();
        _standIns = await ConnectAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_network is not null)
            await _network.DisposeAsync();
        _standIns?.Dispose();
        if (_bus is not null)
            await _bus.DisposeAsync();
    }

    async Task<DBusConnection> ConnectAsync()
    {
        var connection = new DBusConnection(_bus!.Address);
        await connection.ConnectAsync();
        return connection;
    }

    async Task<NetworkManagerStandIn> RunAsync(DBusConnection connection, bool wifi = true, Action<NetworkManagerStandIn>? prepare = null)
    {
        var manager = new NetworkManagerStandIn(connection, wifi);
        prepare?.Invoke(manager);
        connection.AddMethodHandler(manager);
        await connection.RequestNameAsync(NetworkManagerStandIn.Name);
        return manager;
    }

    async Task<NetworkService> StartAsync(TimeSpan? joinTimeout = null)
    {
        _network = new NetworkService(_bus!.Address, joinTimeout: joinTimeout);
        _network.Diagnostic += (_, what) =>
        {
            lock (_log)
                _log.Add(what);
        };
        Assert.True(await _network.StartAsync());
        return _network;
    }

    string Log
    {
        get
        {
            lock (_log)
                return string.Join("\n", _log);
        }
    }

    async Task<NetworkState> UntilAsync(Func<NetworkState, bool> condition, string what)
    {
        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < Patience)
        {
            var state = _network!.State;
            if (condition(state))
                return state;
            await Task.Delay(20, Token);
        }
        Assert.Fail($"{what} did not happen in {Patience.TotalSeconds} s. Last: {_network!.State}, "
            + $"{string.Join("; ", _network.State.Networks)}; {string.Join("; ", _network.State.Connections)}. Log:\n{Log}");
        return null!;
    }

    static WifiNetwork Named(NetworkState state, string name) => state.Networks.Single(n => n.Name == name);

    [Fact]
    public async Task ItComesAndGoesWithNetworkManager()
    {
        var network = await StartAsync();
        Assert.Equal(NetworkState.None, network.State);
        Assert.Equal(JoinResult.NotFound, await network.JoinAsync("00:Open"));
        Assert.False(await network.SetWifiAsync(true));

        using (var first = await ConnectAsync())
        {
            await RunAsync(first, prepare: m => m.AddPoint("Chiba", 60));
            await UntilAsync(s => s.Available && s.Networks.Count == 1, "the first start");
        }
        await UntilAsync(s => !s.Available && s.Networks.Count == 0, "the end");
        // The next one is not ready at once.
        await RunAsync(_standIns!, prepare: m =>
        {
            m.Unready = 1;
            m.AddPoint("Chiba", 60);
            m.AddPoint("Straylight", 40);
        });
        await UntilAsync(s => s.Available && s.Networks.Count == 2, "the second start");
    }

    [Fact]
    public async Task NetworksAreGroupedAndFollowed()
    {
        var strong = "";
        var manager = await RunAsync(_standIns!, prepare: m =>
        {
            m.AddPoint("Chiba", 30);
            strong = m.AddPoint("Chiba", 71);
            m.AddPoint("Freeside", 50, rsn: 0, flags: 0);
            m.AddPoint("Sense/Net", 45, rsn: 0x288);
            m.AddPoint("Old", 44, rsn: 0);
            m.AddPoint("New", 43, rsn: 0x488);
            m.AddPoint("Enhanced", 42, rsn: 0x888);
            // Hides its name.
            m.AddPoint("", 90);
            m.AddSaved("Freeside", null);
            m.AddSaved("Elsewhere", "password");
        });
        await StartAsync();
        var state = await UntilAsync(s => s.Networks.Count == 6 && s.Saved.Count == 2, "the networks");
        Assert.True(state is { HasWifi: true, WifiEnabled: true, WifiSwitchedOff: false, Internet: InternetAccess.None, CheckAddress: "http://check.example/" });
        Assert.Equal(
            [("Chiba", 71, WifiSecurity.Password), ("Freeside", 50, WifiSecurity.Open), ("Sense/Net", 45, WifiSecurity.Enterprise),
             ("Old", 44, WifiSecurity.Unsupported), ("New", 43, WifiSecurity.Password), ("Enhanced", 42, WifiSecurity.Open)],
            state.Networks.Select(n => (n.Name, n.Strength, n.Security)));
        Assert.Equal(["Elsewhere", "Freeside"], state.Saved.Select(s => s.Name));
        Assert.Equal(state.Saved[1].Id, Named(state, "Freeside").SavedId);
        Assert.Null(Named(state, "Chiba").SavedId);
        // A virtual machine's bridge is no connection of the user's.
        Assert.Empty(state.Connections);

        manager.RemovePoint(strong);
        await UntilAsync(s => Named(s, "Chiba").Strength == 30, "the weaker one");
        manager.SetInternet(2);
        await UntilAsync(s => s.Internet == InternetAccess.SignIn, "a sign-in page");
    }

    [Fact]
    public async Task ANewNetworkIsJoinedAndSaved()
    {
        var manager = await RunAsync(_standIns!, prepare: m =>
        {
            m.AddPoint("Chiba", 60);
            m.Passwords["Chiba"] = "neuromancer";
        });
        var network = await StartAsync();
        var chiba = Named(await UntilAsync(s => s.Networks.Count == 1, "the network"), "Chiba");
        // Asked for before NetworkManager is.
        Assert.Equal(JoinResult.PasswordNeeded, await network.JoinAsync(chiba.Id));
        Assert.Equal(JoinResult.PasswordNeeded, await network.JoinAsync(chiba.Id, "short"));
        Assert.Empty(manager.Calls());

        // Refused, and not kept.
        Assert.Equal(JoinResult.PasswordNeeded, await network.JoinAsync(chiba.Id, "wintermute"));
        Assert.Empty(manager.SavedSettings());
        await UntilAsync(s => s.Saved.Count == 0 && s.Connections.Count == 0, "nothing left");

        Assert.Equal(JoinResult.Joined, await network.JoinAsync(chiba.Id, "neuromancer"));
        var state = await UntilAsync(s => s.Saved.Count == 1 && Named(s, "Chiba").Stage == LinkStage.Connected && s.Internet == InternetAccess.Full
            && s.Connections is [{ Addresses.Count: 2 }], "connected");
        Assert.Equal(state.Saved[0].Id, Named(state, "Chiba").SavedId);
        var connection = state.Connections[0];
        Assert.Equal((NetworkKind.Wifi, "Chiba", LinkStage.Connected, "wlan0", "02:00:00:00:00:02"),
            (connection.Kind, connection.Name, connection.Stage, connection.Interface, connection.HardwareAddress));
        Assert.Equal(["10.0.0.7/24", "2001:db8::7/64"], connection.Addresses);
        Assert.Equal(["10.0.0.1"], connection.Gateways);
        Assert.Equal(["10.0.0.1", "10.0.0.2"], connection.NameServers);
        var settings = Assert.Single(manager.SavedSettings());
        Assert.Equal(0u, settings["802-11-wireless-security"]["psk-flags"].GetUInt32());
        Assert.False(settings["connection"].ContainsKey("permissions"));

        await network.DisconnectWifiAsync();
        await UntilAsync(s => s.Connections.Count == 0 && s.Saved.Count == 1, "disconnected, still saved");
        // Neither the names nor the passwords are for the log.
        Assert.DoesNotContain("Chiba", Log, StringComparison.Ordinal);
        Assert.DoesNotContain("neuromancer", Log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutThePermissionItIsSavedForTheUserOnly()
    {
        var manager = await RunAsync(_standIns!, prepare: m =>
        {
            m.ForEveryone = "auth";
            m.AddPoint("Freeside", 60, rsn: 0, flags: 0);
        });
        var network = await StartAsync();
        var free = Named(await UntilAsync(s => s.Networks.Count == 1, "the network"), "Freeside");
        Assert.Equal(JoinResult.Joined, await network.JoinAsync(free.Id));
        var settings = Assert.Single(manager.SavedSettings());
        Assert.Equal([$"user:{Environment.UserName}:"], settings["connection"]["permissions"].GetArray<string>());
        Assert.False(settings.ContainsKey("802-11-wireless-security"));
    }

    [Fact]
    public async Task ASavedNetworkWithAnOldPasswordTakesANewOne()
    {
        var manager = await RunAsync(_standIns!, prepare: m =>
        {
            m.AddPoint("Chiba", 60);
            m.AddSaved("Chiba", "before-that", id: "Older", used: 5);
            m.AddSaved("Chiba", "the-old-one", id: "Home", used: 9);
            m.Passwords["Chiba"] = "the-new-one";
        });
        var network = await StartAsync();
        var chiba = Named(await UntilAsync(s => s.Networks is [{ SavedId: not null }] && s.Saved.Count == 2, "the network"), "Chiba");
        Assert.Equal(JoinResult.PasswordNeeded, await network.JoinAsync(chiba.Id));
        Assert.Equal(2, manager.SavedSettings().Length);
        Assert.Equal(JoinResult.Joined, await network.JoinAsync(chiba.Id, "the-new-one"));
        // The one used last is the one that is changed; its other settings stay.
        Assert.Equal([("Older", "before-that"), ("Home", "the-new-one")],
            manager.SavedSettings().Select(s => (s["connection"]["id"].GetString(), s["802-11-wireless-security"]["psk"].GetString())));
    }

    [Theory]
    [InlineData(5u, JoinResult.NoAddress)]
    [InlineData(8u, JoinResult.PasswordNeeded)]
    [InlineData(11u, JoinResult.NoAnswer)]
    [InlineData(53u, JoinResult.NotFound)]
    [InlineData(1u, JoinResult.Failed)]
    public async Task AFailureIsExplained(uint reason, JoinResult expected)
    {
        var manager = await RunAsync(_standIns!, prepare: m =>
        {
            m.AddPoint("Chiba", 60);
            m.Fail = reason;
        });
        var network = await StartAsync();
        var chiba = Named(await UntilAsync(s => s.Networks.Count == 1, "the network"), "Chiba");
        Assert.Equal(expected, await network.JoinAsync(chiba.Id, "neuromancer"));
        Assert.Empty(manager.SavedSettings());

        manager.Refuse = "Connection 'Chiba' is not available";
        Assert.Equal(JoinResult.Failed, await network.JoinAsync(chiba.Id, "neuromancer"));
        await Task.Delay(50, Token);
        Assert.Contains("UnknownConnection", Log, StringComparison.Ordinal);
        Assert.DoesNotContain("Chiba", Log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ANetworkThatDoesNotAnswerIsGivenUp()
    {
        var manager = await RunAsync(_standIns!, prepare: m =>
        {
            m.AddPoint("Chiba", 60);
            m.AddPoint("Straylight", 50);
            m.Hang = true;
        });
        var network = await StartAsync(joinTimeout: TimeSpan.FromSeconds(1));
        var state = await UntilAsync(s => s.Networks.Count == 2, "the networks");
        Assert.Equal(JoinResult.NoAnswer, await network.JoinAsync(Named(state, "Chiba").Id, "neuromancer"));
        await UntilAsync(s => s.Connections.Count == 0 && s.Saved.Count == 0, "nothing left");

        // The user changes their mind: another one, and then none.
        var first = network.JoinAsync(Named(state, "Chiba").Id, "neuromancer");
        await UntilAsync(s => Named(s, "Chiba").Stage == LinkStage.Connecting, "connecting");
        var second = network.JoinAsync(Named(state, "Straylight").Id, "neuromancer");
        Assert.Equal(JoinResult.Canceled, await first);
        await UntilAsync(s => Named(s, "Straylight").Stage == LinkStage.Connecting, "connecting to the other");
        await network.CancelJoinAsync();
        Assert.Equal(JoinResult.Canceled, await second);
        await UntilAsync(s => s.Connections.Count == 0 && s.Saved.Count == 0, "nothing left again");
        Assert.Empty(manager.SavedSettings());
    }

    [Fact]
    public async Task AHiddenNetworkIsJoinedByName()
    {
        var manager = await RunAsync(_standIns!, prepare: m => m.Passwords["Villa"] = "neuromancer");
        var network = await StartAsync();
        await UntilAsync(s => s.HasWifi, "the adapter");
        Assert.Equal(JoinResult.PasswordNeeded, await network.JoinHiddenAsync("Villa", "short"));
        Assert.Equal(JoinResult.NotFound, await network.JoinHiddenAsync(new string('x', 33), null));
        Assert.Equal(JoinResult.Joined, await network.JoinHiddenAsync("Villa", "neuromancer"));
        var state = await UntilAsync(s => s.Saved is [{ Hidden: true }] && s.Connections is [{ Name: "Villa" }], "joined and saved");
        Assert.True(Assert.Single(manager.SavedSettings())["802-11-wireless"]["hidden"].GetBool());
        // Again: the saved one, not a second.
        Assert.Equal(JoinResult.Joined, await network.JoinHiddenAsync("Villa", "neuromancer"));
        Assert.Single(manager.SavedSettings());
        Assert.Equal(JoinResult.Joined, await network.JoinSavedAsync(state.Saved[0].Id));
    }

    [Fact]
    public async Task SavedNetworksAreChangedAndForgotten()
    {
        var manager = await RunAsync(_standIns!, prepare: m => m.AddSaved("Chiba", "neuromancer"));
        var network = await StartAsync();
        var saved = (await UntilAsync(s => s.Saved is [{ AutoConnect: true }], "the network")).Saved[0];
        Assert.True(await network.SetAutoConnectAsync(saved.Id, false));
        await UntilAsync(s => s.Saved is [{ AutoConnect: false }], "not by itself");
        Assert.Equal("neuromancer", manager.SavedSettings()[0]["802-11-wireless-security"]["psk"].GetString());
        Assert.True(await network.ForgetAsync(saved.Id));
        await UntilAsync(s => s.Saved.Count == 0, "forgotten");
        Assert.False(await network.ForgetAsync(saved.Id));
        Assert.False(await network.ForgetAsync(NetworkManagerStandIn.Root));
    }

    [Fact]
    public async Task FixedAddressesAndRoutesStay()
    {
        // The bus closes a connection that aligns them wrongly.
        var manager = await RunAsync(_standIns!, prepare: m => m.AddSaved("Chiba", "neuromancer", fixedRoute: true));
        var network = await StartAsync();
        var saved = (await UntilAsync(s => s.Saved.Count == 1, "the network")).Saved[0];
        Assert.True(await network.SetAutoConnectAsync(saved.Id, false), Log);
        await UntilAsync(s => s.Saved is [{ AutoConnect: false }], "changed");
        var ip = manager.SavedSettings()[0]["ipv4"];
        string[] Read(string list, string key) => [.. Enumerable.Range(0, ip[list].Count)
            .Select(i => ip[list].GetItem(i).GetDictionary<string, VariantValue>()[key].GetString())];
        Assert.Equal(["10.9.8.7", "10.9.8.8"], Read("address-data", "address"));
        Assert.Equal(["10.9.8.1"], Read("route-data", "next-hop"));
    }

    [Fact]
    public async Task WifiIsTurnedOffAndTheCableIsShown()
    {
        var manager = await RunAsync(_standIns!);
        var network = await StartAsync();
        await UntilAsync(s => s.WifiEnabled, "Wi-Fi on");
        await network.ScanAsync();
        Assert.True(await network.SetWifiAsync(false));
        await UntilAsync(s => s is { HasWifi: true, WifiEnabled: false }, "Wi-Fi off");
        // Nothing to look with.
        await network.ScanAsync();
        Assert.Equal(["RequestScan", "Set"], manager.Calls());
        manager.PlugIn();
        await UntilAsync(s => s.Connections is [{ Kind: NetworkKind.Wired, Stage: LinkStage.Connected, Name: "Wired connection 1", Addresses.Count: 2 }], "the cable");
    }

    [Fact]
    public async Task AComputerWithoutWifiHasNone()
    {
        await RunAsync(_standIns!, wifi: false);
        var network = await StartAsync();
        var state = await UntilAsync(s => s.Available, "NetworkManager");
        Assert.False(state.HasWifi);
        Assert.Equal(JoinResult.NotFound, await network.JoinHiddenAsync("Villa", null));
        await network.DisconnectWifiAsync();
    }

    [Fact]
    public async Task ManyNetworksAreOneChange()
    {
        var points = new List<string>();
        var manager = await RunAsync(_standIns!, prepare: m =>
        {
            for (var i = 0; i < 200; i++)
                points.Add(m.AddPoint($"Network {i}", 50));
        });
        var changes = 0;
        var network = await StartAsync();
        await UntilAsync(s => s.Networks.Count == 200, "all networks");
        network.Changed += (_, _) => Interlocked.Increment(ref changes);
        foreach (var point in points)
            manager.SetStrength(point, 20);
        await UntilAsync(s => s.Networks.All(n => n.Strength == 20), "all of them weaker");
        // Not one for each signal, or a scan would keep the panel busy.
        Assert.InRange(changes, 1, 100);
    }

    [Fact]
    public void NamesAreShownSafely()
    {
        Assert.Equal("Café 猫", NetworkObjects.Show("Café 猫"u8.ToArray()));
        Assert.Equal("Caf\u00e9", NetworkObjects.Show([(byte)'C', (byte)'a', (byte)'f', 0xE9]));
        // A line break, and one that turns the text around it.
        Assert.Equal("a\uFFFDb\uFFFDc", NetworkObjects.Show("a\nb\u202Ec"u8.ToArray()));
    }

    [Theory]
    [InlineData("1234567", "wpa-psk", false)]
    [InlineData("12345678", "wpa-psk", true)]
    [InlineData("1", "sae", true)]
    [InlineData("", "sae", false)]
    [InlineData(null, "wpa-psk", false)]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", "wpa-psk", true)]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdeg", "wpa-psk", false)]
    public void PasswordsHaveALength(string? password, string key, bool expected) => Assert.Equal(expected, NetworkService.IsPassword(password, key));
}
