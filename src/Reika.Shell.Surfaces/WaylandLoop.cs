// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using NWayland;
using NWayland.Interop;
using NWayland.Protocols.Wayland;

namespace Reika.Shell.Surfaces;

/// <summary>
/// A Wayland connection of a program's own, beside Avalonia's, with its own
/// thread (the shell's window lists and outputs, the settings' displays). The thread waits with <c>wl_display_prepare_read</c> and
/// <c>poll</c>, never <c>wl_display_dispatch</c>; listeners run on it, and
/// so does work handed to <see cref="Post"/>. Two roundtrips after
/// connecting (the globals, then what binding them sent),
/// <see cref="Ready"/> runs once.
/// </summary>
public abstract class WaylandLoop : IDisposable
{
    readonly WlEventQueue _queue;
    readonly int _wake;
    readonly Thread _thread;
    readonly ConcurrentQueue<Action> _work = new();
    volatile bool _stopping;

    /// <summary>Starts listening on a connection; <see cref="Start"/> runs the thread.</summary>
    protected WaylandLoop(WlDisplay display, string name)
    {
        Display = display;
        _queue = display.CreateEventQueue();
        Registry = display.GetRegistry(new RegistryListener(this), _queue);
        _wake = Native.EventFd(0, Native.EfdCloexec | Native.EfdNonblock);
        if (_wake < 0)
            throw new InvalidOperationException($"eventfd failed: errno {Marshal.GetLastPInvokeError()}");
        Display.Sync(new SyncListener(this, second: false), _queue);
        _thread = new Thread(Run) { IsBackground = true, Name = name };
    }

    /// <summary>The connection.</summary>
    protected WlDisplay Display { get; }

    /// <summary>The registry, on the loop's queue.</summary>
    protected WlRegistry Registry { get; }

    /// <summary>True once <see cref="Ready"/> has run.</summary>
    protected bool IsReady { get; private set; }

    /// <summary>Raised on the loop's thread when the connection ends.</summary>
    public event Action? Lost;

    /// <summary>Connects to the compositor the program uses (<c>WAYLAND_DISPLAY</c>), or to a named one.</summary>
    protected static WlDisplay ConnectDisplay(string? display)
    {
        // A socket handed over by WAYLAND_SOCKET can be used only once: by Avalonia.
        if (display is null && Environment.GetEnvironmentVariable("WAYLAND_SOCKET") is { Length: > 0 })
            throw new InvalidOperationException("Started with WAYLAND_SOCKET: no second connection can be made.");
        return WlDisplay.Connect(display);
    }

    /// <summary>Starts the loop's thread.</summary>
    public void Start() => _thread.Start();

    /// <summary>Runs work on the loop's thread, and sends what it asked for.</summary>
    public unsafe void Post(Action work)
    {
        if (_stopping)
            return;
        _work.Enqueue(work);
        ulong one = 1;
        _ = Native.Write(_wake, &one, sizeof(ulong));
    }

    /// <summary>A global was announced; bind what is wanted here.</summary>
    protected abstract void Global(WlRegistry registry, uint name, string @interface, uint version);

    /// <summary>A global went away.</summary>
    protected abstract void GlobalRemove(WlRegistry registry, uint name);

    /// <summary>Everything bound has sent its first state.</summary>
    protected abstract void Ready();

    /// <summary>Releases the protocol objects; the display is closed after.</summary>
    protected abstract void Release();

    void Run()
    {
        var fd = Display.GetFd();
        try
        {
            while (!_stopping)
            {
                while (_work.TryDequeue(out var work))
                    work();
                while (_queue.PrepareRead() != 0)
                    _queue.DispatchPending();
                if (Display.Flush() < 0 && Marshal.GetLastPInvokeError() != Native.EAgain)
                {
                    Display.CancelRead();
                    break;
                }
                if (!Wait(fd))
                {
                    Display.CancelRead();
                    continue;
                }
                if (Display.ReadEvents() < 0)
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

    /// <summary>Waits until the display has data (true) or the loop is woken (false).</summary>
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
        if (fds[1].REvents != 0)
        {
            ulong count;
            _ = Native.Read(_wake, &count, sizeof(ulong));
        }
        return fds[0].REvents != 0 && !_stopping;
    }

    /// <summary>Stops the thread, then releases the objects and closes the connection.</summary>
    public unsafe void Dispose()
    {
        _stopping = true;
        ulong one = 1;
        _ = Native.Write(_wake, &one, sizeof(ulong));
        if (_thread.IsAlive && Thread.CurrentThread != _thread)
            _thread.Join(TimeSpan.FromSeconds(2));
        Release();
        Registry.Dispose();
        _queue.Dispose();
        Display.Dispose();
        _ = Native.Close(_wake);
    }

    sealed class RegistryListener(WaylandLoop loop) : WlRegistry.Listener
    {
        protected override void Global(WlRegistry eventSender, uint name, string @interface, uint version)
            => loop.Global(eventSender, name, @interface, version);

        protected override void GlobalRemove(WlRegistry eventSender, uint name)
            => loop.GlobalRemove(eventSender, name);
    }

    sealed class SyncListener(WaylandLoop loop, bool second) : WlCallback.Listener
    {
        protected override void Done(WlCallback eventSender, uint callbackData)
        {
            eventSender.Dispose();
            if (!second)
            {
                // The globals are known and bound: one more round for what
                // they sent.
                loop.Display.Sync(new SyncListener(loop, second: true), loop._queue);
                return;
            }
            loop.IsReady = true;
            loop.Ready();
        }
    }
}
