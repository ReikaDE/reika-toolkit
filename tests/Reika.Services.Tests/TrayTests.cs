// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using System.Diagnostics;
using Reika.Services.Tray;

namespace Reika.Services.Tests;

/// <summary>
/// The tray host against items that behave and items that do not, on a
/// private bus: the rules the tray spike found.
/// </summary>
public sealed class TrayTests : IAsyncLifetime
{
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    static CancellationToken Token => TestContext.Current.CancellationToken;

    PrivateBus? _bus;
    readonly List<IAsyncDisposable> _cleanup = [];
    readonly ConcurrentQueue<string> _log = new();

    public async ValueTask InitializeAsync()
    {
        Assert.SkipWhen(PrivateBus.Daemon is null, "No dbus-daemon.");
        _bus = await PrivateBus.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var d in Enumerable.Reverse(_cleanup))
            await d.DisposeAsync();
        if (_bus is not null)
            await _bus.DisposeAsync();
    }

    string Bus => _bus!.Address;

    /// <summary>Shorter limits, so failing calls fail quickly.</summary>
    static readonly TrayOptions Quick = new()
    {
        MenuTimeout = TimeSpan.FromMilliseconds(800),
        AboutToShowTimeout = TimeSpan.FromMilliseconds(200),
        CallTimeout = TimeSpan.FromMilliseconds(800),
        PropertiesTimeout = TimeSpan.FromMilliseconds(500),
        FirstRetry = TimeSpan.FromMilliseconds(200),
        LongestRetry = TimeSpan.FromMilliseconds(400),
    };

    async Task<TrayHost> HostAsync(TrayOptions? options = null)
    {
        var host = new TrayHost(Bus, options ?? Quick);
        host.Diagnostic += (_, what) => _log.Enqueue(what);
        _cleanup.Add(host);
        Assert.True(await host.StartAsync(), string.Join("\n", _log));
        return host;
    }

    async Task<TestItem> ItemAsync(Behavior behavior, int number = 1)
    {
        var item = await TestItem.StartAsync(Bus, behavior, number);
        _cleanup.Add(item);
        return item;
    }

    /// <summary>Waits until a condition, read on the host's context, holds.</summary>
    async Task<T> UntilAsync<T>(TrayHost host, Func<T?> read, string what)
    {
        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < Patience)
        {
            if (await host.OnContextAsync(read) is { } value && value is not false)
                return value;
            await Task.Delay(20, Token);
        }
        Assert.Fail($"{what} did not happen in {Patience.TotalSeconds} s. Log:\n{string.Join("\n", _log)}");
        return default!;
    }

    Task<TrayItem> ItemOfAsync(TrayHost host, TestItem item, TrayItemState state = TrayItemState.Ready) =>
        UntilAsync(host, () => host.Items.FirstOrDefault(i => i.Service == item.Service && i.State == state),
            $"{item.Service} {state}");

    [Fact]
    public async Task TheHostIsTheWatcherWhenNobodyIs()
    {
        var host = await HostAsync();
        Assert.True(host.OwnsWatcher);
        var other = await HostAsync();
        Assert.False(other.OwnsWatcher);

        var test = await ItemAsync(Behavior.Normal);
        await ItemOfAsync(host, test);
        // The second host follows the first: it hears of items from it.
        await ItemOfAsync(other, test);
    }

    [Fact]
    public async Task ItemsShowAtOnceAndFillInLater()
    {
        var host = await HostAsync();
        var added = new TaskCompletionSource<(TrayItemState State, string Name)>();
        host.ItemAdded += (_, i) => added.TrySetResult((i.State, i.Name));
        var test = await ItemAsync(Behavior.Normal);

        var first = await added.Task.WaitAsync(Patience, Token);
        Assert.Equal(TrayItemState.Loading, first.State);
        Assert.Equal(test.Service, first.Name);

        var item = await ItemOfAsync(host, test);
        Assert.Equal(test.Title, item.Name);
        Assert.Equal("test-Normal", item.Id);
        Assert.Equal(TrayItemStatus.Active, item.Status);
        Assert.Equal("dialog-information", item.IconName);
        Assert.Equal(test.Title, item.ToolTipTitle);
        Assert.True(item.HasMenu);
        // The pixmap that does not add up (3x3 in 3 bytes) is dropped.
        var pixmap = Assert.Single(item.IconPixmaps);
        Assert.Equal((2, 1, 8), (pixmap.Width, pixmap.Height, pixmap.Pixels.Length));
    }

    [Theory]
    [InlineData(Behavior.ElectronProperties, "Vesktop", "Vesktop")]
    [InlineData(Behavior.SteamProperties, "Steam", "")]
    public async Task RealProgramsPropertiesAreRead(Behavior behavior, string name, string toolTip)
    {
        var host = await HostAsync();
        var item = await ItemOfAsync(host, await ItemAsync(behavior));
        Assert.Equal(name, item.Name);
        Assert.Equal(toolTip, item.ToolTipTitle);
        Assert.True(item.HasMenu);
        Assert.Equal(TrayMenuState.Ready, (await item.GetMenuAsync()).State);
    }

    [Fact]
    public async Task MenusArriveWithTheirEntriesAndTakeClicks()
    {
        var host = await HostAsync();
        var test = await ItemAsync(Behavior.Normal);
        var item = await ItemOfAsync(host, test);

        var menu = await item.GetMenuAsync();
        Assert.Equal(TrayMenuState.Ready, menu.State);
        Assert.Equal(["_Open Test Normal", "Mute", "", "Mode A", "Mode B", "More", "日本語のラベル", "Hidden", "", "_Quit"],
            menu.Entries.Select(e => e.Label));
        Assert.Contains("AboutToShow 0", test.Calls);
        var mute = menu.Entries[1];
        Assert.Equal((TrayMenuToggle.Check, false), (mute.Toggle, mute.Checked));
        Assert.Equal(TrayMenuEntryKind.Separator, menu.Entries[2].Kind);
        Assert.Equal((TrayMenuToggle.Radio, true), (menu.Entries[3].Toggle, menu.Entries[3].Checked));
        Assert.Equal((TrayMenuToggle.Radio, false), (menu.Entries[4].Toggle, menu.Entries[4].Checked));
        var more = menu.Entries[5];
        Assert.Equal(["Nested action", "Disabled action"], more.Children.Select(e => e.Label));
        Assert.Equal("go-next", more.Children[0].IconName);
        Assert.False(more.Children[1].Enabled);
        Assert.False(menu.Entries[7].Visible);
        // Wrong types for one entry's properties: the defaults, and the rest of the menu stays.
        Assert.Equal(("", true), (menu.Entries[8].Label, menu.Entries[8].Enabled));

        Assert.True(await menu.ClickAsync(mute));
        Assert.Contains("Event 2 clicked", test.Calls);
        Assert.True((await item.GetMenuAsync()).Entries[1].Checked);
    }

    [Fact]
    public async Task AMenuThatHangsIsNotRespondingAndHoldsNothingUp()
    {
        var host = await HostAsync();
        var hangs = await ItemOfAsync(host, await ItemAsync(Behavior.MenuHangs, 1));
        var normal = await ItemOfAsync(host, await ItemAsync(Behavior.Normal, 2));

        var took = Stopwatch.StartNew();
        var hanging = host.OnContextAsync(() => hangs.GetMenuAsync());
        // Meanwhile the context is free, and another menu comes.
        var free = Stopwatch.StartNew();
        await host.OnContextAsync(() => true);
        Assert.True(free.ElapsedMilliseconds < 100, $"the context waited {free.ElapsedMilliseconds} ms");
        var other = await await host.OnContextAsync(() => normal.GetMenuAsync());
        Assert.Equal(TrayMenuState.Ready, other.State);
        Assert.False((await hanging).IsCompleted);

        var menu = await await hanging;
        Assert.Equal(TrayMenuState.NotResponding, menu.State);
        Assert.Empty(menu.Entries);
        Assert.InRange(took.ElapsedMilliseconds, 700, 2000);
    }

    [Fact]
    public async Task AMenuBuiltOnAboutToShowArrivesBuilt()
    {
        var host = await HostAsync();
        var item = await ItemOfAsync(host, await ItemAsync(Behavior.LazyMenu));
        var menu = await item.GetMenuAsync();
        Assert.Equal(TrayMenuState.Ready, menu.State);
        Assert.Equal(10, menu.Entries.Count);
    }

    [Fact]
    public async Task ASlowMenuWithinTheLimitArrives()
    {
        var host = await HostAsync();
        var item = await ItemOfAsync(host, await ItemAsync(Behavior.MenuSlow));
        Assert.Equal(TrayMenuState.Ready, (await item.GetMenuAsync()).State);
    }

    [Fact]
    public async Task AMalformedMenuIsBroken()
    {
        var host = await HostAsync();
        var item = await ItemOfAsync(host, await ItemAsync(Behavior.MenuMalformed));
        var menu = await item.GetMenuAsync();
        Assert.Equal(TrayMenuState.Broken, menu.State);
        Assert.NotNull(menu.Problem);
    }

    [Fact]
    public async Task PropertiesThatDoNotComeAreNotRespondingUntilTheyDo()
    {
        var host = await HostAsync();
        var hangs = await ItemAsync(Behavior.PropertiesHang, 1);
        var late = await ItemAsync(Behavior.PropertiesLate, 2);
        var malformed = await ItemAsync(Behavior.PropertiesMalformed, 3);

        var item = await ItemOfAsync(host, hangs, TrayItemState.NotResponding);
        Assert.Contains("no answer", item.Problem);
        Assert.Equal(hangs.Service, item.Name);
        Assert.NotNull((await ItemOfAsync(host, malformed, TrayItemState.NotResponding)).Problem);
        // Asked again, with backoff, and the late one answers.
        await ItemOfAsync(host, late, TrayItemState.Ready);
        Assert.True(late.PropertyReads >= 2);
        await UntilAsync(host, () => hangs.PropertyReads >= 3, "two retries");
    }

    [Fact]
    public async Task AFloodOfChangeSignalsIsOneRefreshPerInterval()
    {
        var host = await HostAsync(Quick with { Coalesce = TimeSpan.FromMilliseconds(200) });
        var test = await ItemAsync(Behavior.Normal);
        var item = await ItemOfAsync(host, test);
        await Task.Delay(300, Token);
        var before = await host.OnContextAsync(() => item.Refreshes);

        var took = Stopwatch.StartNew();
        for (var burst = 0; burst < 10; burst++)
        {
            test.EmitNewIcon(200);
            await Task.Delay(100, Token);
        }
        await UntilAsync(host, () => item.Signals >= 2000, "2000 signals");
        await Task.Delay(500, Token);
        var refreshes = await host.OnContextAsync(() => item.Refreshes) - before;
        var most = (int)(took.Elapsed.TotalMilliseconds / 200) + 2;
        Assert.InRange(refreshes, 1, most);
    }

    [Fact]
    public async Task AnItemGoesWhenItsProgramLeavesTheBus()
    {
        var host = await HostAsync();
        var other = await HostAsync();
        var test = await ItemAsync(Behavior.Normal);
        await ItemOfAsync(host, test);
        await ItemOfAsync(other, test);
        var removed = new TaskCompletionSource<string>();
        host.ItemRemoved += (_, i) => removed.TrySetResult(i.Service);

        // No StatusNotifierItemUnregistered from the program: it just goes.
        await test.DisposeAsync();
        Assert.Equal(test.Service, await removed.Task.WaitAsync(Patience, Token));
        await UntilAsync(other, () => other.Items.Count == 0, "the following host dropping it");
    }

    [Fact]
    public async Task ActivateFallsBackToTheMenuAndAnyObjectPathIsTaken()
    {
        var host = await HostAsync();
        var test = await ItemAsync(Behavior.Steam);
        Assert.Contains("/org/ayatana/NotificationItem/steam", test.Service);
        var item = await ItemOfAsync(host, test);
        Assert.Equal("/org/ayatana/NotificationItem/steam", item.ObjectPath);

        Assert.Equal(TrayActivation.ShowMenu, await host.OnContextAsync(() => item.ActivateAsync()).Unwrap());
        Assert.Contains("Activate (unknown)", test.Calls);
        Assert.Equal(TrayMenuState.Ready, (await item.GetMenuAsync()).State);

        var normal = await ItemOfAsync(host, await ItemAsync(Behavior.Normal, 2));
        Assert.Equal(TrayActivation.Activated, await normal.ActivateAsync(3, 4));
    }

    [Fact]
    public async Task OtherClicksReachTheProgram()
    {
        var host = await HostAsync();
        var test = await ItemAsync(Behavior.NoMenu);
        var item = await ItemOfAsync(host, test);
        Assert.False(item.HasMenu);
        Assert.Equal(TrayMenuState.ShownByItem, (await item.GetMenuAsync()).State);
        Assert.True(await item.SecondaryActivateAsync());
        Assert.True(await item.ScrollAsync(-1, horizontal: true));
        Assert.Equal(["ContextMenu", "SecondaryActivate", "Scroll -1 horizontal"], test.Calls);
    }

    [Fact]
    public async Task WhenTheWatcherLeavesAFollowingHostTakesOver()
    {
        var first = await HostAsync();
        var second = await HostAsync();
        var test = await ItemAsync(Behavior.Normal);
        await ItemOfAsync(second, test);

        await first.DisposeAsync();
        await UntilAsync(second, () => second.OwnsWatcher, "the second host becoming the watcher");
        // It keeps the items it had, and lists them for others.
        Assert.Single(await second.OnContextAsync(() => second.Items.ToList()));
        var third = await HostAsync();
        await ItemOfAsync(third, test);
    }

    [Fact]
    public async Task AnUnreachableBusIsAResultNotAnException()
    {
        var host = new TrayHost("unix:path=/nonexistent/reika-test-bus", Quick);
        _cleanup.Add(host);
        Assert.False(await host.StartAsync());
    }

    [Theory]
    [InlineData("org.kde.StatusNotifierItem-1-1", "org.kde.StatusNotifierItem-1-1", "/StatusNotifierItem")]
    [InlineData(":1.42/org/ayatana/NotificationItem/steam", ":1.42", "/org/ayatana/NotificationItem/steam")]
    [InlineData("org.example.App/", null, null)]
    [InlineData("/StatusNotifierItem", null, null)]
    [InlineData("noDots", null, null)]
    [InlineData("org.9bad", null, null)]
    [InlineData("org.example.App//x", null, null)]
    [InlineData("", null, null)]
    public void ServiceStrings(string service, string? busName, string? path)
    {
        var ok = TrayHost.TryParse(service, out var b, out var p);
        Assert.Equal(busName is not null, ok);
        if (ok)
            Assert.Equal((busName, path), (b, p));
    }
}
