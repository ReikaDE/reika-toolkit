// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Buffers.Binary;
using Avalonia;
using NWayland;
using NWayland.Protocols.ExtWorkspaceV1;
using NWayland.Protocols.Wayland;
using Reika.Protocols.ReikaShellV1;
using Reika.Protocols.Wlr.WlrForeignToplevelManagementUnstableV1;

namespace Reika.Shell.Surfaces;

/// <summary>
/// The window list, the desktops, and the shell protocol, on a connection
/// of their own. Each binds when the compositor offers it (the window list
/// and the shell protocol only to the <c>windows</c> privilege group). A
/// <see cref="Snapshot"/> goes to <see cref="Changed"/> after each
/// <c>done</c>, on the connection's thread.
/// </summary>
sealed class WindowWatcher : WaylandLoop
{
    readonly Dictionary<uint, Output> _outputs = [];
    readonly Dictionary<long, Window> _windows = [];
    readonly List<Desk> _desks = [];
    WlSeat? _seat;
    ZwlrForeignToplevelManagerV1? _list;
    ReikaShellManagerV1? _shell;
    ExtWorkspaceManagerV1? _workspaces;
    ExtWorkspaceGroupHandleV1? _group;
    uint _shellVersion;
    long _nextId = 1;
    string? _primary;
    ReikaShellSwitcherV1? _switcher;
    bool _switcherWanted;
    ReikaShellSnapMenuV1? _snapMenu;
    bool _snapMenuWanted;

    WindowWatcher(WlDisplay display) : base(display, "Reika windows")
    {
    }

    /// <summary>Raised on the connection's thread with the whole state after a change.</summary>
    public event Action<Snapshot>? Changed;

    /// <summary>Raised on the connection's thread when the launcher is asked for on an output.</summary>
    public event Action<string>? Launcher;

    /// <summary>Raised on the connection's thread when the overview is asked for on an output.</summary>
    public event Action<string>? Overview;

    /// <summary>Raised on the connection's thread when the clipboard's history is asked for on an output.</summary>
    public event Action<string>? Clipboard;

    /// <summary>Raised on the connection's thread with each state of the window switcher; null when it is over.</summary>
    public event Action<ShellSwitch?>? Switcher;

    /// <summary>Raised on the connection's thread when the menu of snap layouts opens; with null when it is over.</summary>
    public event Action<ShellSnapMenu?>? SnapMenu;

    /// <summary>Connects to the compositor the program uses (<c>WAYLAND_DISPLAY</c>), or a named one.</summary>
    public static WindowWatcher Connect(string? display = null) => new(ConnectDisplay(display));

    /// <summary>Everything known at once.</summary>
    public sealed record Snapshot(
        IReadOnlyList<ShellToplevel> Windows,
        IReadOnlyList<ShellDesktop> Desktops,
        string? PrimaryOutput,
        bool HasWindowList,
        bool HasShell,
        bool HasDesktops,
        bool CanMoveToDesktop = false);

    // Requests, on the connection's thread through Post.

    public void Activate(long id) => With(id, w => w.Handle.Activate(_seat));

    public void SetMinimized(long id, bool on) => With(id, w =>
    {
        if (on)
            w.Handle.SetMinimized();
        else
            w.Handle.UnsetMinimized();
    });

    public void SetMaximized(long id, bool on) => With(id, w =>
    {
        if (on)
            w.Handle.SetMaximized();
        else
            w.Handle.UnsetMaximized();
    });

    public void SetFullscreen(long id, bool on) => With(id, w =>
    {
        if (on)
            w.Handle.SetFullscreen(null);
        else
            w.Handle.UnsetFullscreen();
    });

    public void Close(long id) => With(id, w => w.Handle.Close());

    public void ActivateDesktop(string id) => Post(() =>
    {
        if (_workspaces is null || _desks.Find(d => d.Id == id) is not { } desk)
            return;
        desk.Handle.Activate();
        _workspaces.Commit();
    });

