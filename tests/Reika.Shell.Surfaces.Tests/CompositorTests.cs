// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using System.Text;
using Reika.UI.Tests;

namespace Reika.Shell.Surfaces.Tests;

/// <summary>
/// The gallery's panel, lock, and window list under <c>reika-comp</c>
/// headless, with monitors plugged in and out by the compositor's script.
/// </summary>
public sealed class CompositorTests
{
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task APanelOnEveryOutputFollowsHotPlug()
    {
        var program = HeadlessCompositor.Program;
        Assert.SkipWhen(program is null, "No reika-comp: set REIKA_COMP, or build the reika-comp checkout beside this one.");
        using var comp = await HeadlessCompositor.StartAsync(program!,
            outputs: ["640x480", "960x720*1.5", "640x480"],
            script: """
                wait-windows 1 20000
                wait 3000
                plug 640x480
                wait 3000
                unplug HEADLESS-2
                wait 60000
                """);
        using var gallery = new Lines(comp.Start(HeadlessCompositor.Gallery, ["--panel"]));

        foreach (var name in new[] { "HEADLESS-1", "HEADLESS-2", "HEADLESS-3" })
            await gallery.WaitFor(l => l.StartsWith($"panels: added {name} ", StringComparison.Ordinal));
        // The first frame at the output's scale, not at 1.
        await gallery.WaitFor(l => l == "panel HEADLESS-2: opened, scale 1.5");
        await gallery.WaitFor(l => l == "panels: added HEADLESS-4 (HEADLESS-1, HEADLESS-2, HEADLESS-3, HEADLESS-4)");
        await gallery.WaitFor(l => l == "panels: removed HEADLESS-2 (HEADLESS-1, HEADLESS-3, HEADLESS-4)");
        await gallery.WaitFor(l => l == "panel HEADLESS-2: closed");
    }

    /// <summary>
    /// A window opened while no monitor is connected gets closed, not
    /// configured: it must not stop the program (the shell hung for good).
    /// </summary>
    [Fact]
    public async Task AWindowWithoutAnOutputClosesInsteadOfHanging()
    {
        var program = HeadlessCompositor.Program;
        Assert.SkipWhen(program is null, "No reika-comp: set REIKA_COMP, or build the reika-comp checkout beside this one.");
        var gallery = new FileInfo(HeadlessCompositor.Gallery);
        var path = gallery.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? gallery.FullName;
        using var comp = await HeadlessCompositor.StartAsync(program!,
            outputs: ["640x480"],
            settings: $"""
                version = 1

                [privileged]
                "{path}" = ["lock"]
                """,
            script: """
                wait-windows 1 20000
                wait 3000
                unplug HEADLESS-1
                wait 6000
                plug 640x480 HEADLESS-1
                wait 60000
                """);
        using var lines = new Lines(comp.Start(HeadlessCompositor.Gallery, ["--no-screen", "--panel"]));

        await lines.WaitFor(l => l == "no screen: panel shown");
        await lines.WaitFor(l => l == "no screen: panel closed");
        await lines.WaitFor(l => l == "no screen: lock window shown");
        await lines.WaitFor(l => l == "no screen: lock window closed");
        await lines.WaitFor(l => l == "outputs: HEADLESS-1 640x480");
    }

    /// <summary>Several monitors at once, some rounds: all but the first are at scale 1.5.</summary>
    const int Rounds = 4, Together = 4;

    static readonly string[] Later = [.. from round in Enumerable.Range(1, Rounds)
                                         from monitor in Enumerable.Range(2, Together - 1)
                                         select $"M{monitor}-{round}"];

    static string PlugTogether(string beforeTheLastGo = "") => string.Join('\n', Enumerable.Range(1, Rounds).SelectMany(round => (string[])
    [
        $"plug 640x480 M1-{round}",
        .. Later.Where(n => n.EndsWith($"-{round}", StringComparison.Ordinal)).Select(n => $"plug 960x720*1.5 {n}"),
        "wait 1500",
        round == Rounds ? beforeTheLastGo : "",
        .. Enumerable.Range(1, Together).Select(monitor => $"unplug M{monitor}-{round}"),
        "wait 500",
    ]));

