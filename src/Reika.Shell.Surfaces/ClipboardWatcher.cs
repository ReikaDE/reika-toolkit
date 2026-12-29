// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using NWayland;
using NWayland.Protocols.ExtDataControlV1;
using NWayland.Protocols.Wayland;

namespace Reika.Shell.Surfaces;

/// <summary>
/// Keeps what is copied, on a connection of its own (<c>ext-data-control-v1</c>,
/// only for the <c>clipboard</c> privilege group). Each entry is read as it
/// is copied. When the program it is from closes, the entry is offered again
/// from here, so it can still be pasted. Everything runs on the connection's
/// thread, but the pipes, which can wait for other programs.
/// </summary>
sealed class ClipboardWatcher : WaylandLoop
{
    /// <summary>
    /// How long the clipboard is empty before it gets its entry back: a
    /// program that empties it to copy something else is not cut across.
    /// </summary>
    static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(100);

    /// <summary>Offered beside an entry's types, to know it again.</summary>
    internal const string OwnType = "application/x-reika-clipboard-history";

    readonly ClipboardHistory _history = new();
    WlSeat? _seat;
    ExtDataControlManagerV1? _manager;
    ExtDataControlDeviceV1? _device;
    bool _enabled = true;

    /// <summary>Counts what programs copied, and the first of them that may be kept.</summary>
    long _copies;
    long _keptFrom;

    /// <summary>What is on the clipboard now, if it is kept; and whether nothing is.</summary>
    long? _current;
    bool _empty = true;

    /// <summary>The last offer, until the next one.</summary>
    Offer? _offer;

    /// <summary>A copy is being read; the latest one after it waits.</summary>
    bool _reading;
    bool _waiting;

    /// <summary>What is offered from here, and which entry it is.</summary>
    ExtDataControlSourceV1? _source;
    ClipboardEntry? _offered;

    ClipboardWatcher(WlDisplay display) : base(display, "Reika clipboard")
    {
    }

    /// <summary>Connects to the compositor the program uses (<c>WAYLAND_DISPLAY</c>), or a named one.</summary>
    public static ClipboardWatcher Connect(string? display = null) => new(ConnectDisplay(display));

    /// <summary>Raised on the connection's thread with the entries after a change, the latest first; first once it is known whether it works.</summary>
    public event Action<Snapshot>? Changed;

    /// <param name="Entries">The entries, the latest first.</param>
    /// <param name="Available">Whether the compositor lets this program see the clipboard.</param>
    /// <param name="Enabled">Whether copies are kept.</param>
    public sealed record Snapshot(IReadOnlyList<ClipboardEntry> Entries, bool Available, bool Enabled);

    /// <summary>Puts an entry on the clipboard, and first.</summary>
    public void Choose(long id) => Post(() =>
    {
        if (_history.Find(id) is not { } entry)
            return;
        Put(_history.Add(entry));
        Publish();
    });

    /// <summary>Forgets an entry, on the clipboard too if it is there from here.</summary>
    public void Remove(long id) => Post(() =>
    {
        if (!_history.Remove(id))
            return;
        Forget(e => e == id);
        Publish();
    });

    /// <summary>Forgets every entry.</summary>
    public void Clear() => Post(() =>
    {
        ForgetAll();
        Publish();
    });

    /// <summary>Whether copies are kept. Turned off, it also forgets every entry.</summary>
    public void SetEnabled(bool enabled) => Post(() =>
    {
        if (_enabled == enabled)
            return;
        _enabled = enabled;
        if (!enabled)
            ForgetAll();
        Publish();
    });

    void ForgetAll()
    {
        _history.Clear();
        Forget(_ => true);
        // What is being read, or waits for it, is not kept either.
        _keptFrom = _copies + 1;
        _waiting = false;
    }

    void Forget(Func<long, bool> which)
    {
        if (_current is { } current && which(current))
            _current = null;
        if (_offered is { } offered && which(offered.Id))
        {
            _device?.SetSelection(null);
            DropSource();
        }
    }

    /// <summary>Offers an entry to every program.</summary>
    void Put(ClipboardEntry entry)
    {
        if (_manager is null || _device is null)
            return;
        var source = _manager.CreateDataSource(new SourceListener(this, entry));
        foreach (var type in entry.Types)
            source.Offer(type);
        source.Offer(OwnType);
        _device.SetSelection(source);
        DropSource();
        (_source, _offered) = (source, entry);
    }

    void DropSource()
    {
        _source?.Destroy();
        (_source, _offered) = (null, null);
    }

    void Selected(Offer? offer)
    {
        _offer?.Proxy.Destroy();
        _offer = offer;
        _empty = offer is null;
        if (offer is null)
        {
            _waiting = false;
            RestoreSoon();
            return;
        }
        if (offer.Types.Contains(OwnType))
        {
            _current = _offered?.Id;
            _waiting = false;
            return;
        }
        _copies++;
        _current = null;
        _waiting = _enabled;
        ReadNext();
    }

