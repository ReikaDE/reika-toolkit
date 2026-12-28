// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using static Reika.Services.Audio.PulseNative;

namespace Reika.Services.Audio;

/// <summary>
/// An output or input device: its level in percent (100 is full, more is
/// amplified), mute, and the port in use (such as "Headphones"), or empty.
/// </summary>
public sealed record AudioDevice(string Name, string Description, int Volume, bool Muted)
{
    /// <summary>The active port's description, or empty.</summary>
    public string Port { get; init; } = "";

    /// <summary>
    /// Left and right, from -100 (left only) to 100 (right only); null for
    /// a device without both, such as a mono microphone.
    /// </summary>
    public int? Balance { get; init; }
}

/// <summary>
/// An input's level as it is heard, for a meter: <see cref="Level"/> comes
/// about 25 times a second with the loudest sample since the last, from 0
/// to 1. It records from the device while it is not disposed, and starts
/// again after the audio server comes back.
/// </summary>
public sealed class AudioMeter : IDisposable
{
    readonly AudioMixer _mixer;

    internal AudioMeter(AudioMixer mixer, string device)
    {
        _mixer = mixer;
        Device = device;
    }

    /// <summary>The input's name.</summary>
    public string Device { get; }

    /// <summary>The loudest sample since the last, from 0 to 1, on the mixer's context.</summary>
    public event EventHandler<double>? Level;

    // With libpulse's lock: the recording stream, and this meter's handle for its callback.
    internal nint Stream;
    internal GCHandle Handle;
    internal bool Disposed;

    internal void Post(double level) => _mixer.PostLevel(this, level);

    internal void Raise(double level) => Level?.Invoke(this, level);

    /// <summary>Stops recording.</summary>
    public void Dispose() => _mixer.EndMeter(this);
}

/// <summary>
/// A program's playback stream. <see cref="Volume"/> is in percent, and
/// <see cref="CanChange"/> is false for a stream whose level is fixed.
/// </summary>
public sealed record AudioStream(uint Index, string Program, string IconName, string Binary, int Volume, bool Muted)
{
    /// <summary>Its level can be set.</summary>
    public bool CanChange { get; init; } = true;

    /// <summary>Paused: nothing plays.</summary>
    public bool Paused { get; init; }
}

/// <summary>Everything the mixer knows, at one moment.</summary>
public sealed class AudioState : IEquatable<AudioState>
{
    /// <summary>Nothing known: no audio server, or not yet.</summary>
    public static AudioState None { get; } = new([], [], [], "", "");

    /// <summary>A state; the lists are kept, not copied.</summary>
    public AudioState(IReadOnlyList<AudioDevice> outputs, IReadOnlyList<AudioDevice> inputs, IReadOnlyList<AudioStream> streams,
        string defaultOutput, string defaultInput)
    {
        Outputs = outputs;
        Inputs = inputs;
        Streams = streams;
        DefaultOutput = defaultOutput;
        DefaultInput = defaultInput;
    }

    /// <summary>Output devices (sinks), in the server's order.</summary>
    public IReadOnlyList<AudioDevice> Outputs { get; }

    /// <summary>Input devices (sources), without monitors of outputs.</summary>
    public IReadOnlyList<AudioDevice> Inputs { get; }

    /// <summary>Programs' playback streams.</summary>
    public IReadOnlyList<AudioStream> Streams { get; }

    /// <summary>The default output's name, or empty.</summary>
    public string DefaultOutput { get; }

    /// <summary>The default input's name, or empty.</summary>
    public string DefaultInput { get; }

    /// <summary>The default output and input.</summary>
    public AudioLevels Levels => new(Outputs.FirstOrDefault(d => d.Name == DefaultOutput), Inputs.FirstOrDefault(d => d.Name == DefaultInput));

    /// <summary>The same devices, streams, and defaults.</summary>
    public bool Equals(AudioState? other) =>
        other is not null && DefaultOutput == other.DefaultOutput && DefaultInput == other.DefaultInput
        && Outputs.SequenceEqual(other.Outputs) && Inputs.SequenceEqual(other.Inputs) && Streams.SequenceEqual(other.Streams);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as AudioState);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(DefaultOutput, DefaultInput, Outputs.Count, Inputs.Count, Streams.Count);
}

/// <summary>The default output and input; null for one there is not, or not yet known.</summary>
public sealed record AudioLevels(AudioDevice? Output, AudioDevice? Input)
{
    /// <summary>Nothing known.</summary>
    public static AudioLevels None { get; } = new(null, null);
}

