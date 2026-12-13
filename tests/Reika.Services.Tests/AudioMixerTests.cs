// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using System.Diagnostics;
using Reika.Services.Audio;

namespace Reika.Services.Tests;

/// <summary>The audio mixer against a private PipeWire, never the session's.</summary>
public sealed class AudioMixerTests : IAsyncLifetime
{
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    static CancellationToken Token => TestContext.Current.CancellationToken;

    PrivateAudio? _audio;
    AudioMixer? _mixer;
    readonly ConcurrentQueue<string> _log = new();
    readonly ConcurrentQueue<AudioLevelsChangedEventArgs> _changes = new();

    public async ValueTask InitializeAsync()
    {
        Assert.SkipWhen(!PrivateAudio.Available, "No PipeWire, WirePlumber, or pactl.");
        _audio = await PrivateAudio.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        _mixer?.Dispose();
        if (_audio is not null)
            await _audio.DisposeAsync();
    }

    PrivateAudio Audio => _audio!;

    AudioMixer Watch()
    {
        _mixer = new AudioMixer(name: "Reika tests", server: Audio.Server);
        _mixer.Diagnostic += (_, what) => _log.Enqueue(what);
        _mixer.Changed += (_, e) => _changes.Enqueue(e);
        Assert.True(_mixer.Start());
        return _mixer;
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
        Assert.Equal(new AudioDevice("test_out", "Speakers", 100, false) { Balance = 0 }, levels.Output);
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

    async Task<AudioState> StateAsync(Func<AudioState, bool> condition, string what)
    {
        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < Patience)
        {
            var state = _state;
            if (condition(state))
                return state;
            await Task.Delay(20, Token);
        }
        Assert.Fail($"{what} did not happen in {Patience.TotalSeconds} s. Outputs: {string.Join(", ", _state.Outputs)}; "
            + $"streams: {string.Join(", ", _state.Streams)}. Log:\n{string.Join("\n", _log)}");
        return null!;
    }

    volatile AudioState _state = AudioState.None;

    AudioMixer Mix()
    {
        var mixer = Watch();
        mixer.StateChanged += (_, _) => _state = mixer.State;
        return mixer;
    }

    [Fact]
    public async Task EveryDeviceIsListedWithoutMonitors()
    {
        await Audio.AddDevicesAsync();
        Audio.Pactl("load-module", "module-null-sink", "sink_name=other_out", "sink_properties=device.description=Headphones");
        Mix();
        var state = await StateAsync(s => s.Outputs.Count == 2 && s.Inputs.Count > 0, "both outputs");
        Assert.Equal(["Speakers", "Headphones"], state.Outputs.Select(d => d.Description).Order(StringComparer.Ordinal).Reverse());
        Assert.Equal("test_out", state.DefaultOutput);
        Assert.DoesNotContain(state.Inputs, d => d.Name.EndsWith(".monitor", StringComparison.Ordinal));
        Assert.Contains(state.Inputs, d => d.Name == "test_in");
    }

    [Fact]
    public async Task LevelsMuteAndTheDefaultAreSet()
    {
        await Audio.AddDevicesAsync();
        Audio.Pactl("load-module", "module-null-sink", "sink_name=other_out");
        var mixer = Mix();
        var state = await StateAsync(s => s.Outputs.Count == 2, "the outputs");
        // Off balance first: setting keeps the balance, the louder channel at the level.
        Audio.Pactl("set-sink-volume", "test_out", "40%", "80%");
        state = await StateAsync(s => s.Outputs.Any(d => d is { Name: "test_out", Volume: 80 }), "the balance");
        mixer.SetVolume(state.Outputs.Single(d => d.Name == "test_out"), 50);
        await StateAsync(s => s.Outputs.Any(d => d is { Name: "test_out", Volume: 50 }), "50 %");
        Assert.Contains("25%", Audio.Pactl("get-sink-volume", "test_out"), StringComparison.Ordinal);
        mixer.SetMute(state.Outputs.Single(d => d.Name == "test_out"), true);
        await StateAsync(s => s.Outputs.Any(d => d is { Name: "test_out", Muted: true }), "muted");
        var input = state.Inputs.Single(d => d.Name == "test_in");
        mixer.SetVolume(input, 30);
        await StateAsync(s => s.Inputs.Any(d => d is { Name: "test_in", Volume: 30 }), "the input at 30 %");
        mixer.SetDefault(state.Outputs.Single(d => d.Name == "other_out"));
        state = await StateAsync(s => s.DefaultOutput == "other_out", "the new default");
        Assert.Equal("other_out", state.Levels.Output!.Name);
    }

