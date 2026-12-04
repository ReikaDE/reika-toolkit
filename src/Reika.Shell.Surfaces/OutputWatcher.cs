// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using NWayland;
using NWayland.Interop;
using NWayland.Protocols.Wayland;

namespace Reika.Shell.Surfaces;

/// <summary>
/// The compositor's outputs, from a Wayland connection of its own (Avalonia
/// keeps its list private, and gives one only once a window exists). The
/// connection has its own thread, which waits with
/// <c>wl_display_prepare_read</c> and <c>poll</c>, never
/// <c>wl_display_dispatch</c>; every list it learns goes to
/// <see cref="Changed"/>, on that thread. It binds only <c>wl_output</c>.
/// </summary>
sealed class OutputWatcher : IDisposable
{
    readonly WlDisplay _display;
    readonly WlEventQueue _queue;
    readonly WlRegistry _registry;
    readonly int _wake;
    readonly Thread _thread;
    readonly Dictionary<uint, Output> _outputs = [];
    volatile bool _stopping;
    bool _initial = true;

    OutputWatcher(WlDisplay display)
    {
        _display = display;
        _queue = display.CreateEventQueue();
        _registry = display.GetRegistry(new RegistryListener(this), _queue);
        _wake = Native.EventFd(0, Native.EfdCloexec | Native.EfdNonblock);
        if (_wake < 0)
            throw new InvalidOperationException($"eventfd failed: errno {Marshal.GetLastPInvokeError()}");
        // Once the globals are known, and again once each output has sent `done`.
        _display.Sync(new SyncListener(this, second: false), _queue);
        _thread = new Thread(Run) { IsBackground = true, Name = "Reika outputs" };
    }

    /// <summary>Raised on the watcher's thread with every complete list.</summary>
    public event Action<IReadOnlyList<ShellOutput>>? Changed;

    /// <summary>Raised on the watcher's thread when the connection ends.</summary>
    public event Action? Lost;

    /// <summary>Connects to the compositor the program uses (<c>WAYLAND_DISPLAY</c>).</summary>
    public static OutputWatcher Connect(string? display = null)
    {
        // A socket handed over by WAYLAND_SOCKET can be used only once: by Avalonia.
        if (display is null && Environment.GetEnvironmentVariable("WAYLAND_SOCKET") is { Length: > 0 })
            throw new InvalidOperationException("Started with WAYLAND_SOCKET: no second connection can be made.");
        return new OutputWatcher(WlDisplay.Connect(display));
    }

    public void Start() => _thread.Start();

    void Run()
    {
        var fd = _display.GetFd();
        try
        {
            while (!_stopping)
            {
                while (_queue.PrepareRead() != 0)
                    _queue.DispatchPending();
                if (_display.Flush() < 0 && Marshal.GetLastPInvokeError() != Native.EAgain)
                {
                    _display.CancelRead();
                    break;
                }
                if (!Wait(fd))
                {
                    _display.CancelRead();
                    continue;
                }
                if (_display.ReadEvents() < 0)
                    break;
                _queue.DispatchPending();
            }
        }
        catch (NWaylandException)
        {
            // The compositor went away or ended the connection: the program's
            // own connection handles that.
        }
        if (!_stopping)
            Lost?.Invoke();
    }

    /// <summary>Waits until the display has data (true) or the watcher is woken (false).</summary>
    unsafe bool Wait(int fd)
    {
        var fds = stackalloc Native.PollFd[2];
        fds[0] = new Native.PollFd { Fd = fd, Events = Native.PollIn };
        fds[1] = new Native.PollFd { Fd = _wake, Events = Native.PollIn };
        while (Native.Poll(fds, 2, -1) < 0)
        {
            if (Marshal.GetLastPInvokeError() != Native.EIntr)
                throw new InvalidOperationException($"poll failed: errno {Marshal.GetLastPInvokeError()}");
        }
        return fds[0].REvents != 0 && !_stopping;
    }

    void Publish()
    {
        if (_initial)
            return;
        var list = _outputs.Values.Where(o => o.Done && o.Name is not null)
            .Select(o => o.Snapshot()).OrderBy(o => o.Name, StringComparer.Ordinal).ToList();
        Changed?.Invoke(list);
    }

    public unsafe void Dispose()
    {
        _stopping = true;
        ulong one = 1;
        _ = Native.Write(_wake, &one, sizeof(ulong));
        if (_thread.IsAlive && Thread.CurrentThread != _thread)
            _thread.Join(TimeSpan.FromSeconds(2));
        foreach (var output in _outputs.Values)
            output.Proxy.Dispose();
        _registry.Dispose();
        _queue.Dispose();
        _display.Dispose();
        _ = Native.Close(_wake);
    }

    sealed class Output(uint version)
    {
        public WlOutput Proxy { get; set; } = null!;
        public uint Version { get; } = version;
        public string? Name { get; set; }
        public string? Description { get; set; }
        public string? Make { get; set; }
        public string? Model { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public bool Done { get; set; }

        public ShellOutput Snapshot() => new(Name!, Description, Make, Model, Width, Height);
    }

    sealed class RegistryListener(OutputWatcher w) : WlRegistry.Listener
    {
        protected override void Global(WlRegistry eventSender, uint name, string @interface, uint version)
        {
            // `name` needs version 4.
            if (@interface != "wl_output" || version < 4)
                return;
            var output = new Output(version);
            output.Proxy = WlOutput.Bind(eventSender, name, 4, new OutputListener(w, output));
            w._outputs[name] = output;
        }

        protected override void GlobalRemove(WlRegistry eventSender, uint name)
        {
            if (!w._outputs.Remove(name, out var output))
                return;
            output.Proxy.Release();
            w.Publish();
        }
    }

    sealed class OutputListener(OutputWatcher w, Output o) : WlOutput.Listener
    {
        protected override void Name(WlOutput eventSender, string name) => o.Name = name;

        protected override void Description(WlOutput eventSender, string description) => o.Description = description;

        protected override void Geometry(WlOutput eventSender, int x, int y, int physicalWidth, int physicalHeight,
            WlOutput.SubpixelEnum subpixel, string make, string model, WlOutput.TransformEnum transform)
        {
            o.Make = make;
            o.Model = model;
        }

        protected override void Mode(WlOutput eventSender, WlOutput.ModeEnum flags, int width, int height, int refresh)
        {
            if (flags.HasFlag(WlOutput.ModeEnum.Current))
                (o.Width, o.Height) = (width, height);
        }

        protected override void Scale(WlOutput eventSender, int factor)
        {
        }

        protected override void Done(WlOutput eventSender)
        {
            o.Done = true;
            w.Publish();
        }
    }

    sealed class SyncListener(OutputWatcher w, bool second) : WlCallback.Listener
    {
        protected override void Done(WlCallback eventSender, uint callbackData)
        {
            eventSender.Dispose();
            if (!second)
            {
                // The globals are known and the outputs bound: one more round
                // for their `done`.
                w._display.Sync(new SyncListener(w, second: true), w._queue);
                return;
            }
            w._initial = false;
            w.Publish();
        }
    }
}