/// <summary>The levels changed: what they were, and what they are.</summary>
public sealed class AudioLevelsChangedEventArgs(AudioLevels previous, AudioLevels current) : EventArgs
{
    /// <summary>Before.</summary>
    public AudioLevels Previous { get; } = previous;

    /// <summary>Now.</summary>
    public AudioLevels Current { get; } = current;
}

/// <summary>
/// The audio server through libpulse (PipeWire's <c>pipewire-pulse</c>):
/// devices, the defaults, programs' streams, and their levels, for the OSD
/// and the volume applet; and setting them. It waits for an audio server
/// that is not there yet, and connects again when one goes away. Events
/// are raised on the context given to the constructor.
/// </summary>
public sealed unsafe class AudioMixer : IDisposable
{
    static readonly TimeSpan s_retry = TimeSpan.FromSeconds(2);

    readonly SynchronizationContext _context;
    readonly SerialContext? _ownContext;
    readonly string _name;
    readonly nint _server;
    GCHandle _self;
    nint _loop, _pulse;
    bool _disposed;

    // On libpulse's thread, under its lock: the round of questions in
    // flight, and what it has heard so far.
    int _pending;
    bool _again;
    string _defaultOutput = "", _defaultInput = "";
    List<AudioDevice> _outputs = [], _inputs = [];
    List<AudioStream> _streams = [];
    Dictionary<string, byte[]> _heard = [];
    // The levels as published, per channel, so a change keeps the balance;
    // and the devices' channel maps, for the balance.
    Dictionary<string, byte[]> _volumes = [];
    Dictionary<string, byte[]> _heardMaps = [], _maps = [];
    // The meters, kept across a new connection.
    readonly List<AudioMeter> _meters = [];

    /// <summary>A mixer; it starts with <see cref="Start"/>.</summary>
    /// <param name="context">Where events are raised: the UI thread's context. Without one, a thread of its own.</param>
    /// <param name="name">The name the audio server shows for this client.</param>
    /// <param name="server">The server (<c>unix:/path/native</c>); null for the session's.</param>
    public AudioMixer(SynchronizationContext? context = null, string name = "Reika", string? server = null)
    {
        _name = name;
        _server = server is null ? 0 : Marshal.StringToCoTaskMemUTF8(server);
        if (context is null)
        {
            _ownContext = new SerialContext("audio mixer", e => Report($"unexpected failure: {e}"));
            context = _ownContext;
        }
        _context = context;
    }

    /// <summary>Everything as last heard; read on the context.</summary>
    public AudioState State { get; private set; } = AudioState.None;

    /// <summary>The default output and input as last heard; read on the context.</summary>
    public AudioLevels Levels { get; private set; } = AudioLevels.None;

    /// <summary>Connected to an audio server; read on the context.</summary>
    public bool Connected { get; private set; }

    /// <summary>Anything changed: a device, a default, a stream, or the connection.</summary>
    public event EventHandler? StateChanged;

    /// <summary>The default output's or input's level, mute, or identity changed.</summary>
    public event EventHandler<AudioLevelsChangedEventArgs>? Changed;

    /// <summary>What happened, in English, for logs.</summary>
    public event EventHandler<string>? Diagnostic;

    /// <summary>Starts. False when libpulse cannot be loaded.</summary>
    public bool Start()
    {
        if (_loop != 0 || _disposed)
            return _loop != 0;
        try
        {
            _loop = pa_threaded_mainloop_new();
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            Report($"no libpulse: {e.Message}");
            return false;
        }
        if (_loop == 0)
            return false;
        _self = GCHandle.Alloc(this);
        if (pa_threaded_mainloop_start(_loop) < 0)
        {
            Report("libpulse's loop did not start");
            pa_threaded_mainloop_free(_loop);
            _loop = 0;
            _self.Free();
            return false;
        }
        Locked(Connect);
        return true;
    }

    // ---- Setting ----

    /// <summary>Sets a device's level in percent, keeping its balance.</summary>
    public void SetVolume(AudioDevice device, int percent) => SetDeviceVolume(device.Name, Output(device), percent);

