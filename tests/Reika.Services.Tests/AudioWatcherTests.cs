// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using System.Diagnostics;
using Reika.Services.Audio;

namespace Reika.Services.Tests;

/// <summary>The audio watcher against a private PipeWire, never the session's.</summary>
public sealed class AudioWatcherTests : IAsyncLifetime
{
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    static CancellationToken Token => TestContext.Current.CancellationToken;

    PrivateAudio? _audio;
    AudioWatcher? _watcher;
    readonly ConcurrentQueue<string> _log = new();
    readonly ConcurrentQueue<AudioLevelsChangedEventArgs> _changes = new();

    public async ValueTask InitializeAsync()
    {
        Assert.SkipWhen(!PrivateAudio.Available, "No PipeWire, WirePlumber, or pactl.");
        _audio = await PrivateAudio.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        _watcher?.Dispose();
        if (_audio is not null)
            await _audio.DisposeAsync();
    }

    PrivateAudio Audio => _audio!;

    AudioWatcher Watch()
    {
        _watcher = new AudioWatcher(name: "Reika tests", server: Audio.Server);
        _watcher.Diagnostic += (_, what) => _log.Enqueue(what);
        _watcher.Changed += (_, e) => _changes.Enqueue(e);
        Assert.True(_watcher.Start());
        return _watcher;
    }

    async Task<AudioLevels> UntilAsync(Func<AudioLevels, bool> condition, string what)
    {
        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < Patience)
        {
            var levels = _changes.LastOrDefault()?.Current ?? AudioLevels.None;
            if (condition(levels))
                return levels;
            await Task.Delay(20, Token);
        }
        Assert.Fail($"{what} did not happen in {Patience.TotalSeconds} s. Last: {_changes.LastOrDefault()?.Current}. Log:\n{string.Join("\n", _log)}");
        return null!;
    }

    [Fact]
    public async Task TheDefaultDevicesAreRead()
    {
        await Audio.AddDevicesAsync();
        Watch();
        var levels = await UntilAsync(l => l.Output is not null && l.Input is not null, "both devices");
        Assert.Equal(new AudioDevice("test_out", "Speakers", 100, false), levels.Output);
        Assert.Equal("test_in", levels.Input!.Name);
    }

    [Fact]
    public async Task ChangesAreHeard()
    {
        await Audio.AddDevicesAsync();
        Watch();
        await UntilAsync(l => l.Output is { Volume: 100 } && l.Input is not null, "the start");
        Audio.Pactl("set-sink-volume", "@DEFAULT_SINK@", "40%");
        await UntilAsync(l => l.Output is { Volume: 40, Muted: false }, "40 %");
        Audio.Pactl("set-sink-mute", "@DEFAULT_SINK@", "1");
        await UntilAsync(l => l.Output is { Volume: 40, Muted: true }, "muted");
        Audio.Pactl("set-source-mute", "@DEFAULT_SOURCE@", "1");
        var levels = await UntilAsync(l => l.Input is { Muted: true }, "the input muted");
        Assert.True(levels.Output!.Muted);
        // One balance off: the louder channel counts.
        Audio.Pactl("set-sink-volume", "@DEFAULT_SINK@", "30%", "55%");
        await UntilAsync(l => l.Output is { Volume: 55 }, "the louder channel");
        // Amplified.
        Audio.Pactl("set-sink-volume", "@DEFAULT_SINK@", "120%");
        await UntilAsync(l => l.Output is { Volume: 120 }, "over 100 %");
    }

    [Fact]
    public async Task ANewDefaultIsFollowed()
    {
        await Audio.AddDevicesAsync();
        Audio.Pactl("load-module", "module-null-sink", "sink_name=other_out");
        Watch();
        await UntilAsync(l => l.Output is { Name: "test_out" }, "the first");
        Audio.Pactl("set-sink-volume", "other_out", "25%");
        Audio.Pactl("set-default-sink", "other_out");
        await UntilAsync(l => l.Output is { Name: "other_out", Volume: 25 }, "the new default");
    }

    [Fact]
    public async Task AServerThatGoesAndComesIsFollowed()
    {
        await Audio.AddDevicesAsync();
        Watch();
        await UntilAsync(l => l.Output is not null, "the start");
        await Audio.StopPulseAsync();
        await UntilAsync(l => l == AudioLevels.None, "nothing known");
        await Audio.StartPulseAsync();
        // The null sinks were the Pulse server's, and went with it.
        await Audio.AddDevicesAsync();
        await UntilAsync(l => l.Output is { Name: "test_out" }, "connected again");
    }

    [Fact]
    public async Task NoServerIsWaitedFor()
    {
        await Audio.StopPulseAsync();
        Watch();
        await Task.Delay(500, Token);
        Assert.Empty(_changes);
        await Audio.StartPulseAsync();
        await Audio.AddDevicesAsync();
        await UntilAsync(l => l.Output is { Name: "test_out" }, "the server that came later");
    }
}