    /// <summary>
    /// Monitors that come back together: a window for the second one could
    /// open on another, whose name was known already.
    /// </summary>
    [Fact]
    public async Task WindowsForMonitorsPluggedInTogetherAreOnTheirOwn()
    {
        var program = HeadlessCompositor.Program;
        Assert.SkipWhen(program is null, "No reika-comp: set REIKA_COMP, or build the reika-comp checkout beside this one.");
        using var comp = await HeadlessCompositor.StartAsync(program!, outputs: ["640x480"],
            script: $"""
                wait-windows 1 20000
                wait 3000
                unplug HEADLESS-1
                wait 500
                {PlugTogether()}
                wait 60000
                """);
        using var gallery = new Lines(comp.Start(HeadlessCompositor.Gallery, ["--panel"]));

        await gallery.WaitFor(l => l == $"panels: removed M{Together}-{Rounds} ()");
        var opened = gallery.All.Where(l => l.Contains(": opened", StringComparison.Ordinal)
            && Later.Any(n => l.StartsWith($"panel {n}:", StringComparison.Ordinal)));
        Assert.Equal(Later.Select(n => $"panel {n}: opened, scale 1.5"), opened);
    }

    /// <summary>
    /// The same while locked, where a second lock window on one monitor is a
    /// protocol error: the lock program ended, and nothing could unlock.
    /// </summary>
    [Fact]
    public async Task MonitorsPluggedInTogetherWhileLockedCanBeUnlocked()
    {
        var program = HeadlessCompositor.Program;
        Assert.SkipWhen(program is null, "No reika-comp: set REIKA_COMP, or build the reika-comp checkout beside this one.");
        var gallery = new FileInfo(HeadlessCompositor.Gallery);
        var path = gallery.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? gallery.FullName;
        using var comp = await HeadlessCompositor.StartAsync(program!, outputs: ["640x480"],
            settings: $"""
                version = 1

                [privileged]
                "{path}" = ["lock"]
                """,
            script: $"""
                wait-windows 1 20000
                wait 3000
                unplug HEADLESS-1
                wait 500
                {PlugTogether("key 30\nkey 48\nkey enter\nwait 60000")}
                """);
        using var lines = new Lines(comp.Start(HeadlessCompositor.Gallery, ["--lock"]));

        await lines.WaitFor(l => l == $"lock: window for {Later[^1]}");
        await lines.WaitFor(l => l == "lock: unlocked");
        Assert.DoesNotContain(lines.All, l => l.StartsWith("lock: finished", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ALockWindowOnEveryOutputUntilUnlocked()
    {
        var program = HeadlessCompositor.Program;
        Assert.SkipWhen(program is null, "No reika-comp: set REIKA_COMP, or build the reika-comp checkout beside this one.");
        var gallery = new FileInfo(HeadlessCompositor.Gallery);
        var path = gallery.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? gallery.FullName;
        using var comp = await HeadlessCompositor.StartAsync(program!,
            outputs: ["640x480", "640x480"],
            // Only listed programs may lock.
            settings: $"""
                version = 1

                [privileged]
                "{path}" = ["lock"]
                """,
            script: """
                wait-windows 1 20000
                wait 3000
                plug 640x480
                wait 2000
                key 30
                key 48
                key enter
                wait 60000
                """);
        using var lines = new Lines(comp.Start(HeadlessCompositor.Gallery, ["--lock"]));

        await lines.WaitFor(l => l == "lock: locked (HEADLESS-1, HEADLESS-2)");
        // A monitor plugged in while locked is locked too.
        await lines.WaitFor(l => l == "lock: window for HEADLESS-3");
        // "ab" and Enter, typed into a lock window.
        await lines.WaitFor(l => l == "lock: unlocked");
        Assert.DoesNotContain(lines.All, l => l.StartsWith("lock: finished", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheWindowListTheDesktopsAndTheLauncher()
    {
        var program = HeadlessCompositor.Program;
        Assert.SkipWhen(program is null, "No reika-comp: set REIKA_COMP, or build the reika-comp checkout beside this one.");
        var gallery = new FileInfo(HeadlessCompositor.Gallery);
        var path = gallery.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? gallery.FullName;
        using var comp = await HeadlessCompositor.StartAsync(program!,
            outputs: ["640x480", "640x480"],
            settings: $"""
                version = 1

                [desktops]
                count = 3
                names = ["Ops", "Net"]

                [privileged]
                "{path}" = ["windows"]
                """,
            script: """
                wait-windows 1 20000
                wait 6000
                move 900 100
                key meta
                wait 60000
                """);
        using var lines = new Lines(comp.Start(HeadlessCompositor.Gallery, ["--windows-act"]));

        await lines.WaitFor(l => l == "windows: known, list True, shell True, desktops True");
        await lines.WaitFor(l => l == "primary: HEADLESS-1");
        await lines.WaitFor(l => l.StartsWith("desktops: 1 Ops*, 2 Net, 3 ", StringComparison.Ordinal));
        await lines.WaitFor(l => l.StartsWith("windows: 1 ", StringComparison.Ordinal)
            && l.Contains(" desktop 1 states Activated attention False on HEADLESS-1", StringComparison.Ordinal));
        // Its own window, driven through the list and the desktops.
        await lines.WaitFor(l => l == "act: on desktop 2");
        await lines.WaitFor(l => l == "act: minimized");
        await lines.WaitFor(l => l == "act: restored");
        await lines.WaitFor(l => l == "act: moved to desktop 3");
        await lines.WaitFor(l => l == "act: moved back");
        // A tap of Meta with the pointer on the second screen.
        await lines.WaitFor(l => l == "launcher: HEADLESS-2");
    }

    [Fact]
    public async Task OtherProgramsSeeNoWindows()
    {
        var program = HeadlessCompositor.Program;
        Assert.SkipWhen(program is null, "No reika-comp: set REIKA_COMP, or build the reika-comp checkout beside this one.");
        using var comp = await HeadlessCompositor.StartAsync(program!, script: "wait 60000");
        using var lines = new Lines(comp.Start(HeadlessCompositor.Gallery, ["--windows"]));
        await lines.WaitFor(l => l.StartsWith("windows: known, ", StringComparison.Ordinal));
        Assert.Contains("windows: known, list False, shell False, desktops True", lines.All);
    }

    /// <summary>A client's standard output, line by line, and its errors for the failure message.</summary>
    sealed class Lines : IDisposable
    {
        readonly Process _process;
        readonly List<string> _lines = [];
        readonly StringBuilder _errors = new();
        readonly SemaphoreSlim _more = new(0);

        public Lines(Process process)
        {
            _process = process;
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data is null)
                    return;
                lock (_lines)
                    _lines.Add(e.Data);
                _more.Release();
            };
            process.ErrorDataReceived += (_, e) =>
            {
                lock (_errors)
                    _errors.AppendLine(e.Data);
            };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }

        public IReadOnlyList<string> All
        {
            get
            {
                lock (_lines)
                    return [.. _lines];
            }
        }

        public async Task WaitFor(Func<string, bool> match)
        {
            var deadline = Stopwatch.StartNew();
            while (!All.Any(match))
            {
                var left = Patience - deadline.Elapsed;
                if (left <= TimeSpan.Zero || _process.HasExited)
                {
                    string errors;
                    lock (_errors)
                        errors = _errors.ToString();
                    Assert.Fail($"Not seen in time. Output:\n{string.Join('\n', All)}\nErrors:\n{errors}");
                }
                await _more.WaitAsync(TimeSpan.FromMilliseconds(Math.Min(500, left.TotalMilliseconds)), TestContext.Current.CancellationToken);
            }
        }

        public void Dispose()
        {
            if (!_process.HasExited)
                _process.Kill();
            _process.WaitForExit();
            _process.Dispose();
            _more.Dispose();
        }
    }
}
