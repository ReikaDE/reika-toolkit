// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using System.IO.Pipes;
using Reika.Services.Network;

namespace Reika.Services.Tests;

/// <summary>Airplane mode with pipes for the kernel's device, and Tailscale with scripts for its program. Never the machine's.</summary>
public sealed class RadioTests : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory("reika-radio-").FullName;

    static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>Remembers what was written, one event per write.</summary>
    sealed class Written : MemoryStream
    {
        public List<string> Events { get; } = [];

        public override void Write(ReadOnlySpan<byte> buffer) => Events.Add(Convert.ToHexStringLower(buffer));
    }

    static async Task UntilAsync(Func<bool> condition, string what)
    {
        var waited = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(10), what);
            await Task.Delay(10, Token);
        }
    }

    [Fact]
    public async Task AirplaneModeIsAllRadiosOffAndBack()
    {
        using var kernel = new AnonymousPipeServerStream(PipeDirection.Out);
        var written = new Written();
        using var radios = new RadioSwitch(null, () => new AnonymousPipeClientStream(PipeDirection.In, kernel.ClientSafePipeHandle), () => written);
        void Event(byte index, byte kind, byte what, bool off, bool held = false) =>
            kernel.Write([index, 0, 0, 0, kind, what, off ? (byte)1 : (byte)0, held ? (byte)1 : (byte)0]);

        Assert.True(radios.Start());
        // Wi-Fi is on, Bluetooth is not.
        Event(0, 1, 0, off: false);
        Event(1, 2, 0, off: true);
        await UntilAsync(() => radios.Available, "the radios");
        await Task.Delay(50, Token);
        Assert.False(radios.Airplane);

        Assert.True(radios.SetAirplane(true));
        Assert.Equal([RadioKind.Wifi], radios.Before);
        Assert.Equal("0000000000030100", Assert.Single(written.Events));
        // The state is the radios' own: not before the kernel says so.
        Assert.False(radios.Airplane);
        Event(0, 1, 2, off: true);
        await UntilAsync(() => radios.Airplane, "airplane mode");

        // Back: Bluetooth stays off.
        written.Events.Clear();
        Assert.True(radios.SetAirplane(false));
        Assert.Equal("0000000001030000", Assert.Single(written.Events));
        Event(0, 1, 2, off: false);
        await UntilAsync(() => !radios.Airplane, "no airplane mode");

        // A switch on the computer counts, and a radio that is unplugged does not.
        Event(0, 1, 2, off: false, held: true);
        await UntilAsync(() => radios.Airplane, "held off");
        Event(0, 1, 1, off: false);
        Event(1, 2, 1, off: false);
        await UntilAsync(() => !radios.Available, "no radios");
        Assert.False(radios.Airplane);
        Assert.False(radios.SetAirplane(true));
    }

    [Fact]
    public void WithoutTheDeviceThereIsNoSwitch()
    {
        using var radios = new RadioSwitch(null, () => throw new FileNotFoundException(), () => throw new FileNotFoundException());
        Assert.False(radios.Start());
        Assert.False(radios.SetAirplane(true));
    }

    string Script(string text)
    {
        var path = Path.Combine(_folder, "tailscale");
        File.WriteAllText(path, "#!/bin/sh\n" + text + "\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    static string Status(string state) => $$"""case "$1" in status) echo '{"Version":"1","BackendState":"{{state}}"}' ;; """;

    [Theory]
    [InlineData("Running", TailscaleState.On)]
    [InlineData("Stopped", TailscaleState.Off)]
    [InlineData("NeedsLogin", TailscaleState.NeedsLogin)]
    [InlineData("Starting", TailscaleState.Starting)]
    [InlineData("Dreaming", TailscaleState.Unknown)]
    public async Task TailscaleSaysWhatItDoes(string said, TailscaleState expected) =>
        Assert.Equal(expected, await new Tailscale(Script(Status(said) + "esac")).ReadAsync());

    [Fact]
    public async Task TailscaleIsMissingOrDoesNotRun()
    {
        var missing = new Tailscale(Path.Combine(_folder, "none"));
        Assert.Equal(TailscaleState.Missing, await missing.ReadAsync());
        Assert.Equal(TailscaleResult.Failed, await missing.SetAsync(true));
        var stopped = new Tailscale(Script("echo 'failed to connect to local tailscaled; it does not appear to be running' >&2; exit 1"));
        Assert.Equal(TailscaleState.NoService, await stopped.ReadAsync());
        Assert.Equal(TailscaleState.Unknown, await new Tailscale(Script("echo nonsense")).ReadAsync());
        // More than anybody would read.
        Assert.Equal(TailscaleState.Unknown, await new Tailscale(Script("yes")).ReadAsync());
    }

    [Fact]
    public async Task TailscaleIsTurnedOnAndOff()
    {
        var asked = Path.Combine(_folder, "asked");
        var tailscale = new Tailscale(Script(Status("Stopped") + $"*) echo \"$@\" >> {asked} ;; esac"));
        Assert.Equal(TailscaleResult.Done, await tailscale.SetAsync(true));
        Assert.Equal(TailscaleResult.Done, await tailscale.SetAsync(false));
        // No options: those would change the user's settings.
        Assert.Equal(["up", "down"], await File.ReadAllLinesAsync(asked, Token));

        var denied = new Tailscale(Script(Status("Stopped") + "*) echo 'Access denied: prefs write access denied' >&2; exit 1 ;; esac"));
        Assert.Equal(TailscaleResult.NotAllowed, await denied.SetAsync(true));
    }

    [Fact]
    public async Task TailscaleDoesNotWaitForALogin()
    {
        var asked = Path.Combine(_folder, "asked");
        var login = new Tailscale(Script(Status("NeedsLogin") + $"*) touch {asked} ;; esac"));
        Assert.Equal(TailscaleResult.NeedsLogin, await login.SetAsync(true));
        Assert.False(File.Exists(asked));

        var log = new List<string>();
        var slow = new Tailscale(Script(Status("Stopped") + "*) echo https://login.example/secret; exec sleep 60 ;; esac"), TimeSpan.FromSeconds(1));
        slow.Diagnostic += (_, what) => log.Add(what);
        var waited = Stopwatch.StartNew();
        Assert.Equal(TailscaleResult.NoAnswer, await slow.SetAsync(true));
        Assert.InRange(waited.Elapsed.TotalSeconds, 0.5, 8);
        Assert.DoesNotContain(log, l => l.Contains("secret", StringComparison.Ordinal));
    }
}