    /// <summary>Sets a device's balance, from -100 (left) to 100 (right), keeping its level.</summary>
    public void SetBalance(AudioDevice device, int balance) => Locked(() =>
    {
        var output = Output(device);
        var key = DeviceKey(output, device.Name);
        if (!_volumes.TryGetValue(key, out var heard) || !_maps.TryGetValue(key, out var map))
            return;
        var volume = (byte[])heard.Clone();
        fixed (byte* v = volume)
        fixed (byte* m = map)
        {
            if (pa_channel_map_can_balance((nint)m) == 0 || pa_cvolume_set_balance((nint)v, (nint)m, Math.Clamp(balance, -100, 100) / 100f) == 0)
                return;
        }
        WithName(device.Name, name =>
        {
            fixed (byte* v = volume)
                Unref(output
                    ? pa_context_set_sink_volume_by_name(_pulse, name, (nint)v, 0, 0)
                    : pa_context_set_source_volume_by_name(_pulse, name, (nint)v, 0, 0));
        });
    });

    /// <summary>
    /// A meter of an input's level, until it is disposed. It records from
    /// the device, as any program that listens to a microphone does.
    /// </summary>
    public AudioMeter Meter(AudioDevice input)
    {
        var meter = new AudioMeter(this, input.Name);
        if (_loop == 0 || _disposed)
            return meter;
        pa_threaded_mainloop_lock(_loop);
        try
        {
            meter.Handle = GCHandle.Alloc(meter);
            _meters.Add(meter);
            if (_pulse != 0 && pa_context_get_state(_pulse) == StateReady)
                Record(meter);
        }
        finally
        {
            pa_threaded_mainloop_unlock(_loop);
        }
        return meter;
    }

    internal void EndMeter(AudioMeter meter)
    {
        if (meter.Disposed)
            return;
        meter.Disposed = true;
        if (_loop == 0 || _disposed)
            return;
        pa_threaded_mainloop_lock(_loop);
        try
        {
            StopRecording(meter);
            _meters.Remove(meter);
            if (meter.Handle.IsAllocated)
                meter.Handle.Free();
        }
        finally
        {
            pa_threaded_mainloop_unlock(_loop);
        }
    }

    /// <summary>With the lock: records the meter's device, peaks only, 25 a second.</summary>
    void Record(AudioMeter meter)
    {
        var spec = stackalloc byte[12];
        *(int*)spec = SampleFloat32Le;
        *(uint*)(spec + 4) = 25;
        spec[8] = 1;
        var stream = pa_stream_new(_pulse, "Level meter", (nint)spec, 0);
        if (stream == 0)
        {
            Report($"no level meter for {meter.Device}");
            return;
        }
        // maxlength, tlength, prebuf, minreq: the server's; fragsize: one sample.
        var attributes = stackalloc uint[5] { uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, sizeof(float) };
        pa_stream_set_read_callback(stream, &OnLevel, GCHandle.ToIntPtr(meter.Handle));
        var connected = 0;
        WithName(meter.Device, name =>
            connected = pa_stream_connect_record(stream, name, (nint)attributes, StreamDontMove | StreamPeakDetect | StreamAdjustLatency));
        if (connected < 0)
        {
            Report($"no level meter for {meter.Device}");
            pa_stream_set_read_callback(stream, null, 0);
            pa_stream_unref(stream);
            return;
        }
        meter.Stream = stream;
    }

    internal void PostLevel(AudioMeter meter, double level) => _context.Post(_ =>
    {
        if (!meter.Disposed && !_disposed)
            meter.Raise(level);
    }, null);

    /// <summary>With the lock.</summary>
    static void StopRecording(AudioMeter meter)
    {
        if (meter.Stream == 0)
            return;
        pa_stream_set_read_callback(meter.Stream, null, 0);
        pa_stream_disconnect(meter.Stream);
        pa_stream_unref(meter.Stream);
        meter.Stream = 0;
    }

    [UnmanagedCallersOnly]
    static void OnLevel(nint stream, nuint length, nint userdata)
    {
        try
        {
            if (userdata == 0 || GCHandle.FromIntPtr(userdata).Target is not AudioMeter { Disposed: false } meter)
                return;
            nint data;
            nuint size;
            if (pa_stream_peek(stream, &data, &size) < 0 || size == 0)
                return;
            // A hole has no data, but is dropped all the same.
            var peak = data == 0 || size < sizeof(float) ? 0f : ((float*)data)[(int)(size / sizeof(float)) - 1];
            pa_stream_drop(stream);
            meter.Post(Math.Clamp(peak, 0, 1));
        }
        catch
        {
            // Nothing to report from here; the next sample tries again.
        }
    }