    public void AddDesktop() => Post(() =>
    {
        if (_workspaces is null || _group is null)
            return;
        // No name: the compositor knows it by its number.
        _group.CreateWorkspace("");
        _workspaces.Commit();
    });

    public void RemoveDesktop(string id) => Post(() =>
    {
        if (_workspaces is null || _desks.Find(d => d.Id == id) is not { } desk)
            return;
        desk.Handle.Remove();
        _workspaces.Commit();
    });

    public void MoveToDesktop(long id, int number) => With(id, w =>
    {
        if (_shellVersion >= 2 && number >= 1)
            w.Extras?.MoveToDesktop((uint)number);
    });

    public void ShowSwitcher() => Post(() =>
    {
        _switcherWanted = true;
        BindSwitcher();
    });

    public void Select(uint serial, string window) => Post(() => _switcher?.Select(serial, window));

    public void Choose(uint serial, string window) => Post(() => _switcher?.Choose(serial, window));

    public void Cancel(uint serial) => Post(() => _switcher?.Cancel(serial));

    void BindSwitcher()
    {
        if (_switcherWanted && _switcher is null && _shell is not null && _shellVersion >= 4)
            _switcher = _shell.GetSwitcher(new SwitcherListener(this));
    }

    public void ShowSnapMenu() => Post(() =>
    {
        _snapMenuWanted = true;
        BindSnapMenu();
    });

    public void Snap(uint serial, ShellZone zone) => Post(() =>
        _snapMenu?.Choose(serial, (uint)zone.Left, (uint)zone.Top, (uint)zone.Right, (uint)zone.Bottom));

    public void CancelSnapMenu(uint serial) => Post(() => _snapMenu?.Cancel(serial));

    void BindSnapMenu()
    {
        if (_snapMenuWanted && _snapMenu is null && _shell is not null && _shellVersion >= 6)
            _snapMenu = _shell.GetSnapMenu(new SnapMenuListener(this));
    }

    void With(long id, Action<Window> request) => Post(() =>
    {
        if (_windows.TryGetValue(id, out var w) && !w.Closed)
            request(w);
    });

    protected override void Global(WlRegistry registry, uint name, string @interface, uint version)
    {
        switch (@interface)
        {
            case "wl_output" when version >= 4:
                var output = new Output();
                output.Proxy = WlOutput.Bind(registry, name, 4, new OutputListener(output));
                _outputs[name] = output;
                break;
            case "wl_seat" when _seat is null:
                _seat = WlSeat.Bind(registry, name, 1);
                break;
            case "zwlr_foreign_toplevel_manager_v1" when _list is null:
                _list = ZwlrForeignToplevelManagerV1.Bind(registry, name, Math.Min(version, 3), new ListListener(this));
                break;
            case "reika_shell_manager_v1" when _shell is null:
                // Version 2: move_to_desktop. Version 3: identifier.
                // Version 4: the window switcher. Version 5: the overview,
                // and windows' places. Version 6: the menu of snap layouts.
                // Version 7: the clipboard's history.
                _shellVersion = Math.Min(version, 7);
                _shell = ReikaShellManagerV1.Bind(registry, name, _shellVersion, new ShellListener(this));
                // Windows the list sent before the shell was bound.
                foreach (var w in _windows.Values)
                    w.Extras ??= _shell.GetWindow(w.Handle, new ExtrasListener(w));
                BindSwitcher();
                BindSnapMenu();
                break;
            case "ext_workspace_manager_v1" when _workspaces is null:
                _workspaces = ExtWorkspaceManagerV1.Bind(registry, name, 1, new WorkspacesListener(this));
                break;
        }
    }

    protected override void GlobalRemove(WlRegistry registry, uint name)
    {
        if (_outputs.Remove(name, out var output))
            output.Proxy.Release();
    }

    protected override void Ready() => Publish();

