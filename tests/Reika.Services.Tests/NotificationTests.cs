// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using System.Diagnostics;
using Reika.Services.Notifications;
using Sender = Reika.Services.Tests.Senders.Notifications;
using Tmds.DBus.Protocol;

namespace Reika.Services.Tests;

/// <summary>
/// The notification server on a private bus, against a program that
/// sends notifications, and against <c>notify-send</c>.
/// </summary>
public sealed class NotificationTests : IAsyncLifetime
{
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    static CancellationToken Token => TestContext.Current.CancellationToken;

    PrivateBus? _bus;
    readonly List<IAsyncDisposable> _cleanup = [];
    readonly List<IDisposable> _connections = [];
    readonly ConcurrentQueue<string> _log = new();
    readonly ConcurrentQueue<NotificationEventArgs> _notified = new();
    readonly ConcurrentQueue<uint> _withdrawn = new();

    public async ValueTask InitializeAsync()
    {
        Assert.SkipWhen(PrivateBus.Daemon is null, "No dbus-daemon.");
        _bus = await PrivateBus.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var c in _connections)
            c.Dispose();
        foreach (var d in Enumerable.Reverse(_cleanup))
            await d.DisposeAsync();
        if (_bus is not null)
            await _bus.DisposeAsync();
    }

    async Task<NotificationServer> ServerAsync(bool watch = true)
    {
        var server = new NotificationServer(_bus!.Address, version: "test");
        server.Diagnostic += (_, what) => _log.Enqueue(what);
        if (watch)
        {
            server.Notified += (_, e) => _notified.Enqueue(e);
            server.Withdrawn += (_, id) => _withdrawn.Enqueue(id);
        }
        _cleanup.Add(server);
        Assert.True(await server.StartAsync(), string.Join("\n", _log));
        return server;
    }

    /// <summary>A program on the bus, with the server's proxy.</summary>
    async Task<(DBusConnection Connection, Sender Proxy)> SenderAsync()
    {
        var connection = new DBusConnection(_bus!.Address);
        _connections.Add(connection);
        await connection.ConnectAsync();
        return (connection, new Sender(connection, NotificationServer.BusName, "/org/freedesktop/Notifications"));
    }

    static Task<uint> Send(Sender proxy, string summary, uint replaces = 0, string[]? actions = null,
        Dictionary<string, VariantValue>? hints = null, int timeout = -1, string body = "") =>
        proxy.NotifyAsync("Tests", replaces, "dialog-information", summary, body, actions ?? [], hints ?? [], timeout);

    async Task<T> UntilAsync<T>(Func<T?> read, string what)
    {
        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < Patience)
        {
            if (read() is { } value && value is not false)
                return value;
            await Task.Delay(20, Token);
        }
        Assert.Fail($"{what} did not happen in {Patience.TotalSeconds} s. Log:\n{string.Join("\n", _log)}");
        return default!;
    }

    async Task<NotificationEventArgs> NextAsync(string what) =>
        await UntilAsync(() => _notified.TryDequeue(out var e) ? e : null, what);

    [Fact]
    public async Task TakesTheNameAndAnswersAsTheSpecificationSays()
    {
        var server = await ServerAsync();
        await UntilAsync(() => server.OwnsName, "taking the name");
        var (_, proxy) = await SenderAsync();
        var info = await proxy.GetServerInformationAsync();
        Assert.Equal(("Reika", "ReikaDE", "test", "1.2"), info);
        var capabilities = await proxy.GetCapabilitiesAsync();
        Assert.Contains("actions", capabilities);
        Assert.Contains("body-markup", capabilities);
        Assert.Contains("persistence", capabilities);
    }

    [Fact]
    public async Task ANotificationArrivesWithItsHints()
    {
        await ServerAsync();
        var (connection, proxy) = await SenderAsync();
        var id = await Send(proxy, "Mail", actions: ["default", "Open", "reply", "Reply", "odd"], hints: new()
        {
            // An int where a byte is meant, as some programs send it.
            ["urgency"] = VariantValue.Int32(2),
            ["category"] = "email.arrived",
            ["desktop-entry"] = "org.example.Mail.desktop",
            ["transient"] = true,
            ["value"] = VariantValue.Int32(250),
        }, timeout: 3000, body: "<b>Ada</b> wrote");
        var e = await NextAsync("the notification");
        var n = e.Notification;
        Assert.False(e.Replaces);
        Assert.Equal(id, n.Id);
        Assert.Equal(connection.UniqueName, n.Sender);
        Assert.Equal(("Tests", "dialog-information", "Mail", "<b>Ada</b> wrote"), (n.AppName, n.AppIcon, n.Summary, n.Body));
        Assert.True(n.HasDefaultAction);
        Assert.Equal([new NotificationAction("reply", "Reply")], n.Actions);
        Assert.Equal(NotificationUrgency.Critical, n.Urgency);
        Assert.Equal("email.arrived", n.Category);
        Assert.Equal("org.example.Mail", n.DesktopEntry);
        Assert.True(n.Transient);
        Assert.Equal(100, n.Value);
        Assert.Equal(TimeSpan.FromSeconds(3), n.ExpireTimeout);
    }

    [Fact]
    public async Task TimeLimitsAreTheProgramsOrTheServers()
    {
        await ServerAsync();
        var (_, proxy) = await SenderAsync();
        await Send(proxy, "default");
        Assert.Null((await NextAsync("the default")).Notification.ExpireTimeout);
        await Send(proxy, "never", timeout: 0);
        Assert.Equal(TimeSpan.Zero, (await NextAsync("never")).Notification.ExpireTimeout);
    }

    [Fact]
    public async Task PicturesAreKeptOnlyWhenTheyAreConsistent()
    {
        await ServerAsync();
        var (_, proxy) = await SenderAsync();
        static VariantValue Picture(int width, int height, int stride, bool alpha, int channels, int bytes) =>
            VariantValue.Struct(width, height, stride, alpha, 8, channels, VariantValue.Array(new byte[bytes]));

        await Send(proxy, "good", hints: new() { ["image-data"] = Picture(2, 2, 8, true, 4, 16) });
        var good = (await NextAsync("a good picture")).Notification.Image;
        Assert.NotNull(good);
        Assert.Equal((2, 2, 8, true, 16), (good.Width, good.Height, good.RowStride, good.HasAlpha, good.Data.Length));

        // The old name, RGB, and a last row without padding.
        await Send(proxy, "rgb", hints: new() { ["icon_data"] = Picture(3, 2, 12, false, 3, 21) });
        Assert.NotNull((await NextAsync("an RGB picture")).Notification.Image);

        await Send(proxy, "short", hints: new() { ["image-data"] = Picture(4, 4, 16, true, 4, 20) });
        Assert.Null((await NextAsync("too few bytes")).Notification.Image);
        await Send(proxy, "channels", hints: new() { ["image-data"] = Picture(2, 2, 8, true, 3, 16) });
        Assert.Null((await NextAsync("wrong channels")).Notification.Image);
        await Send(proxy, "huge", hints: new() { ["image-data"] = Picture(100_000, 1, 400_000, true, 4, 16) });
        Assert.Null((await NextAsync("too large")).Notification.Image);
        await Send(proxy, "wrong type", hints: new() { ["image-data"] = "picture.png" });
        Assert.Null((await NextAsync("a string")).Notification.Image);
    }

    [Fact]
    public async Task AReplacementKeepsItsNumber()
    {
        await ServerAsync();
        var (_, proxy) = await SenderAsync();
        var first = await Send(proxy, "Copying 1 %");
        await NextAsync("the first");
        var second = await Send(proxy, "Copying 50 %", replaces: first);
        Assert.Equal(first, second);
        var e = await NextAsync("the replacement");
        Assert.True(e.Replaces);
        Assert.Equal("Copying 50 %", e.Notification.Summary);
        // One the server never gave out is a new one.
        var other = await Send(proxy, "Other", replaces: 999);
        Assert.NotEqual(999u, other);
    }

    [Fact]
    public async Task ATagReplacesTheOneWithTheSameTag()
    {
        var server = await ServerAsync();
        var (_, proxy) = await SenderAsync();
        var hints = new Dictionary<string, VariantValue> { ["x-canonical-private-synchronous"] = "volume" };
        var first = await Send(proxy, "Volume 40", hints: hints);
        await NextAsync("the first");
        var second = await Send(proxy, "Volume 45", hints: hints);
        Assert.Equal(first, second);
        Assert.True((await NextAsync("the tagged one")).Replaces);
        // Once it is closed, the tag starts a new one.
        await server.OnContextAsync(() =>
        {
            server.Close(first, NotificationCloseReason.Expired);
            return true;
        });
        var third = await Send(proxy, "Volume 50", hints: hints);
        Assert.NotEqual(first, third);
    }

    [Fact]
    public async Task ClosingIsHeardOnBothSides()
    {
        var server = await ServerAsync();
        var (_, proxy) = await SenderAsync();
        var closed = new ConcurrentQueue<(uint Id, uint Reason)>();
        using var watch = await proxy.WatchNotificationClosedAsync(c => closed.Enqueue(c), emitOnCapturedContext: false);

        var byProgram = await Send(proxy, "by the program");
        await NextAsync("the first");
        await proxy.CloseNotificationAsync(byProgram);
        Assert.Equal(byProgram, await UntilAsync(() => _withdrawn.TryDequeue(out var id) ? (uint?)id : null, "withdrawn"));
        Assert.Equal((byProgram, 3u), await UntilAsync(() => closed.TryDequeue(out var c) ? c : ((uint, uint)?)null, "closed by the program"));
        // Again, or one that never was: no error, and nothing heard.
        await proxy.CloseNotificationAsync(byProgram);
        await proxy.CloseNotificationAsync(12345);

        var expired = await Send(proxy, "expires");
        await NextAsync("the second");
        await server.OnContextAsync(() =>
        {
            server.Close(expired, NotificationCloseReason.Expired);
            // Twice: the program hears it once.
            server.Close(expired, NotificationCloseReason.Dismissed);
            return true;
        });
        Assert.Equal((expired, 1u), await UntilAsync(() => closed.TryDequeue(out var c) ? c : ((uint, uint)?)null, "expired"));
        await Task.Delay(200, Token);
        Assert.Empty(closed);
        Assert.Empty(await server.OnContextAsync(() => server.Open));
    }

    [Fact]
    public async Task AnActionClosesItUnlessItIsResident()
    {
        var server = await ServerAsync();
        var (_, proxy) = await SenderAsync();
        var events = new ConcurrentQueue<string>();
        using var invoked = await proxy.WatchActionInvokedAsync(a => events.Enqueue($"{a.Id} {a.ActionKey}"), emitOnCapturedContext: false);
        using var closed = await proxy.WatchNotificationClosedAsync(c => events.Enqueue($"{c.Id} closed {c.Reason}"), emitOnCapturedContext: false);

        var plain = await Send(proxy, "plain", actions: ["default", "", "open", "Open"]);
        await NextAsync("the plain one");
        Assert.False(await server.OnContextAsync(() => server.Invoke(plain, "open")));
        await UntilAsync(() => events.Count >= 2, "the action and the close");
        Assert.Equal([$"{plain} open", $"{plain} closed 2"], events.ToArray());

        events.Clear();
        var resident = await Send(proxy, "resident", actions: ["play", "Play"], hints: new() { ["resident"] = true });
        await NextAsync("the resident one");
        Assert.True(await server.OnContextAsync(() => server.Invoke(resident, "play")));
        await UntilAsync(() => events.Count >= 1, "the action");
        await Task.Delay(200, Token);
        Assert.Equal([$"{resident} play"], events.ToArray());
        Assert.Contains(resident, await server.OnContextAsync(() => server.Open));
    }

    [Fact]
    public async Task TheHostShowsItsOwn()
    {
        var server = await ServerAsync();
        var (_, proxy) = await SenderAsync();
        var signals = new ConcurrentQueue<string>();
        using var invoked = await proxy.WatchActionInvokedAsync(a => signals.Enqueue($"{a.Id} {a.ActionKey}"), emitOnCapturedContext: false);
        var chosen = new ConcurrentQueue<string>();
        server.OwnInvoked += (id, key) => chosen.Enqueue($"{id} {key}");
        var mine = new Reika.Services.Notifications.Notification { Id = 0, AppName = "Host", Summary = "Mine", Actions = [new NotificationAction("open", "Open")] };

        // It has a number of its own, also beside a program's.
        var first = await server.OnContextAsync(() => server.Show(mine));
        Assert.Equal(first, (await NextAsync("the host's")).Notification.Id);
        var other = await Send(proxy, "a program's", actions: ["open", "Open"]);
        await NextAsync("the program's");
        Assert.NotEqual(first, other);

        // The choice goes to the host, not to programs.
        Assert.False(await server.OnContextAsync(() => server.Invoke(first, "open")));
        Assert.Equal([$"{first} open"], chosen.ToArray());
        Assert.False(await server.OnContextAsync(() => server.Invoke(other, "open")));
        await UntilAsync(() => signals.Count >= 1, "the program's action");
        Assert.Equal([$"{other} open"], signals.ToArray());
        Assert.Single(chosen);

        // Taken away, it is gone everywhere.
        var second = await server.OnContextAsync(() => server.Show(mine));
        await NextAsync("the second");
        await server.OnContextAsync(() =>
        {
            server.Withdraw(second);
            return true;
        });
        await UntilAsync(() => _withdrawn.Contains(second), "taken away");
        Assert.DoesNotContain(second, await server.OnContextAsync(() => server.Open));
    }

    [Fact]
    public async Task ASecondServerWaitsForTheName()
    {
        var first = await ServerAsync();
        await UntilAsync(() => first.OwnsName, "the first taking the name");
        var second = await ServerAsync(watch: false);
        await Task.Delay(200, Token);
        Assert.False(second.OwnsName);
        await first.DisposeAsync();
        await UntilAsync(() => second.OwnsName, "the second taking the name");
    }

    [Fact]
    public async Task NotifySendIsServed()
    {
        Assert.SkipWhen(!File.Exists("/usr/bin/notify-send"), "No notify-send.");
        await ServerAsync();
        var info = new ProcessStartInfo("/usr/bin/notify-send")
        {
            ArgumentList =
            {
                "-u", "critical", "-a", "Backup", "-i", "drive-harddisk", "-c", "transfer.complete",
                "-h", "string:x-canonical-private-synchronous:backup", "-h", "int:value:42",
                "-p", "Backup done", "12 files & 3 folders",
            },
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        info.Environment["DBUS_SESSION_BUS_ADDRESS"] = _bus!.Address;
        using var process = Process.Start(info)!;
        var printed = await process.StandardOutput.ReadToEndAsync(Token);
        await process.WaitForExitAsync(Token);
        Assert.Equal(0, process.ExitCode);
        var n = (await NextAsync("notify-send's notification")).Notification;
        Assert.Equal(printed.Trim(), n.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        // libnotify 0.8 sends the icon as image-path, which may be a name.
        Assert.Equal(("Backup", "Backup done", "12 files & 3 folders"), (n.AppName, n.Summary, n.Body));
        Assert.Contains("drive-harddisk", new[] { n.AppIcon, n.ImagePath });
        Assert.Equal((NotificationUrgency.Critical, "transfer.complete", 42), (n.Urgency, n.Category, n.Value));
    }
}