    /// <summary>Mutes or unmutes a device.</summary>
    public void SetMute(AudioDevice device, bool muted) => Locked(() =>
    {
        WithName(device.Name, name => Unref(Output(device)
            ? pa_context_set_sink_mute_by_name(_pulse, name, muted ? 1 : 0, 0, 0)
            : pa_context_set_source_mute_by_name(_pulse, name, muted ? 1 : 0, 0, 0)));
    });

    /// <summary>Makes a device the default output or input; PipeWire moves streams that follow the default.</summary>
    public void SetDefault(AudioDevice device) => Locked(() =>
    {
        WithName(device.Name, name => Unref(Output(device)
            ? pa_context_set_default_sink(_pulse, name, 0, 0)
            : pa_context_set_default_source(_pulse, name, 0, 0)));
    });

    /// <summary>Sets a stream's level in percent, keeping its balance.</summary>
    public void SetVolume(AudioStream stream, int percent) => Locked(() =>
    {
        if (Scaled(StreamKey(stream.Index), percent) is not { } volume)
            return;
        fixed (byte* v = volume)
            Unref(pa_context_set_sink_input_volume(_pulse, stream.Index, (nint)v, 0, 0));
    });

    /// <summary>Mutes or unmutes a stream.</summary>
    public void SetMute(AudioStream stream, bool muted) =>
        Locked(() => Unref(pa_context_set_sink_input_mute(_pulse, stream.Index, muted ? 1 : 0, 0, 0)));

    bool Output(AudioDevice device) => State.Outputs.Contains(device) || State.Outputs.Any(d => d.Name == device.Name);

    void SetDeviceVolume(string deviceName, bool output, int percent) => Locked(() =>
    {
        if (Scaled(DeviceKey(output, deviceName), percent) is not { } volume)
            return;
        WithName(deviceName, name =>
        {
            fixed (byte* v = volume)
                Unref(output
                    ? pa_context_set_sink_volume_by_name(_pulse, name, (nint)v, 0, 0)
                    : pa_context_set_source_volume_by_name(_pulse, name, (nint)v, 0, 0));
        });
    });

    /// <summary>With the lock: a copy of what was heard, scaled so its loudest channel is at the level.</summary>
    byte[]? Scaled(string key, int percent)
    {
        if (!_volumes.TryGetValue(key, out var heard))
            return null;
        var volume = (byte[])heard.Clone();
        var raw = (uint)Math.Round(Math.Clamp(percent, 0, 150) * (double)VolumeNorm / 100);
        fixed (byte* v = volume)
        {
            // A silent device has no balance left to keep: all channels alike.
            if (pa_cvolume_max((nint)v) == 0)
            {
                var channels = v[0];
                for (var i = 0; i < channels; i++)
                    ((uint*)(v + 4))[i] = raw;
            }
            else
                pa_cvolume_scale((nint)v, raw);
        }
        return volume;
    }

    static string DeviceKey(bool output, string name) => (output ? "sink:" : "source:") + name;

    static string StreamKey(uint index) => "stream:" + index;

    static void WithName(string name, Action<nint> act)
    {
        var native = Marshal.StringToCoTaskMemUTF8(name);
        try
        {
            act(native);
        }
        finally
        {
            Marshal.FreeCoTaskMem(native);
        }
    }

    void Locked(Action act)
    {
        if (_loop == 0 || _disposed)
            return;
        pa_threaded_mainloop_lock(_loop);
        try
        {
            if (!_disposed && (_pulse != 0 || act == Connect))
                act();
        }
        finally
        {
            pa_threaded_mainloop_unlock(_loop);
        }
    }

    // ---- Connection ----

    /// <summary>With libpulse's lock held.</summary>
    void Connect()
    {
        _pulse = pa_context_new(pa_threaded_mainloop_get_api(_loop), _name);
        if (_pulse == 0)
        {
            Report("libpulse made no context");
            return;
        }
        var self = GCHandle.ToIntPtr(_self);
        pa_context_set_state_callback(_pulse, &OnState, self);
        pa_context_set_subscribe_callback(_pulse, &OnEvent, self);
        // Waits for a server that is not there yet; never starts one.
        if (pa_context_connect(_pulse, _server, ContextNoAutospawn | ContextNoFail, 0) < 0)
            Report("cannot connect to the audio server");
    }