    protected override void Release()
    {
        foreach (var w in _windows.Values)
        {
            w.Extras?.Dispose();
            w.Handle.Dispose();
        }
        foreach (var d in _desks)
            d.Handle.Dispose();
        _group?.Dispose();
        foreach (var o in _outputs.Values)
            o.Proxy.Dispose();
        _list?.Dispose();
        _switcher?.Dispose();
        _snapMenu?.Dispose();
        _shell?.Dispose();
        _workspaces?.Dispose();
        _seat?.Dispose();
    }

    string? OutputName(WlOutput? proxy)
        => proxy is null ? null : _outputs.Values.FirstOrDefault(o => ReferenceEquals(o.Proxy, proxy))?.Name;

    void Publish()
    {
        if (!IsReady)
            return;
        var windows = _windows.Values.Where(w => w.Seen && !w.Closed).OrderBy(w => w.Id)
            .Select(w => w.Snapshot()).ToList();
        var desks = _desks.Where(d => d.Seen).OrderBy(d => d.Number)
            .Select(d => new ShellDesktop(d.Id, d.Name, d.Number, d.Active, d.Urgent)).ToList();
        Changed?.Invoke(new Snapshot(windows, desks, _primary, _list is not null, _shell is not null, _workspaces is not null, _shellVersion >= 2));
    }

    sealed class Output
    {
        public WlOutput Proxy { get; set; } = null!;
        public string? Name { get; set; }
    }

    sealed class OutputListener(Output o) : WlOutput.Listener
    {
        protected override void Name(WlOutput eventSender, string name) => o.Name = name;

        protected override void Geometry(WlOutput eventSender, int x, int y, int physicalWidth, int physicalHeight,
            WlOutput.SubpixelEnum subpixel, string make, string model, WlOutput.TransformEnum transform)
        {
        }

        protected override void Mode(WlOutput eventSender, WlOutput.ModeEnum flags, int width, int height, int refresh)
        {
        }

        protected override void Scale(WlOutput eventSender, int factor)
        {
        }

        protected override void Done(WlOutput eventSender)
        {
        }
    }

    sealed class Window(long id)
    {
        public long Id { get; } = id;
        public ZwlrForeignToplevelHandleV1 Handle { get; set; } = null!;
        public ReikaShellWindowV1? Extras { get; set; }
        public string Title { get; set; } = "";
        public string AppId { get; set; } = "";
        public ShellWindowStates States { get; set; }
        public List<WlOutput> Outputs { get; } = [];
        public Window? Parent { get; set; }
        public bool Attention { get; set; }
        public int Desktop { get; set; }
        public string Icon { get; set; } = "";
        public string Identifier { get; set; } = "";
        public ShellPlace? Place { get; set; }
        /// <summary>The first <c>done</c> came: complete.</summary>
        public bool Seen { get; set; }
        public bool Closed { get; set; }
        public Func<WlOutput?, string?> Names { get; set; } = _ => null;

        public ShellToplevel Snapshot() => new(Id, Title, AppId, States,
            Outputs.Select(Names).OfType<string>().ToList(), Parent?.Id, Attention, Desktop, Icon, Identifier, Place);
    }

    sealed class ListListener(WindowWatcher w) : ZwlrForeignToplevelManagerV1.Listener
    {
        protected override void Toplevel(ZwlrForeignToplevelManagerV1 eventSender,
            NewId<ZwlrForeignToplevelHandleV1, ZwlrForeignToplevelHandleV1.Listener> toplevel)
        {
            var window = new Window(w._nextId++) { Names = w.OutputName };
            window.Handle = toplevel.GetAndConsume(new HandleListener(w, window));
            if (w._shell is not null)
                window.Extras = w._shell.GetWindow(window.Handle, new ExtrasListener(window));
            w._windows[window.Id] = window;
        }

        protected override void Finished(ZwlrForeignToplevelManagerV1 eventSender)
        {
            w._list = null;
            w.Publish();
        }
    }

    sealed class HandleListener(WindowWatcher w, Window window) : ZwlrForeignToplevelHandleV1.Listener
    {
        protected override void Title(ZwlrForeignToplevelHandleV1 eventSender, string title) => window.Title = title;

