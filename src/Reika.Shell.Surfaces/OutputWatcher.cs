// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using NWayland.Protocols.Wayland;

namespace Reika.Shell.Surfaces;

/// <summary>
/// The compositor's outputs, from a Wayland connection of its own (Avalonia
/// keeps its list private, and gives one only once a window exists). Every
/// list it learns goes to <see cref="Changed"/>, on the connection's
/// thread. It binds only <c>wl_output</c>.
/// </summary>
sealed class OutputWatcher : WaylandLoop
{
    readonly Dictionary<uint, Output> _outputs = [];

    OutputWatcher(WlDisplay display) : base(display, "Reika outputs")
    {
    }

    /// <summary>Raised on the watcher's thread with every complete list.</summary>
    public event Action<IReadOnlyList<ShellOutput>>? Changed;

    /// <summary>Connects to the compositor the program uses (<c>WAYLAND_DISPLAY</c>).</summary>
    public static OutputWatcher Connect(string? display = null) => new(ConnectDisplay(display));

    protected override void Global(WlRegistry registry, uint name, string @interface, uint version)
    {
        // `name` needs version 4.
        if (@interface != "wl_output" || version < 4)
            return;
        var output = new Output(version);
        output.Proxy = WlOutput.Bind(registry, name, 4, new OutputListener(this, output));
        _outputs[name] = output;
    }

    protected override void GlobalRemove(WlRegistry registry, uint name)
    {
        if (!_outputs.Remove(name, out var output))
            return;
        output.Proxy.Release();
        Publish();
    }

    protected override void Ready() => Publish();

    protected override void Release()
    {
        foreach (var output in _outputs.Values)
            output.Proxy.Dispose();
    }

    void Publish()
    {
        if (!IsReady)
            return;
        var list = _outputs.Values.Where(o => o.Done && o.Name is not null)
            .Select(o => o.Snapshot()).OrderBy(o => o.Name, StringComparer.Ordinal).ToList();
        Changed?.Invoke(list);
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
}
