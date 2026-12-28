// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Reika.UI.Tests;
using SkiaSharp;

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
                wait 500
                key meta down
                key 17
                key meta up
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
        await lines.WaitFor(l => l == "act: added a desktop");
        await lines.WaitFor(l => l == "act: removed it");
        Assert.Contains(lines.All, l => l.StartsWith("place: 1 ", StringComparison.Ordinal) && l.Contains(" on HEADLESS-1 640, 480", StringComparison.Ordinal));
        // A tap of Meta with the pointer on the second screen.
        await lines.WaitFor(l => l == "launcher: HEADLESS-2");
        await lines.WaitFor(l => l == "overview: HEADLESS-2");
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

    /// <summary>
    /// The gallery's previews, by the compositor's own screenshots. Magenta
    /// lies under each: any of it means that a preview is not where the
    /// shell drew its place, also while it moves.
    /// </summary>
    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    public async Task PreviewsAreWhereTheShellDrawsTheirPlace(double scale)
    {
        var program = HeadlessCompositor.Program;
        Assert.SkipWhen(program is null, "No reika-comp: set REIKA_COMP, or build the reika-comp checkout beside this one.");
        var gallery = new FileInfo(HeadlessCompositor.Gallery);
        var path = gallery.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? gallery.FullName;
        var shots = Directory.CreateTempSubdirectory("reika-previews-").FullName;
        try
        {
            string Shot(string name) => Path.Combine(shots, name + ".png");
            var moving = Enumerable.Range(0, 12).Select(i => Shot($"moving{i}")).ToArray();
            using var comp = await HeadlessCompositor.StartAsync(program!,
                outputs: [string.Create(CultureInfo.InvariantCulture, $"{960 * scale}x{600 * scale}*{scale}")],
                settings: $"""
                    version = 1

                    [privileged]
                    "{path}" = ["windows"]
                    """,
                script: $"""
                    wait-windows 2 20000
                    wait 3000
                    screenshot {Shot("rest")}
                    wait 500
                    click 350 100
                    wait 1000
                    screenshot {Shot("scrolled")}
                    wait 500
                    click 350 100
                    wait 1000
                    {string.Join("\nwait 130\n", moving.Select(m => "screenshot " + m))}
                    wait 500
                    click 390 5
                    wait 1500
                    screenshot {Shot("popup")}
                    wait 500
                    click 390 5
                    wait 1500
                    screenshot {Shot("minimized")}
                    wait 500
                    click 390 5
                    wait 1500
                    screenshot {Shot("closed")}
                    wait 60000
                    """);
            using var lines = new Lines(comp.Start(HeadlessCompositor.Gallery, ["--previews"]));
            await lines.WaitFor(l => l == "previews: size 360, 180");
            await lines.WaitFor(l => l == "previews: step 5");
            await lines.WaitFor(l => l == "previews: size none");
            for (var i = 0; !File.Exists(Shot("closed")) && i < 100; i++)
                await Task.Delay(100, TestContext.Current.CancellationToken);
            await Task.Delay(300, TestContext.Current.CancellationToken);

            // The panel is 400 x 120: count the colors in it, in logical pixels.
            (double Red, double Lime, double Magenta) In(string file, int width = 400, int height = 120)
            {
                using var picture = SKBitmap.Decode(file);
                int red = 0, lime = 0, magenta = 0;
                for (var y = 0; y < height * scale; y++)
                {
                    for (var x = 0; x < width * scale; x++)
                    {
                        var c = picture.GetPixel(x, y);
                        if (c == new SKColor(255, 0, 0))
                            red++;
                        else if (c == new SKColor(0, 255, 0))
                            lime++;
                        else if (c.Red > 200 && c.Blue > 200 && c.Green < 60)
                            magenta++;
                    }
                }
                return (red / scale / scale, lime / scale / scale, magenta / scale / scale);
            }

            const double Whole = 180 * 90, Label = 40 * 12;
            Assert.Equal((Whole - Label, Label, 0), In(Shot("rest")));
            // 16 + 90 - 60 = 46 of 90 rows are left, with the label.
            Assert.Equal((180 * 46 - Label, Label, 0), In(Shot("scrolled")));
            // Regions have whole coordinates: between device pixels, a row or
            // column beside the label can stay uncovered.
            var gap = scale == 1 ? 0 : (40 + 12) / scale;
            foreach (var shot in moving)
            {
                var (red, lime, magenta) = In(shot);
                Assert.InRange(magenta, 0, gap);
                Assert.InRange(red, Whole - Label - 200, Whole - Label + 200);
                Assert.InRange(lime, Label - 60, Label + 60);
            }
            Assert.True(moving.Select(m => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(m)))).Distinct().Count() > 6, "it moved");
            // The panel's own, and one below it in the popup (20 x 10 of white around).
            Assert.Equal((2 * Whole - Label, Label, 0), In(Shot("popup"), 300, 240));
            Assert.Equal((Whole - Label, Label, 0), In(Shot("minimized")));
            Assert.Equal(0, In(Shot("closed")).Red);
        }
        finally
        {
            Directory.Delete(shots, recursive: true);
        }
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