    void Reconnect()
    {
        if (_disposed || _loop == 0)
            return;
        pa_threaded_mainloop_lock(_loop);
        try
        {
            if (_disposed)
                return;
            Drop();
            Connect();
        }
        finally
        {
            pa_threaded_mainloop_unlock(_loop);
        }
    }

    /// <summary>With the lock: forgets the context.</summary>
    void Drop()
    {
        if (_pulse == 0)
            return;
        foreach (var meter in _meters)
            StopRecording(meter);
        pa_context_set_state_callback(_pulse, null, 0);
        pa_context_set_subscribe_callback(_pulse, null, 0);
        pa_context_disconnect(_pulse);
        pa_context_unref(_pulse);
        _pulse = 0;
    }

    static AudioMixer? From(nint userdata) =>
        userdata == 0 ? null : GCHandle.FromIntPtr(userdata).Target as AudioMixer;

    [UnmanagedCallersOnly]
    static void OnState(nint pulse, nint userdata)
    {
        try
        {
            if (From(userdata) is not { } mixer || mixer._disposed || pulse != mixer._pulse)
                return;
            switch (pa_context_get_state(pulse))
            {
                case StateReady:
                    mixer.Report("connected to the audio server");
                    Unref(pa_context_subscribe(pulse, MaskSink | MaskSource | MaskSinkInput | MaskServer | MaskCard, 0, 0));
                    mixer.Ask();
                    foreach (var meter in mixer._meters)
                    {
                        if (meter.Stream == 0)
                            mixer.Record(meter);
                    }
                    break;
                case StateFailed or StateTerminated:
                    mixer.Report("the audio server went away");
                    foreach (var meter in mixer._meters)
                        StopRecording(meter);
                    mixer._pending = 0;
                    mixer._again = false;
                    mixer._volumes = [];
                    mixer.Publish(AudioState.None, connected: false);
                    // Not from inside its own callback.
                    _ = Task.Delay(s_retry).ContinueWith(_ => mixer.Reconnect(), TaskScheduler.Default);
                    break;
            }
        }
        catch (Exception e)
        {
            From(userdata)?.Report($"unexpected failure: {e}");
        }
    }

    [UnmanagedCallersOnly]
    static void OnEvent(nint pulse, int type, uint index, nint userdata)
    {
        try
        {
            if (From(userdata) is { _disposed: false } mixer && pulse == mixer._pulse)
                mixer.Ask();
        }
        catch (Exception e)
        {
            From(userdata)?.Report($"unexpected failure: {e}");
        }
    }

    /// <summary>
    /// With the lock: asks for everything again. Changes come in bursts, so
    /// one round at a time, and one more when something changed meanwhile.
    /// </summary>
    void Ask()
    {
        if (_pending > 0)
        {
            _again = true;
            return;
        }
        _again = false;
        _pending = 4;
        _outputs = [];
        _inputs = [];
        _streams = [];
        _heard = [];
        _heardMaps = [];
        var self = GCHandle.ToIntPtr(_self);
        Unref(pa_context_get_server_info(_pulse, &OnServer, self));
        Unref(pa_context_get_sink_info_list(_pulse, &OnSink, self));
        Unref(pa_context_get_source_info_list(_pulse, &OnSource, self));
        Unref(pa_context_get_sink_input_info_list(_pulse, &OnStream, self));
    }

    /// <summary>With the lock: one answer of the round is complete.</summary>
    void Answered()
    {
        if (--_pending > 0)
            return;
        if (_again)
        {
            Ask();
            return;
        }
        _volumes = _heard;
        _maps = _heardMaps;
        Publish(new AudioState(_outputs, _inputs, _streams, _defaultOutput, _defaultInput), connected: true);
    }

    [UnmanagedCallersOnly]
    static void OnServer(nint pulse, nint info, nint userdata)
    {
        try
        {
            if (From(userdata) is not { _disposed: false } mixer || pulse != mixer._pulse)
                return;
            if (info != 0)
            {
                mixer._defaultOutput = String(info, ServerDefaultSink);
                mixer._defaultInput = String(info, ServerDefaultSource);
            }
            mixer.Answered();
        }
        catch (Exception e)
        {
            From(userdata)?.Report($"unexpected failure: {e}");
        }
    }

    [UnmanagedCallersOnly]
    static void OnSink(nint pulse, nint info, int last, nint userdata) => OnDevice(pulse, info, last, userdata, output: true);

