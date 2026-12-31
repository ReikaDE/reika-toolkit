// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using System.IO.Pipes;
using Reika.Services.Bluetooth;
using Reika.Services.Network;
using Tmds.DBus.Protocol;

namespace Reika.Services.Tests;

/// <summary>
/// The Bluetooth service against a stand-in for BlueZ on a private bus.
/// Never the machine's: that could cut off its mouse and keyboard.
/// </summary>
public sealed class BluetoothServiceTests : IAsyncLifetime
{
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    static CancellationToken Token => TestContext.Current.CancellationToken;

    PrivateBus? _bus;
    DBusConnection? _standIns;
    BluetoothService? _bluetooth;
    readonly List<string> _log = [];

    public async ValueTask InitializeAsync()
    {
        Assert.SkipWhen(PrivateBus.Daemon is null, "No dbus-daemon.");
        _bus = await PrivateBus.StartAsync();
        _standIns = await ConnectAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_bluetooth is not null)
            await _bluetooth.DisposeAsync();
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

    static async Task<BlueZStandIn> RunAsync(DBusConnection connection, bool on = true, Action<BlueZStandIn>? prepare = null)
    {
        var bluez = new BlueZStandIn(connection, on);
        prepare?.Invoke(bluez);
        connection.AddMethodHandler(bluez);
        await connection.RequestNameAsync(BlueZStandIn.Name);
        return bluez;
    }

    async Task<BluetoothService> StartAsync(SynchronizationContext? context = null, RadioSwitch? radios = null, TimeSpan? callTimeout = null,
        TimeSpan? pairTimeout = null, TimeSpan? searchTime = null)
    {
        _bluetooth = new BluetoothService(_bus!.Address, context, radios, callTimeout, pairTimeout, searchTime);
        _bluetooth.Diagnostic += (_, what) =>
        {
            lock (_log)
                _log.Add(what);
        };
        Assert.True(await _bluetooth.StartAsync());
        return _bluetooth;
    }

    string Log
    {
        get
        {
            lock (_log)
                return string.Join("\n", _log);
        }
    }

