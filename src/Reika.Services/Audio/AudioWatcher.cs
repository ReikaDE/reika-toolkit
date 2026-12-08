// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using static Reika.Services.Audio.PulseNative;

namespace Reika.Services.Audio;

/// <summary>An audio device as the watcher sees it: its level in percent (100 is full, more is amplified) and mute.</summary>
public sealed record AudioDevice(string Name, string Description, int Volume, bool Muted);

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
/// Watches the default output's and input's level and mute through
/// libpulse (PipeWire's <c>pipewire-pulse</c>), for the OSD and the tray.
/// It waits for an audio server that is not there yet, and connects again
/// when one goes away. Events are raised on the context given to the
/// constructor.
/// </summary>
public sealed unsafe class AudioWatcher : IDisposable
{
    static readonly TimeSpan s_retry = TimeSpan.FromSeconds(2);

    readonly SynchronizationContext _context;
    readonly SerialContext? _ownContext;
    readonly string _name;
    readonly nint _server;
    GCHandle _self;
    nint _loop, _pulse;
    // Read and written on libpulse's thread, under its lock.
    string _sinkName = "", _sourceName = "";
    AudioDevice? _output, _input;
    bool _disposed;

    /// <summary>A watcher; it starts with <see cref="Start"/>.</summary>
    /// <param name="context">Where events are raised: the UI thread's context. Without one, a thread of its own.</param>
    /// <param name="name">The name the audio server shows for this client.</param>
    /// <param name="server">The server (<c>unix:/path/native</c>); null for the session's.</param>
    public AudioWatcher(SynchronizationContext? context = null, string name = "Reika", string? server = null)
    {
        _name = name;
        _server = server is null ? 0 : Marshal.StringToCoTaskMemUTF8(server);
        if (context is null)
        {
            _ownContext = new SerialContext("audio watcher", e => Report($"unexpected failure: {e}"));
            context = _ownContext;
        }
        _context = context;
    }

    /// <summary>The levels as last heard; read on the context.</summary>
    public AudioLevels Levels { get; private set; } = AudioLevels.None;

    /// <summary>The levels changed.</summary>
    public event EventHandler<AudioLevelsChangedEventArgs>? Changed;

    /// <summary>What happened, in English, for logs.</summary>
    public event EventHandler<string>? Diagnostic;