        protected override void AppId(ZwlrForeignToplevelHandleV1 eventSender, string appId) => window.AppId = appId;

        protected override void OutputEnter(ZwlrForeignToplevelHandleV1 eventSender, WlOutput? output)
        {
            if (output is not null && !window.Outputs.Contains(output))
                window.Outputs.Add(output);
        }

        protected override void OutputLeave(ZwlrForeignToplevelHandleV1 eventSender, WlOutput? output)
        {
            if (output is not null)
                window.Outputs.Remove(output);
        }

        protected override void State(ZwlrForeignToplevelHandleV1 eventSender, ReadOnlySpan<byte> state)
        {
            var states = ShellWindowStates.None;
            for (var i = 0; i + 4 <= state.Length; i += 4)
            {
                states |= (ZwlrForeignToplevelHandleV1.StateEnum)BinaryPrimitives.ReadUInt32LittleEndian(state[i..]) switch
                {
                    ZwlrForeignToplevelHandleV1.StateEnum.Maximized => ShellWindowStates.Maximized,
                    ZwlrForeignToplevelHandleV1.StateEnum.Minimized => ShellWindowStates.Minimized,
                    ZwlrForeignToplevelHandleV1.StateEnum.Activated => ShellWindowStates.Activated,
                    ZwlrForeignToplevelHandleV1.StateEnum.Fullscreen => ShellWindowStates.Fullscreen,
                    _ => ShellWindowStates.None,
                };
            }
            window.States = states;
        }

        protected override void Parent(ZwlrForeignToplevelHandleV1 eventSender, ZwlrForeignToplevelHandleV1? parent)
            => window.Parent = parent is null ? null : w._windows.Values.FirstOrDefault(x => ReferenceEquals(x.Handle, parent));

        protected override void Done(ZwlrForeignToplevelHandleV1 eventSender)
        {
            // The extras are asked for after the handle's first state, and
            // come with a later done: wait for them, so that no window is
            // shown on desktop 0.
            if (window.Extras is not null && window.Desktop == 0)
                return;
            window.Seen = true;
            w.Publish();
        }

        protected override void Closed(ZwlrForeignToplevelHandleV1 eventSender)
        {
            window.Closed = true;
            w._windows.Remove(window.Id);
            foreach (var other in w._windows.Values)
            {
                if (other.Parent == window)
                    other.Parent = null;
            }
            window.Extras?.Destroy();
            window.Handle.Destroy();
            w.Publish();
        }
    }

    sealed class ExtrasListener(Window window) : ReikaShellWindowV1.Listener
    {
        protected override void Attention(ReikaShellWindowV1 eventSender, uint asks) => window.Attention = asks != 0;

        protected override void Desktop(ReikaShellWindowV1 eventSender, uint number) => window.Desktop = (int)number;

        protected override void Icon(ReikaShellWindowV1 eventSender, string name) => window.Icon = name;

        protected override void Identifier(ReikaShellWindowV1 eventSender, string identifier) => window.Identifier = identifier;

        protected override void Place(ReikaShellWindowV1 eventSender, string output, int x, int y, int width, int height,
            int outputWidth, int outputHeight)
            => window.Place = new ShellPlace(output, new Rect(x, y, width, height), new Size(outputWidth, outputHeight));
    }

    sealed class ShellListener(WindowWatcher w) : ReikaShellManagerV1.Listener
    {
        protected override void Launcher(ReikaShellManagerV1 eventSender, string output) => w.Launcher?.Invoke(output);

        protected override void Overview(ReikaShellManagerV1 eventSender, string output) => w.Overview?.Invoke(output);

        protected override void Clipboard(ReikaShellManagerV1 eventSender, string output) => w.Clipboard?.Invoke(output);

        protected override void PrimaryOutput(ReikaShellManagerV1 eventSender, string output)
        {
            w._primary = output;
            w.Publish();
        }
    }

    sealed class SwitcherListener(WindowWatcher w) : ReikaShellSwitcherV1.Listener
    {
        readonly List<string> _windows = [];