    /// <summary>
    /// Reads the latest copy, one at a time: a program that hangs holds one
    /// thread, and what is copied in between is left out.
    /// </summary>
    void ReadNext()
    {
        if (_reading || !_waiting || _offer is not { } offer)
            return;
        _waiting = false;
        var types = ClipboardTypes.Choose(offer.Types);
        if (types.Count == 0)
            return;
        List<(string Type, int Limit, int Fd)> pipes = [];
        foreach (var (type, limit) in types)
        {
            // Out of file descriptors: this copy is not kept, or not all of it.
            if (ClipboardPipe.Open() is not { } pipe)
                break;
            var (read, write) = pipe;
            offer.Proxy.Receive(type, write);
            // The connection has its own copy of it.
            _ = Native.Close(write);
            pipes.Add((type, limit, read));
        }
        _reading = true;
        var copy = _copies;
        _ = Task.Run(async () =>
        {
            ClipboardEntry? entry = null;
            try
            {
                // Together: a program may send them in any order.
                var parts = await Task.WhenAll(pipes.Select(p => Task.Run(() => (p.Type, Data: ClipboardPipe.Read(p.Fd, p.Limit))))).ConfigureAwait(false);
                entry = ClipboardTypes.Entry(parts.Where(p => p.Data is not null).ToDictionary(p => p.Type, p => p.Data!));
            }
            finally
            {
                // Whatever happened, so that the next copy is read.
                Post(() => Read(copy, entry));
            }
        });
    }

    void Read(long copy, ClipboardEntry? entry)
    {
        _reading = false;
        if (entry is not null && _enabled && _keptFrom <= copy)
        {
            entry = _history.Add(entry);
            if (copy == _copies && _source is null)
            {
                _current = entry.Id;
                // Its program is gone already.
                if (_empty)
                    RestoreSoon();
            }
            Publish();
        }
        ReadNext();
    }

    void RestoreSoon()
    {
        if (_current is not { } id)
            return;
        var copy = _copies;
        _ = Task.Delay(Rest).ContinueWith(_ => Post(() =>
        {
            if (_empty && copy == _copies && _current == id && _source is null && _history.Find(id) is { } entry)
                Put(entry);
        }), TaskScheduler.Default);
    }

    protected override void Global(WlRegistry registry, uint name, string @interface, uint version)
    {
        switch (@interface)
        {
            case "wl_seat" when _seat is null:
                _seat = WlSeat.Bind(registry, name, 1);
                break;
            case "ext_data_control_manager_v1" when _manager is null:
                _manager = ExtDataControlManagerV1.Bind(registry, name, 1);
                break;
        }
        if (_device is null && _seat is not null && _manager is not null)
            _device = _manager.GetDataDevice(_seat, new DeviceListener(this));
    }

    protected override void GlobalRemove(WlRegistry registry, uint name)
    {
    }

    protected override void Ready() => Publish();

    void Publish()
    {
        if (IsReady)
            Changed?.Invoke(new Snapshot([.. _history.Entries], _device is not null, _enabled));
    }

    protected override void Release()
    {
        _source?.Dispose();
        _offer?.Proxy.Dispose();
        _device?.Dispose();
        _manager?.Dispose();
        _seat?.Dispose();
    }

    /// <summary>What a program offers.</summary>
    sealed class Offer
    {
        public ExtDataControlOfferV1 Proxy { get; set; } = null!;
        public HashSet<string> Types { get; } = [];
    }

    sealed class OfferListener(Offer offer) : ExtDataControlOfferV1.Listener
    {
        protected override void Offer(ExtDataControlOfferV1 eventSender, string mimeType) => offer.Types.Add(mimeType);
    }

    sealed class DeviceListener(ClipboardWatcher w) : ExtDataControlDeviceV1.Listener
    {
        /// <summary>Introduced, and not selected yet.</summary>
        readonly List<Offer> _new = [];

        protected override void DataOffer(ExtDataControlDeviceV1 eventSender, NewId<ExtDataControlOfferV1, ExtDataControlOfferV1.Listener> id)
        {
            var offer = new Offer();
            offer.Proxy = id.GetAndConsume(new OfferListener(offer));
            _new.Add(offer);
        }

        protected override void Selection(ExtDataControlDeviceV1 eventSender, ExtDataControlOfferV1? id) => w.Selected(Take(id));

        // What is only selected is not kept.
        protected override void PrimarySelection(ExtDataControlDeviceV1 eventSender, ExtDataControlOfferV1? id) => Take(id)?.Proxy.Destroy();

        protected override void Finished(ExtDataControlDeviceV1 eventSender)
        {
            w._device?.Destroy();
            w._device = null;
            w.Publish();
        }

        Offer? Take(ExtDataControlOfferV1? proxy)
        {
            if (proxy is null || _new.Find(o => ReferenceEquals(o.Proxy, proxy)) is not { } offer)
                return null;
            _new.Remove(offer);
            return offer;
        }
    }

    sealed class SourceListener(ClipboardWatcher w, ClipboardEntry entry) : ExtDataControlSourceV1.Listener
    {
        protected override void Send(ExtDataControlSourceV1 eventSender, string mimeType, WaylandFd fd)
        {
            var pipe = fd.Consume();
            var data = entry.Data(mimeType) ?? [];
            _ = Task.Run(() => ClipboardPipe.Write(pipe, data));
        }

        protected override void Cancelled(ExtDataControlSourceV1 eventSender)
        {
            if (!ReferenceEquals(eventSender, w._source))
                return;
            // Replaced, or emptied on purpose: then it stays empty.
            w._current = null;
            w.DropSource();
        }
    }
}