    /// <summary>Starts watching. False when libpulse cannot be loaded.</summary>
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
        pa_threaded_mainloop_lock(_loop);
        try
        {
            Connect();
        }
        finally
        {
            pa_threaded_mainloop_unlock(_loop);
        }
        return true;
    }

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
        if (_disposed)
            return;
        pa_threaded_mainloop_lock(_loop);
        try
        {
            if (_disposed)
                return;
            if (_pulse != 0)
            {
                pa_context_set_state_callback(_pulse, null, 0);
                pa_context_set_subscribe_callback(_pulse, null, 0);
                pa_context_unref(_pulse);
                _pulse = 0;
            }
            Connect();
        }
        finally
        {
            pa_threaded_mainloop_unlock(_loop);
        }
    }

    static AudioWatcher? From(nint userdata) =>
        userdata == 0 ? null : GCHandle.FromIntPtr(userdata).Target as AudioWatcher;

    [UnmanagedCallersOnly]
    static void OnState(nint pulse, nint userdata)
    {
        try
        {
            if (From(userdata) is not { } watcher || watcher._disposed || pulse != watcher._pulse)
                return;
            switch (pa_context_get_state(pulse))
            {
                case StateReady:
                    watcher.Report("connected to the audio server");
                    Unref(pa_context_subscribe(pulse, MaskSink | MaskSource | MaskServer, 0, 0));
                    watcher.AskServer();
                    break;
                case StateFailed or StateTerminated:
                    watcher.Report("the audio server went away");
                    watcher._sinkName = watcher._sourceName = "";
                    watcher._output = watcher._input = null;
                    watcher.Publish();
                    // Not from inside its own callback.
                    _ = Task.Delay(s_retry).ContinueWith(_ => watcher.Reconnect(), TaskScheduler.Default);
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
            if (From(userdata) is not { } watcher || watcher._disposed)
                return;
            switch (type & FacilityMask)
            {
                case FacilityServer:
                    watcher.AskServer();
                    break;
                case FacilitySink:
                    watcher.AskDevice(output: true);
                    break;
                case FacilitySource:
                    watcher.AskDevice(output: false);
                    break;
            }
        }
        catch (Exception e)
        {
            From(userdata)?.Report($"unexpected failure: {e}");
        }
    }

    void AskServer() => Unref(pa_context_get_server_info(_pulse, &OnServer, GCHandle.ToIntPtr(_self)));

    void AskDevice(bool output)
    {
        var name = output ? _sinkName : _sourceName;
        if (name.Length == 0)
            return;
        var native = Marshal.StringToCoTaskMemUTF8(name);
        try
        {
            var self = GCHandle.ToIntPtr(_self);
            Unref(output
                ? pa_context_get_sink_info_by_name(_pulse, native, &OnSink, self)
                : pa_context_get_source_info_by_name(_pulse, native, &OnSource, self));
        }
        finally
        {
            Marshal.FreeCoTaskMem(native);
        }
    }

    [UnmanagedCallersOnly]
    static void OnServer(nint pulse, nint info, nint userdata)
    {
        try
        {
            if (From(userdata) is not { } watcher || watcher._disposed || info == 0)
                return;
            var sink = String(info, ServerDefaultSink);
            var source = String(info, ServerDefaultSource);
            if (sink != watcher._sinkName)
            {
                watcher._sinkName = sink;
                watcher._output = null;
            }
            if (source != watcher._sourceName)
            {
                watcher._sourceName = source;
                watcher._input = null;
            }
            watcher.Publish();
            watcher.AskDevice(output: true);
            watcher.AskDevice(output: false);
        }
        catch (Exception e)
        {
            From(userdata)?.Report($"unexpected failure: {e}");
        }
    }

    [UnmanagedCallersOnly]
    static void OnSink(nint pulse, nint info, int last, nint userdata) => OnDevice(info, last, userdata, output: true);

    [UnmanagedCallersOnly]
    static void OnSource(nint pulse, nint info, int last, nint userdata) => OnDevice(info, last, userdata, output: false);

    static void OnDevice(nint info, int last, nint userdata, bool output)
    {
        try
        {
            if (From(userdata) is not { } watcher || watcher._disposed || last != 0 || info == 0)
                return;
            var name = String(info, InfoName);
            if (name != (output ? watcher._sinkName : watcher._sourceName))
                return;
            var volume = (int)Math.Round(pa_cvolume_max(info + InfoVolume) * 100.0 / VolumeNorm);
            var device = new AudioDevice(name, String(info, InfoDescription), volume, *(int*)(info + InfoMute) != 0);
            if (output)
                watcher._output = device;
            else
                watcher._input = device;
            watcher.Publish();
        }
        catch (Exception e)
        {
            From(userdata)?.Report($"unexpected failure: {e}");
        }
    }

    /// <summary>On libpulse's thread: the levels as they are now, to the context.</summary>
    void Publish()
    {
        var levels = new AudioLevels(_output, _input);
        _context.Post(_ =>
        {
            if (_disposed || levels == Levels)
                return;
            var previous = Levels;
            Levels = levels;
            Changed?.Invoke(this, new AudioLevelsChangedEventArgs(previous, levels));
        }, null);
    }

    void Report(string what) => _context.Post(_ => Diagnostic?.Invoke(this, what), null);

    /// <summary>Disconnects and stops libpulse's thread.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_loop != 0)
        {
            pa_threaded_mainloop_lock(_loop);
            if (_pulse != 0)
            {
                pa_context_set_state_callback(_pulse, null, 0);
                pa_context_set_subscribe_callback(_pulse, null, 0);
                pa_context_disconnect(_pulse);
                pa_context_unref(_pulse);
                _pulse = 0;
            }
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
