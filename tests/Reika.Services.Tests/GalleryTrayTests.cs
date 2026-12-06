// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using System.Diagnostics;
using Reika.UI.Tests;

namespace Reika.Services.Tests;

/// <summary>
/// Tray items on the gallery's panel, under <c>reika-comp</c> headless,
/// with the items on a private bus (<c>--tray-bus</c>). The session bus the
/// compositor gives programs does not exist, so the other host
/// (<c>--tray</c>) shows that a missing bus is not a failure.
/// </summary>
public sealed class GalleryTrayTests
{
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task ATrayItemsMenuOpensOnThePanelAndClosesOnAClickOutside()
    {
        var program = HeadlessCompositor.Program;
        Assert.SkipWhen(program is null, "No reika-comp: set REIKA_COMP, or build the reika-comp checkout beside this one.");
        Assert.SkipWhen(PrivateBus.Daemon is null, "No dbus-daemon.");
        await using var bus = await PrivateBus.StartAsync();
        // The panel is 44 high at the bottom of 640x480, and the tray's last
        // button, 32 wide, ends 12 from the right edge.
        using var comp = await HeadlessCompositor.StartAsync(program!,
            outputs: ["640x480"],
            script: """
                wait-windows 1 20000
                wait 5000
                # No Activate: the menu opens instead. Near the button's
                # corner, away from its letter.
                click 599 445
                wait 2500
                click 320 200
                wait 1500
                click 612 458
                wait 2500
                # The menu opens upward from the button: its last entry.
                click 600 420
                wait 60000
                """);
        using var gallery = new Output(comp.Start(HeadlessCompositor.Gallery, ["--panel", "--tray", "--tray-bus", bus.Address]));

        await gallery.WaitFor(l => l == "tray[bus]: started, the watcher");
        await using var item = await TestItem.StartAsync(bus.Address, Behavior.Steam);
        await gallery.WaitFor(l => l.StartsWith("tray[session]: not started", StringComparison.Ordinal)
            || l.StartsWith("tray[session]: cannot reach", StringComparison.Ordinal));
        await gallery.WaitFor(l => l.Contains($"{item.Service}: Ready, 'Test Steam'", StringComparison.Ordinal));

        // A click: Activate fails, and the menu shows at once, then fills in.
        await gallery.WaitFor(l => l.EndsWith(": menu opened", StringComparison.Ordinal));
        await gallery.WaitFor(l => l.Contains(": menu Ready, 10 entries", StringComparison.Ordinal));
        Assert.Contains("Activate (unknown)", item.Calls);
        // A click outside closes it.
        await gallery.WaitFor(l => l.EndsWith(": menu closed", StringComparison.Ordinal));
        // Opened again, and its last entry clicked.
        await gallery.WaitFor(l => l.Contains(": menu entry 12 '_Quit'", StringComparison.Ordinal));
        var waited = Stopwatch.StartNew();
        while (!item.Calls.Contains("Event 12 clicked") && waited.Elapsed < Patience)
            await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Contains("Event 12 clicked", item.Calls);
    }

    [Fact]
    public async Task ASlowMenuShowsLoadingThenItsEntriesWhereTheyFit()
    {
        var program = HeadlessCompositor.Program;
        Assert.SkipWhen(program is null, "No reika-comp: set REIKA_COMP, or build the reika-comp checkout beside this one.");
        Assert.SkipWhen(PrivateBus.Daemon is null, "No dbus-daemon.");
        await using var bus = await PrivateBus.StartAsync();
        using var comp = await HeadlessCompositor.StartAsync(program!,
            outputs: ["640x480"],
            script: """
                wait-windows 1 20000
                wait 5000
                click 612 458
                wait 2500
                click 600 420
                wait 60000
                """);
        using var gallery = new Output(comp.Start(HeadlessCompositor.Gallery, ["--panel", "--tray-bus", bus.Address]));

        await gallery.WaitFor(l => l == "tray[bus]: started, the watcher");
        await using var item = await TestItem.StartAsync(bus.Address, Behavior.IsSlowMenu);
        await gallery.WaitFor(l => l.Contains(": menu Ready, 10 entries", StringComparison.Ordinal)
            && l.EndsWith(", after a loading menu", StringComparison.Ordinal));
        // The filled menu is placed anew: its last entry is above the button.
        await gallery.WaitFor(l => l.Contains(": menu entry 12 '_Quit'", StringComparison.Ordinal));
        Assert.DoesNotContain(item.Calls, c => c.StartsWith("Activate", StringComparison.Ordinal));
    }

    /// <summary>A program's standard output, line by line.</summary>
    sealed class Output : IDisposable
    {
        readonly Process _process;
        readonly ConcurrentQueue<string> _lines = new();
        readonly ConcurrentQueue<string> _errors = new();

        public Output(Process process)
        {
            _process = process;
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                    _lines.Enqueue(e.Data);
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                    _errors.Enqueue(e.Data);
            };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }

        public async Task WaitFor(Func<string, bool> match)
        {
            var waited = Stopwatch.StartNew();
            while (!_lines.Any(match))
            {
                if (waited.Elapsed > Patience || _process.HasExited)
                    Assert.Fail($"Not seen in time. Output:\n{string.Join('\n', _lines)}\nErrors:\n{string.Join('\n', _errors)}");
                await Task.Delay(50, TestContext.Current.CancellationToken);
            }
        }

        public void Dispose()
        {
            if (!_process.HasExited)
                _process.Kill();
            _process.WaitForExit();
            _process.Dispose();
        }
    }
}