    [Fact]
    public async Task TheBalanceIsReadAndSet()
    {
        await Audio.AddDevicesAsync();
        var mixer = Mix();
        Audio.Pactl("set-sink-volume", "test_out", "40%", "80%");
        var state = await StateAsync(s => s.Outputs.Any(d => d is { Name: "test_out", Volume: 80 }), "off balance");
        var output = state.Outputs.Single(d => d.Name == "test_out");
        Assert.Equal(50, output.Balance);
        mixer.SetBalance(output, -100);
        state = await StateAsync(s => s.Outputs.Any(d => d is { Name: "test_out", Balance: -100 }), "left only");
        Assert.Equal(80, state.Outputs.Single(d => d.Name == "test_out").Volume);
        mixer.SetBalance(state.Outputs.Single(d => d.Name == "test_out"), 0);
        state = await StateAsync(s => s.Outputs.Any(d => d is { Name: "test_out", Balance: 0, Volume: 80 }), "centered");
        // The virtual microphone has one channel: no balance.
        Audio.Pactl("load-module", "module-null-sink", "sink_name=mono_in", "media.class=Audio/Source/Virtual", "channels=1");
        state = await StateAsync(s => s.Inputs.Any(d => d.Name == "mono_in"), "the mono input");
        Assert.Null(state.Inputs.Single(d => d.Name == "mono_in").Balance);
    }

    [Fact]
    public async Task AMeterHearsAnInputUntilItIsDisposed()
    {
        await Audio.AddDevicesAsync();
        var mixer = Mix();
        await StateAsync(s => s.Outputs.Any(d => d.Name == "test_out"), "the devices");
        // The output's monitor, which hears what plays there.
        var levels = new ConcurrentQueue<double>();
        var meter = mixer.Meter(new AudioDevice("test_out.monitor", "Monitor", 100, false));
        meter.Level += (_, level) => levels.Enqueue(level);
        Audio.PlayHalf("test_out");
        var waited = Stopwatch.StartNew();
        while (!levels.Any(l => l is > 0.45 and < 0.55) && waited.Elapsed < Patience)
            await Task.Delay(20, Token);
        Assert.Contains(levels, l => l is > 0.45 and < 0.55);
        Assert.Contains("Level meter", Audio.Pactl("list", "source-outputs"), StringComparison.Ordinal);

        // A server that goes and comes: the meter records again.
        await Audio.StopPulseAsync();
        await StateAsync(s => s.Outputs.Count == 0, "nothing known");
        await Audio.StartPulseAsync();
        // The null sinks were the Pulse server's, and went with it.
        await Audio.AddDevicesAsync();
        await StateAsync(s => s.Outputs.Any(d => d.Name == "test_out"), "the devices again");
        Audio.PlayHalf("test_out");
        levels.Clear();
        waited.Restart();
        while (!levels.Any(l => l > 0.45) && waited.Elapsed < Patience)
            await Task.Delay(20, Token);
        Assert.Contains(levels, l => l > 0.45);

        meter.Dispose();
        waited.Restart();
        while (Audio.Pactl("list", "source-outputs").Contains("Level meter", StringComparison.Ordinal) && waited.Elapsed < Patience)
            await Task.Delay(20, Token);
        Assert.DoesNotContain("Level meter", Audio.Pactl("list", "source-outputs"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProgramsAreListedAndSet()
    {
        await Audio.AddDevicesAsync();
        var mixer = Mix();
        Audio.Play("Tracks", "audio-player");
        var state = await StateAsync(s => s.Streams.Any(t => t.Program == "Tracks"), "the program");
        var stream = state.Streams.Single(t => t.Program == "Tracks");
        Assert.Equal("audio-player", stream.IconName);
        Assert.Equal("pacat", stream.Binary);
        Assert.True(stream.CanChange);
        mixer.SetVolume(stream, 35);
        await StateAsync(s => s.Streams.Any(t => t is { Program: "Tracks", Volume: 35 }), "35 %");
        mixer.SetMute(stream, true);
        await StateAsync(s => s.Streams.Any(t => t is { Program: "Tracks", Muted: true }), "muted");
    }
}