        protected override void Window(ReikaShellSwitcherV1 eventSender, string identifier) => _windows.Add(identifier);

        protected override void Show(ReikaShellSwitcherV1 eventSender, uint serial, string output, string selected)
        {
            w.Switcher?.Invoke(new ShellSwitch(serial, output, [.. _windows], selected));
            _windows.Clear();
        }

        protected override void Hide(ReikaShellSwitcherV1 eventSender, uint serial) => w.Switcher?.Invoke(null);
    }

    sealed class SnapMenuListener(WindowWatcher w) : ReikaShellSnapMenuV1.Listener
    {
        protected override void Show(ReikaShellSnapMenuV1 eventSender, uint serial, ReikaShellSnapMenuV1.SourceEnum source,
            string identifier, string output, int x, int y, int width, int height)
            => w.SnapMenu?.Invoke(new ShellSnapMenu(serial, source == ReikaShellSnapMenuV1.SourceEnum.Key, identifier, output,
                new Rect(x, y, width, height)));

        protected override void Hide(ReikaShellSnapMenuV1 eventSender, uint serial) => w.SnapMenu?.Invoke(null);
    }

    sealed class Desk
    {
        public ExtWorkspaceHandleV1 Handle { get; set; } = null!;
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public int Number { get; set; }
        public bool Active { get; set; }
        public bool Urgent { get; set; }
        public bool Seen { get; set; }
    }

    sealed class WorkspacesListener(WindowWatcher w) : ExtWorkspaceManagerV1.Listener
    {
        protected override void WorkspaceGroup(ExtWorkspaceManagerV1 eventSender,
            NewId<ExtWorkspaceGroupHandleV1, ExtWorkspaceGroupHandleV1.Listener> workspaceGroup)
            // One group spans every output. New desktops are asked for there.
            => w._group = workspaceGroup.GetAndConsume(new GroupListener(w));

        protected override void Workspace(ExtWorkspaceManagerV1 eventSender,
            NewId<ExtWorkspaceHandleV1, ExtWorkspaceHandleV1.Listener> workspace)
        {
            var desk = new Desk();
            desk.Handle = workspace.GetAndConsume(new DeskListener(w, desk));
            w._desks.Add(desk);
        }

        protected override void Done(ExtWorkspaceManagerV1 eventSender)
        {
            foreach (var d in w._desks)
                d.Seen = true;
            w.Publish();
        }

        protected override void Finished(ExtWorkspaceManagerV1 eventSender)
        {
            w._workspaces = null;
            w.Publish();
        }
    }

    sealed class GroupListener(WindowWatcher w) : ExtWorkspaceGroupHandleV1.Listener
    {
        protected override void Removed(ExtWorkspaceGroupHandleV1 eventSender)
        {
            if (w._group == eventSender)
                w._group = null;
            eventSender.Destroy();
        }
    }

    sealed class DeskListener(WindowWatcher w, Desk desk) : ExtWorkspaceHandleV1.Listener
    {
        protected override void Id(ExtWorkspaceHandleV1 eventSender, string id) => desk.Id = id;

        protected override void Name(ExtWorkspaceHandleV1 eventSender, string name) => desk.Name = name;

        protected override void Coordinates(ExtWorkspaceHandleV1 eventSender, ReadOnlySpan<byte> coordinates)
        {
            if (coordinates.Length >= 4)
                desk.Number = (int)BinaryPrimitives.ReadUInt32LittleEndian(coordinates) + 1;
        }

        protected override void State(ExtWorkspaceHandleV1 eventSender, ExtWorkspaceHandleV1.StateEnum state)
        {
            desk.Active = state.HasFlag(ExtWorkspaceHandleV1.StateEnum.Active);
            desk.Urgent = state.HasFlag(ExtWorkspaceHandleV1.StateEnum.Urgent);
        }

        protected override void Removed(ExtWorkspaceHandleV1 eventSender)
        {
            w._desks.Remove(desk);
            desk.Handle.Destroy();
        }
    }
}