    [UnmanagedCallersOnly]
    static void OnSource(nint pulse, nint info, int last, nint userdata) => OnDevice(pulse, info, last, userdata, output: false);

    static void OnDevice(nint pulse, nint info, int last, nint userdata, bool output)
    {
        try
        {
            if (From(userdata) is not { _disposed: false } mixer || pulse != mixer._pulse)
                return;
            if (last != 0)
            {
                mixer.Answered();
                return;
            }
            if (info == 0 || (!output && *(uint*)(info + SourceMonitorOf) != InvalidIndex))
                return;
            var name = String(info, InfoName);
            var port = *(nint*)(info + InfoActivePort);
            var map = info + InfoChannelMap;
            var balanced = pa_channel_map_can_balance(map) != 0;
            var device = new AudioDevice(name, String(info, InfoDescription), Percent(info + InfoVolume), *(int*)(info + InfoMute) != 0)
            {
                Port = port == 0 ? "" : String(port, PortDescription),
                Balance = balanced ? (int)Math.Round(pa_cvolume_get_balance(info + InfoVolume, map) * 100) : null,
            };
            (output ? mixer._outputs : mixer._inputs).Add(device);
            var key = DeviceKey(output, name);
            mixer._heard[key] = new ReadOnlySpan<byte>((void*)(info + InfoVolume), CVolumeSize).ToArray();
            mixer._heardMaps[key] = new ReadOnlySpan<byte>((void*)map, ChannelMapSize).ToArray();
        }
        catch (Exception e)
        {
            From(userdata)?.Report($"unexpected failure: {e}");
        }
    }

    [UnmanagedCallersOnly]
    static void OnStream(nint pulse, nint info, int last, nint userdata)
    {
        try
        {
            if (From(userdata) is not { _disposed: false } mixer || pulse != mixer._pulse)
                return;
            if (last != 0)
            {
                mixer.Answered();
                return;
            }
            if (info == 0)
                return;
            var properties = *(nint*)(info + StreamProplist);
            // Event sounds come and go; they are not programs to set.
            if (Property(properties, "media.role") == "event")
                return;
            var index = *(uint*)(info + StreamIndex);
            var program = Property(properties, "application.name");
            if (program.Length == 0)
                program = String(info, StreamName);
            var stream = new AudioStream(index, program, Property(properties, "application.icon_name"),
                Property(properties, "application.process.binary"), Percent(info + StreamVolume), *(int*)(info + StreamMute) != 0)
            {
                CanChange = *(int*)(info + StreamHasVolume) != 0 && *(int*)(info + StreamVolumeWritable) != 0,
                Paused = *(int*)(info + StreamCorked) != 0,
            };
            mixer._streams.Add(stream);
            mixer._heard[StreamKey(index)] = new ReadOnlySpan<byte>((void*)(info + StreamVolume), CVolumeSize).ToArray();
        }
        catch (Exception e)
        {
            From(userdata)?.Report($"unexpected failure: {e}");
        }
    }

    /// <summary>On libpulse's thread: the state as it is now, to the context.</summary>
    void Publish(AudioState state, bool connected)
    {
        _context.Post(_ =>
        {
            if (_disposed || (state.Equals(State) && connected == Connected))
                return;
            State = state;
            Connected = connected;
            StateChanged?.Invoke(this, EventArgs.Empty);
            var levels = state.Levels;
            if (levels == Levels)
                return;
            var previous = Levels;
            Levels = levels;
            Changed?.Invoke(this, new AudioLevelsChangedEventArgs(previous, levels));
        }, null);
    }

    void Report(string what) => _context.Post(_ => Diagnostic?.Invoke(this, Names.WithoutAddresses(what)), null);

    /// <summary>Disconnects and stops libpulse's thread.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_loop != 0)
        {
            pa_threaded_mainloop_lock(_loop);
            Drop();
            foreach (var meter in _meters)
            {
                meter.Disposed = true;
                if (meter.Handle.IsAllocated)
                    meter.Handle.Free();
            }
            _meters.Clear();
            pa_threaded_mainloop_unlock(_loop);
            pa_threaded_mainloop_stop(_loop);
            pa_threaded_mainloop_free(_loop);
            _loop = 0;
        }
        if (_self.IsAllocated)
            _self.Free();
        if (_server != 0)
            Marshal.FreeCoTaskMem(_server);
        _ownContext?.Dispose();
    }
}