    async Task<BluetoothState> UntilAsync(Func<BluetoothState, bool> condition, string what)
    {
        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < Patience)
        {
            var state = _bluetooth!.State;
            if (condition(state))
                return state;
            await Task.Delay(10, Token);
        }
        Assert.Fail($"{what} did not happen in {Patience.TotalSeconds} s. Last: {_bluetooth!.State}, {string.Join("; ", _bluetooth.State.Devices)}. Log:\n{Log}");
        return null!;
    }

    static BluetoothDevice Named(BluetoothState state, string name) => state.Devices.Single(d => d.Name == name);

    static bool Has(BluetoothState state, string name) => state.Devices.Any(d => d.Name == name);

    [Fact]
    public async Task ItComesAndGoesWithBlueZ()
    {
        var bluetooth = await StartAsync();
        Assert.Equal(BluetoothState.None, bluetooth.State);
        Assert.False(await bluetooth.SearchAsync());
        Assert.False(await bluetooth.SetOnAsync(true));
        Assert.False(await bluetooth.SetVisibleAsync(true));
        Assert.Equal(BluetoothResult.NotFound, await bluetooth.PairAsync("/org/bluez/hci0/dev_00"));
        Assert.Equal(BluetoothResult.NotFound, await bluetooth.ConnectAsync("/org/bluez/hci0/dev_00"));

        using (var first = await ConnectAsync())
        {
            await RunAsync(first, prepare: b => b.AddPaired("Mouse", "input-mouse", connected: true));
            await UntilAsync(s => s is { Available: true, On: true, Devices.Count: 1 }, "the first start");
            Assert.True(await bluetooth.SearchAsync());
        }
        await UntilAsync(s => s == BluetoothState.None, "the end");
        // The next one is not ready at once, and gets the agent again.
        var second = await RunAsync(_standIns!, prepare: b =>
        {
            b.Unready = 1;
            b.AddPaired("Mouse", "input-mouse");
            b.AddPaired("Keyboard", "input-keyboard");
        });
        await UntilAsync(s => s is { Devices.Count: 2, Searching: false }, "the second start");
        Assert.Contains("RegisterAgent DisplayYesNo", second.Calls());
    }

    [Fact]
    public async Task DevicesAreListedAndFollowed()
    {
        var (mouse, buds) = ("", "");
        var bluez = await RunAsync(_standIns!, prepare: b =>
        {
            buds = b.AddPaired("Buds", "audio-headset");
            b.AddPaired("A phone", "phone");
            mouse = b.AddPaired("Mouse\u202e", "input-mouse", connected: true, battery: 38);
        });
        await StartAsync();
        var state = await UntilAsync(s => s.Devices.Count == 3, "the devices");
        Assert.True(state is { Available: true, On: true, SwitchedOff: false, Visible: false, Searching: false, Name: "reika-01", Unnamed: 0, Request: null });
        // Connected first, then by name; a name cannot turn the text around.
        Assert.Equal(["Mouse\ufffd", "A phone", "Buds"], state.Devices.Select(d => d.Name));
        Assert.Equal(new BluetoothDevice(mouse, "Mouse\ufffd", BluetoothDeviceKind.Mouse, true, true, 38, BluetoothWork.None), state.Devices[0]);
        Assert.Equal((BluetoothDeviceKind.Headphones, null), (state.Devices[2].Kind, state.Devices[2].Battery));

        bluez.SetBattery(mouse, 12);
        await UntilAsync(s => s.Devices[0].Battery == 12, "the battery");
        bluez.SetConnected(mouse, false);
        bluez.SetConnected(buds, true);
        await UntilAsync(s => s.Devices[0] is { Name: "Buds", Connected: true } && !s.Devices[2].Connected, "the other connection");
    }

    [Theory]
    [InlineData("input-mouse", BluetoothDeviceKind.Mouse)]
    [InlineData("audio-headphones", BluetoothDeviceKind.Headphones)]
    [InlineData("audio-card", BluetoothDeviceKind.Speaker)]
    [InlineData("input-gaming", BluetoothDeviceKind.Gamepad)]
    [InlineData("camera-photo", BluetoothDeviceKind.Other)]
    [InlineData("", BluetoothDeviceKind.Other)]
    public void KindsComeFromBlueZsIcons(string icon, BluetoothDeviceKind kind) => Assert.Equal(kind, BluetoothObjects.KindOf(icon));

    [Fact]
    public async Task ASearchFindsWhatIsNearbyAndEnds()
    {
        var (speaker, later) = ("", "");
        var bluez = await RunAsync(_standIns!, prepare: b =>
        {
            b.AddPaired("Mouse", "input-mouse");
            speaker = b.AddNearby("Speaker", "audio-card");
            later = b.AddNearby(null);
            b.AddNearby(null);
        });
        var bluetooth = await StartAsync(searchTime: TimeSpan.FromSeconds(1.5));
        Assert.Equal("Mouse", Assert.Single(bluetooth.State.Devices).Name);
        Assert.True(await bluetooth.SearchAsync());
        var state = await UntilAsync(s => s.Devices.Count == 2, "a device");
        Assert.True(state.Searching);
        Assert.True(state.Devices[1] is { Name: "Speaker", Paired: false, Connected: false });
        await UntilAsync(s => s.Unnamed == 2, "those without a name");
        // A name can come later, and does not move the others.
        bluez.SetName(later, "A late one");
        state = await UntilAsync(s => s.Devices.Count == 3 && s.Unnamed == 1, "the late name");
        Assert.Equal(["Mouse", "Speaker", "A late one"], state.Devices.Select(d => d.Name));

        await UntilAsync(s => !s.Searching, "the end of the search");
        Assert.Contains("StopDiscovery", bluez.Calls());
        // BlueZ drops them soon; the user still looks at them.
        bluez.DropFound();
        await Task.Delay(200, Token);
        Assert.Equal(3, bluetooth.State.Devices.Count);

        // The next search starts anew.
        bluez.Leave(speaker);
        Assert.True(await bluetooth.SearchAsync());
        await UntilAsync(s => !Has(s, "Speaker") && s.Unnamed == 2, "a new search");
        await bluetooth.EndSearchAsync();
        await UntilAsync(s => s is { Searching: false, Unnamed: 0, Devices.Count: 1 }, "nothing nearby");
    }

    [Fact]
    public async Task ManyDevicesAreNoProblem()
    {
        await RunAsync(_standIns!, prepare: b =>
        {
            for (var i = 0; i < 100; i++)
                b.AddNearby(i % 2 == 0 ? $"Device {i}" : null);
        });
        var bluetooth = await StartAsync();
        var changes = 0;
        bluetooth.Changed += (_, _) => Interlocked.Increment(ref changes);
        Assert.True(await bluetooth.SearchAsync());
        var state = await UntilAsync(s => s.Devices.Count == 50 && s.Unnamed == 50, "all devices");
        Assert.Equal("Device 0", state.Devices[0].Name);
        // Told of together, not one by one.
        Assert.InRange(changes, 1, 60);
    }

    [Fact]
    public async Task ADeviceWithoutACodeIsPairedTrustedAndConnected()
    {
        var bluez = await RunAsync(_standIns!, prepare: b => b.AddNearby("Mouse", "input-mouse"));
        var bluetooth = await StartAsync();
        await bluetooth.SearchAsync();
        var mouse = Named(await UntilAsync(s => Has(s, "Mouse"), "the mouse"), "Mouse").Id;
        Assert.Equal(BluetoothResult.Done, await bluetooth.PairAsync(mouse));
        await UntilAsync(s => Named(s, "Mouse") is { Paired: true, Connected: true, Work: BluetoothWork.None } && !s.Searching, "the connection");
        // Searching first ends.
        Assert.Equal(["StopDiscovery", "Pair", "Trusted=True", "Connect"], bluez.Calls()[^4..].Select(Plain));
    }

    static string Plain(string call) => call.StartsWith("Trusted=", StringComparison.Ordinal) ? "Trusted=True" : call;

    [Fact]
    public async Task CodesAreCompared()
    {
        var bluez = await RunAsync(_standIns!, prepare: b => b.AddNearby("Phone", "phone", PairWith.Compare));
        var bluetooth = await StartAsync();
        await bluetooth.SearchAsync();
        var phone = Named(await UntilAsync(s => Has(s, "Phone"), "the phone"), "Phone").Id;

        // The codes do not match.
        var pairing = bluetooth.PairAsync(phone);
        var request = (await UntilAsync(s => s.Request is not null, "the question")).Request!;
        // A search would get in the way.
        Assert.False(await bluetooth.SearchAsync());
        Assert.False(bluetooth.State.Searching);
        Assert.Equal(new PairingRequest(phone, "Phone", BluetoothDeviceKind.Phone, PairingStep.CompareCode, "000042", 0, false), request);
        Assert.Equal(BluetoothWork.Pairing, Named(bluetooth.State, "Phone").Work);
        // Linked for the pairing is not connected yet.
        Assert.False(Named(bluetooth.State, "Phone").Connected);
        Assert.True(await bluetooth.AnswerAsync(request, false));
        Assert.Equal(BluetoothResult.Canceled, await pairing);
        await UntilAsync(s => s.Request is null && Named(s, "Phone") is { Paired: false, Work: BluetoothWork.None }, "the end");
        Assert.False(await bluetooth.AnswerAsync(request, true));

        // They do. What the phone cannot connect does not matter.
        bluez.ConnectError = ("Failed", "br-connection-not-supported");
        pairing = bluetooth.PairAsync(phone);
        request = (await UntilAsync(s => s.Request is not null, "the question again")).Request!;
        Assert.True(await bluetooth.AnswerAsync(request, true));
        Assert.Equal(BluetoothResult.Done, await pairing);
        Assert.Equal("yes", bluez.Answer);
        await UntilAsync(s => s.Request is null && Named(s, "Phone").Paired, "the phone");
        Assert.DoesNotContain("000042", Log, StringComparison.Ordinal);
        Assert.DoesNotContain("02:00", Log, StringComparison.Ordinal);
        Assert.DoesNotContain("02_00", Log, StringComparison.Ordinal);
        Assert.DoesNotContain("Phone", Log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACodeIsTypedOnAKeyboard()
    {
        await RunAsync(_standIns!, prepare: b => b.AddNearby("Keyboard", "input-keyboard", PairWith.Type));
        var bluetooth = await StartAsync();
        var typed = new List<int>();
        bluetooth.Changed += (_, _) =>
        {
            if (bluetooth.State.Request is { } r)
                lock (typed)
                    typed.Add(r.Typed);
        };
        await bluetooth.SearchAsync();
        var keyboard = Named(await UntilAsync(s => Has(s, "Keyboard"), "the keyboard"), "Keyboard").Id;
        var pairing = bluetooth.PairAsync(keyboard);
        var request = (await UntilAsync(s => s.Request is not null, "the code")).Request!;
        Assert.True(request is { Step: PairingStep.TypeCode, Code: "001234", Incoming: false });
        // There is nothing to say yes to.
        Assert.False(await bluetooth.AnswerAsync(request, true));
        Assert.Equal(BluetoothResult.Done, await pairing);
        await UntilAsync(s => s.Request is null && Named(s, "Keyboard").Connected, "the keyboard");
        lock (typed)
        {
            Assert.Equal(typed.Order(), typed);
            Assert.Contains(3, typed);
        }
    }

    [Fact]
    public async Task ACodeThatIsTypedCanBeGivenUp()
    {
        await RunAsync(_standIns!, prepare: b =>
        {
            b.AddNearby("Keyboard", "input-keyboard", PairWith.Type);
            b.TypeEvery = TimeSpan.FromMilliseconds(400);
        });
        var bluetooth = await StartAsync();
        await bluetooth.SearchAsync();
        var keyboard = Named(await UntilAsync(s => Has(s, "Keyboard"), "the keyboard"), "Keyboard").Id;
        var pairing = bluetooth.PairAsync(keyboard);
        var first = (await UntilAsync(s => s.Request is not null, "the code")).Request!;
        // The digits typed meanwhile do not matter for the answer.
        await UntilAsync(s => s.Request?.Typed > 0, "a digit");
        Assert.True(await bluetooth.AnswerAsync(first, false));
        Assert.Equal(BluetoothResult.Canceled, await pairing);
        await Task.Delay(600, Token);
        Assert.False(Named(bluetooth.State, "Keyboard").Paired);
        Assert.Null(bluetooth.State.Request);
    }

    [Theory]
    [InlineData("AuthenticationFailed", "Authentication Failed", BluetoothResult.Refused)]
    [InlineData("AuthenticationTimeout", "Authentication Timeout", BluetoothResult.NoAnswer)]
    [InlineData("ConnectionAttemptFailed", "Page Timeout", BluetoothResult.NoAnswer)]
    [InlineData("Failed", "dev_02_00_00_00_01_01 is odd", BluetoothResult.Failed)]
    public async Task AFailedPairingSaysWhy(string name, string text, BluetoothResult expected)
    {
        var bluez = await RunAsync(_standIns!, prepare: b =>
        {
            b.PairError = (name, text);
            b.AddNearby("Speaker", "audio-card");
        });
        var bluetooth = await StartAsync();
        await bluetooth.SearchAsync();
        var speaker = Named(await UntilAsync(s => Has(s, "Speaker"), "the speaker"), "Speaker").Id;
        Assert.Equal(expected, await bluetooth.PairAsync(speaker));
        Assert.DoesNotContain("dev_", Log, StringComparison.Ordinal);
        // Trying again works.
        bluez.PairError = null;
        Assert.Equal(BluetoothResult.Done, await bluetooth.PairAsync(speaker));
    }

    [Fact]
    public async Task APinCannotBeTypedHere()
    {
        await RunAsync(_standIns!, prepare: b => b.AddNearby("Old one", "", PairWith.Pin));
        var bluetooth = await StartAsync();
        await bluetooth.SearchAsync();
        var old = Named(await UntilAsync(s => Has(s, "Old one"), "the device"), "Old one").Id;
        Assert.Equal(BluetoothResult.NotSupported, await bluetooth.PairAsync(old));
    }

    [Fact]
    public async Task ASilentDeviceTimesOutAndCanBeGivenUp()
    {
        var bluez = await RunAsync(_standIns!, prepare: b =>
        {
            b.AddNearby("Silent", "", PairWith.Silence);
            b.AddNearby("Mouse", "input-mouse");
        });
        var bluetooth = await StartAsync(pairTimeout: TimeSpan.FromSeconds(1));
        await bluetooth.SearchAsync();
        var state = await UntilAsync(s => s.Devices.Count == 2, "the devices");
        var (silent, mouse) = (Named(state, "Silent").Id, Named(state, "Mouse").Id);
        Assert.Equal(BluetoothResult.NoAnswer, await bluetooth.PairAsync(silent));
        Assert.Contains("CancelPairing", bluez.Calls());

        var pairing = bluetooth.PairAsync(silent);
        await UntilAsync(s => Named(s, "Silent").Work == BluetoothWork.Pairing, "pairing");
        // Asked twice, it is the same one.
        var same = bluetooth.PairAsync(silent);
        await bluetooth.CancelPairingAsync();
        Assert.Equal(BluetoothResult.Canceled, await pairing);
        Assert.Equal(BluetoothResult.Canceled, await same);

        // Another device takes its place.
        pairing = bluetooth.PairAsync(silent);
        await UntilAsync(s => Named(s, "Silent").Work == BluetoothWork.Pairing, "pairing");
        Assert.Equal(BluetoothResult.Done, await bluetooth.PairAsync(mouse));
        Assert.Equal(BluetoothResult.Canceled, await pairing);
    }

    [Fact]
    public async Task ADeviceBlueZDroppedIsFoundAgain()
    {
        var bluez = await RunAsync(_standIns!, prepare: b =>
        {
            b.AddNearby("Mouse", "input-mouse");
            b.AddNearby("Gone", "phone");
        });
        var bluetooth = await StartAsync(searchTime: TimeSpan.FromSeconds(1));
        await bluetooth.SearchAsync();
        var state = await UntilAsync(s => s.Devices.Count == 2, "the devices");
        var (mouse, gone) = (Named(state, "Mouse").Id, Named(state, "Gone").Id);
        await UntilAsync(s => !s.Searching, "the end of the search");
        bluez.DropFound();
        bluez.Leave(gone);
        await Task.Delay(100, Token);
        Assert.Equal(BluetoothResult.Done, await bluetooth.PairAsync(mouse));
        Assert.Equal(BluetoothResult.NotFound, await bluetooth.PairAsync(gone));
        // The answer can come before the state that goes with it.
        await UntilAsync(s => !s.Searching, "the end of the second search");
    }

    [Fact]
    public async Task ADeviceThatLeavesWhilePairingEndsIt()
    {
        var bluez = await RunAsync(_standIns!, prepare: b => b.AddNearby("Phone", "phone", PairWith.Compare));
        var bluetooth = await StartAsync();
        await bluetooth.SearchAsync();
        var phone = Named(await UntilAsync(s => Has(s, "Phone"), "the phone"), "Phone").Id;
        var pairing = bluetooth.PairAsync(phone);
        await UntilAsync(s => s.Request is not null, "the question");
        bluez.Leave(phone);
        Assert.NotEqual(BluetoothResult.Done, await pairing.WaitAsync(Patience, Token));
        await UntilAsync(s => s.Request is null, "no question");
    }

    [Fact]
    public async Task BlueZEndingWhilePairingEndsIt()
    {
        using (var first = await ConnectAsync())
        {
            await RunAsync(first, prepare: b => b.AddNearby("Phone", "phone", PairWith.Compare));
            var bluetooth = await StartAsync(callTimeout: TimeSpan.FromSeconds(1));
            await bluetooth.SearchAsync();
            var phone = Named(await UntilAsync(s => Has(s, "Phone"), "the phone"), "Phone").Id;
            var pairing = bluetooth.PairAsync(phone);
            await UntilAsync(s => s.Request is not null, "the question");
            first.Dispose();
            Assert.NotEqual(BluetoothResult.Done, await pairing.WaitAsync(Patience, Token));
        }
        await UntilAsync(s => s == BluetoothState.None, "nothing");
    }

    [Fact]
    public async Task DevicesThatAskAreRefusedUnlessWanted()
    {
        var (phone, speaker) = ("", "");
        var bluez = await RunAsync(_standIns!, prepare: b =>
        {
            phone = b.AddNearby("Phone", "phone");
            speaker = b.AddNearby("Speaker", "audio-card");
        });
        var bluetooth = await StartAsync();
        Assert.Equal("org.bluez.Error.Rejected", await bluez.AskAsync(phone, PairWith.Compare).WaitAsync(Patience, Token));
        Assert.Null(bluetooth.State.Request);
        Assert.Empty(bluetooth.State.Devices);

        await bluetooth.AcceptRequestsAsync(true);
        Assert.Contains("RequestDefaultAgent", bluez.Calls());
        var asking = bluez.AskAsync(phone, PairWith.Compare);
        var state = await UntilAsync(s => s.Request is not null, "the question");
        Assert.True(state.Request is { Name: "Phone", Step: PairingStep.CompareCode, Code: "000007", Incoming: true });
        // It has a row for the question, although no search found it.
        Assert.Equal(BluetoothWork.Pairing, Named(state, "Phone").Work);
        // One at a time.
        Assert.Equal("org.bluez.Error.Rejected", await bluez.AskAsync(speaker, PairWith.Nothing).WaitAsync(Patience, Token));
        Assert.True(await bluetooth.AnswerAsync(state.Request!, true));
        Assert.Equal("yes", await asking.WaitAsync(Patience, Token));
        await UntilAsync(s => Named(s, "Phone") is { Paired: true, Work: BluetoothWork.None }, "the phone");
        await UntilAsync(_ => bluez.Calls().Any(c => c.StartsWith("Trusted=", StringComparison.Ordinal)), "trust");

        // Without a code, it is still a question.
        asking = bluez.AskAsync(speaker, PairWith.Nothing);
        state = await UntilAsync(s => s.Request is not null, "the second question");
        Assert.True(state.Request is { Step: PairingStep.Allow, Code: "", Incoming: true });
        Assert.True(await bluetooth.AnswerAsync(state.Request!, false));
        Assert.Equal("org.bluez.Error.Rejected", await asking.WaitAsync(Patience, Token));

        // Nobody looks anymore.
        asking = bluez.AskAsync(speaker, PairWith.Nothing);
        await UntilAsync(s => s.Request is not null, "the third question");
        await bluetooth.AcceptRequestsAsync(false);
        Assert.Equal("org.bluez.Error.Rejected", await asking.WaitAsync(Patience, Token));
        await UntilAsync(s => s.Request is null, "no question");

        // BlueZ gives up.
        await bluetooth.AcceptRequestsAsync(true);
        asking = bluez.AskAsync(speaker, PairWith.Nothing);
        await UntilAsync(s => s.Request is not null, "the fourth question");
        Assert.Equal("yes", await bluez.CancelAskingAsync());
        await UntilAsync(s => s.Request is null, "no question");
        await asking.WaitAsync(Patience, Token);
    }

    [Fact]
    public async Task OnlyPairedDevicesMayUseServices()
    {
        var (known, unknown) = ("", "");
        var bluez = await RunAsync(_standIns!, prepare: b =>
        {
            known = b.AddPaired("Buds", "audio-headset");
            unknown = b.AddNearby("Stranger", "phone");
        });
        await StartAsync();
        Assert.Equal("yes", await bluez.AuthorizeAsync(known));
        Assert.Equal("org.bluez.Error.Rejected", await bluez.AuthorizeAsync(unknown));
    }

    [Fact]
    public async Task OnlyBlueZMayAsk()
    {
        await RunAsync(_standIns!, prepare: b => b.AddPaired("Buds", "audio-headset"));
        var bluetooth = await StartAsync();
        await bluetooth.AcceptRequestsAsync(true);
        using var other = await ConnectAsync();
        var refused = 0;
        // The service's own name is not known here: ask everybody.
        foreach (var name in await other.ListServicesAsync())
        {
            if (!name.StartsWith(':') || name == other.UniqueName)
                continue;
            MessageBuffer message;
            using (var writer = other.GetMessageWriter())
            {
                writer.WriteMethodCallHeader(name, PairingAgent.ObjectPath, "org.bluez.Agent1", "RequestConfirmation", "ou");
                writer.WriteObjectPath(BlueZStandIn.AdapterPath + "/dev_02_00_00_00_01_01");
                writer.WriteUInt32(1);
                message = writer.CreateMessage();
            }
            var e = await Assert.ThrowsAsync<DBusErrorReplyException>(() => other.CallMethodAsync(message).WaitAsync(Patience, Token));
            if (e.ErrorName == "org.freedesktop.DBus.Error.AccessDenied")
                refused++;
        }
        Assert.Equal(1, refused);
        Assert.Null(bluetooth.State.Request);
    }

    [Fact]
    public async Task DevicesAreConnectedDisconnectedAndForgotten()
    {
        var buds = "";
        var bluez = await RunAsync(_standIns!, prepare: b => buds = b.AddPaired("Buds", "audio-headset"));
        var bluetooth = await StartAsync();
        Assert.Equal(BluetoothResult.Done, await bluetooth.ConnectAsync(buds));
        await UntilAsync(s => s.Devices[0].Connected, "connected");
        Assert.True(await bluetooth.DisconnectAsync(buds));
        await UntilAsync(s => s.Devices[0] is { Connected: false, Work: BluetoothWork.None }, "disconnected");

        bluez.Hang = true;
        var connecting = bluetooth.ConnectAsync(buds);
        await UntilAsync(s => s.Devices[0].Work == BluetoothWork.Connecting && bluez.Calls()[^1] == "Connect", "connecting");
        Assert.True(await bluetooth.DisconnectAsync(buds));
        Assert.Equal(BluetoothResult.Canceled, await connecting);

        Assert.True(await bluetooth.ForgetAsync(buds));
        await UntilAsync(s => s.Devices.Count == 0, "forgotten");
        Assert.False(await bluetooth.ForgetAsync(buds));
        Assert.Equal(BluetoothResult.NotFound, await bluetooth.ConnectAsync(buds));
    }

    [Theory]
    [InlineData("Failed", "br-connection-page-timeout", BluetoothResult.NoAnswer)]
    [InlineData("Failed", "br-connection-key-missing", BluetoothResult.Forgotten)]
    [InlineData("Failed", "br-connection-refused", BluetoothResult.Refused)]
    [InlineData("BREDR.ProfileUnavailable", "", BluetoothResult.NotSupported)]
    [InlineData("AlreadyConnected", "Already Connected", BluetoothResult.Done)]
    [InlineData("Failed", "Something else", BluetoothResult.Failed)]
    public async Task AFailedConnectionSaysWhy(string name, string text, BluetoothResult expected)
    {
        var buds = "";
        await RunAsync(_standIns!, prepare: b =>
        {
            buds = b.AddPaired("Buds", "audio-headset");
            b.ConnectError = (name, text);
        });
        var bluetooth = await StartAsync();
        Assert.Equal(expected, await bluetooth.ConnectAsync(buds));
        Assert.Equal(BluetoothWork.None, (await UntilAsync(s => s.Devices[0].Work == BluetoothWork.None, "the end")).Devices[0].Work);
    }

    [Fact]
    public async Task ItIsVisibleForALimitedTime()
    {
        var bluez = await RunAsync(_standIns!);
        var bluetooth = await StartAsync();
        Assert.True(await bluetooth.SetVisibleAsync(true));
        await UntilAsync(s => s.Visible, "visible");
        // The limit first.
        var calls = bluez.Calls();
        Assert.StartsWith("DiscoverableTimeout=", calls[^2], StringComparison.Ordinal);
        Assert.Contains("180", calls[^2], StringComparison.Ordinal);
        Assert.StartsWith("Discoverable=", calls[^1], StringComparison.Ordinal);
        Assert.True(await bluetooth.SetVisibleAsync(false));
        await UntilAsync(s => !s.Visible, "hidden");
    }

    [Fact]
    public async Task WithoutARadioSwitchTheAdapterIsTurnedOff()
    {
        var bluez = await RunAsync(_standIns!, prepare: b => b.AddNearby("Mouse", "input-mouse"));
        var bluetooth = await StartAsync();
        await bluetooth.SearchAsync();
        await UntilAsync(s => Has(s, "Mouse"), "the mouse");
        Assert.True(await bluetooth.SetOnAsync(false));
        await UntilAsync(s => s is { Available: true, On: false, Searching: false, Devices.Count: 0 }, "off");
        Assert.False(await bluetooth.SearchAsync());
        // Not ready at once.
        bluez.Busy = 2;
        Assert.True(await bluetooth.SetOnAsync(true));
        await UntilAsync(s => s.On, "on");
    }

    /// <summary>A kernel with one Bluetooth radio: what is written to it comes back, and the adapter follows.</summary>
    sealed class Radio : IDisposable
    {
        readonly AnonymousPipeServerStream _kernel = new(PipeDirection.Out);
        readonly SerialContext _context = new("test", _ => { });
        BlueZStandIn? _bluez;
        readonly bool _away;

        public Radio(bool away)
        {
            _away = away;
            Switch = new RadioSwitch(_context, () => new AnonymousPipeClientStream(PipeDirection.In, _kernel.ClientSafePipeHandle), () => new Device(this));
        }

        public SynchronizationContext Context => _context;

        public RadioSwitch Switch { get; }

        public List<string> Written { get; } = [];

        public void Start(BlueZStandIn bluez, bool off = false, bool held = false)
        {
            _bluez = bluez;
            Say(0, off, held);
            Assert.True(Switch.Start());
        }

        public void Say(byte what, bool off, bool held = false) =>
            _kernel.Write([3, 0, 0, 0, 2, what, off ? (byte)1 : (byte)0, held ? (byte)1 : (byte)0]);

        sealed class Device(Radio radio) : MemoryStream
        {
            public override void Write(ReadOnlySpan<byte> buffer)
            {
                radio.Written.Add(Convert.ToHexStringLower(buffer));
                var off = buffer[6] != 0;
                radio.Say(2, off);
                radio._bluez!.SetBlocked(off, radio._away);
            }
        }

        public void Dispose()
        {
            Switch.Dispose();
            _kernel.Dispose();
            _context.Dispose();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OffIsTheRadioSwitch(bool adapterGoesAway)
    {
        using var radio = new Radio(adapterGoesAway);
        var bluez = await RunAsync(_standIns!);
        radio.Start(bluez);
        var bluetooth = await StartAsync(radio.Context, radio.Switch);
        await UntilAsync(s => s.On, "on");
        Assert.True(await bluetooth.SetOnAsync(false));
        // It can be turned on again, also without its adapter.
        await UntilAsync(s => s is { Available: true, On: false }, "off");
        Assert.True(await bluetooth.SetOnAsync(true));
        await UntilAsync(s => s.On, "on again");
        // Bluetooth alone, off and on.
        Assert.Equal(["0000000002030100", "0000000002030000"], radio.Written);
        await bluetooth.DisposeAsync();
    }

    [Fact]
    public async Task ASwitchOnTheComputerHoldsItOff()
    {
        using var radio = new Radio(false);
        var bluez = await RunAsync(_standIns!, on: false);
        radio.Start(bluez, held: true);
        var bluetooth = await StartAsync(radio.Context, radio.Switch);
        await UntilAsync(s => s is { Available: true, On: false, SwitchedOff: true }, "held off");
        Assert.False(await bluetooth.SetOnAsync(true));
        radio.Say(2, false);
        await UntilAsync(s => !s.SwitchedOff, "released");
        await bluetooth.DisposeAsync();
    }

    [Fact]
    public async Task WithoutABusItDoesNotStart()
    {
        await using var bluetooth = new BluetoothService("unix:path=/nonexistent/bus");
        Assert.False(await bluetooth.StartAsync());
        Assert.Equal(BluetoothState.None, bluetooth.State);
    }
}
