// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Buffers.Binary;

namespace Reika.Services.Network;

/// <summary>What a radio is for, as the kernel numbers it.</summary>
public enum RadioKind
{
    /// <summary>Wi-Fi.</summary>
    Wifi = 1,
    /// <summary>Bluetooth.</summary>
    Bluetooth = 2,
    /// <summary>Ultra-wideband.</summary>
    UltraWideband = 3,
    /// <summary>WiMAX.</summary>
    Wimax = 4,
    /// <summary>Mobile broadband.</summary>
    Mobile = 5,
    /// <summary>GPS.</summary>
    Gps = 6,
    /// <summary>FM radio.</summary>
    Fm = 7,
    /// <summary>NFC.</summary>
    Nfc = 8,
}

/// <summary>
/// Airplane mode: all of the computer's radios off, through the kernel's
/// <c>/dev/rfkill</c>, which the user at the screen may write to. Its state
/// is the radios' own, so the computer's airplane key counts as well.
/// Events are raised on the context given to the constructor.
/// </summary>
public sealed class RadioSwitch : IDisposable
{
    const string Kernel = "/dev/rfkill";
    const int EventSize = 8;
    const byte Add = 0, Delete = 1, Change = 2, ChangeAll = 3;

    readonly SynchronizationContext _context;
    readonly SerialContext? _ownContext;
    readonly Func<Stream> _read, _write;
    readonly Dictionary<uint, (RadioKind Kind, bool Off, bool Held)> _radios = [];
    volatile bool _disposed;

    /// <summary>A switch; it starts with <see cref="Start"/>.</summary>
    /// <param name="context">Where events are raised: the UI thread's context. Without one, a thread of its own.</param>
    /// <param name="device">The kernel's device; another one in tests.</param>
    public RadioSwitch(SynchronizationContext? context = null, string device = Kernel)
        : this(context, () => Open(device, FileAccess.Read), () => Open(device, FileAccess.Write))
    {
    }

    internal RadioSwitch(SynchronizationContext? context, Func<Stream> read, Func<Stream> write)
    {
        if (context is null)
        {
            _ownContext = new SerialContext("radio switch", e => Report($"unexpected failure: {e}"));
            context = _ownContext;
        }
        _context = context;
        _read = read;
        _write = write;
    }

    static FileStream Open(string device, FileAccess access) => new(device, new FileStreamOptions
    {
        Mode = FileMode.Open,
        Access = access,
        Share = FileShare.ReadWrite,
        BufferSize = 0,
    });

    /// <summary>The computer has radios that can be switched; read on the context.</summary>
    public bool Available => _radios.Count > 0;

    /// <summary>Every radio is off; read on the context.</summary>
    public bool Airplane => _radios.Count > 0 && _radios.Values.All(r => r.Off || r.Held);

    /// <summary>The computer has radios of a kind; read on the context.</summary>
    /// <param name="kind">Which.</param>
    public bool Has(RadioKind kind) => _radios.Values.Any(r => r.Kind == kind);

    /// <summary>All radios of a kind are off by a switch on the computer, which no program can change; read on the context.</summary>
    /// <param name="kind">Which.</param>
    public bool IsHeld(RadioKind kind) => Has(kind) && _radios.Values.Where(r => r.Kind == kind).All(r => r.Held);

    /// <summary>
    /// What was on before airplane mode, and is turned on after it. A
    /// program that wants to know after its next start saves it. Empty: all.
    /// </summary>
    public IReadOnlyList<RadioKind> Before { get; set; } = [];

    /// <summary>Something changed.</summary>
    public event EventHandler? Changed;

    /// <summary>The radios of one kind came, went, or were switched.</summary>
    public event EventHandler<RadioKind>? KindChanged;

    /// <summary>What happened, in English, for logs.</summary>
    public event EventHandler<string>? Diagnostic;

    /// <summary>Follows the radios from now on. False without <c>/dev/rfkill</c>.</summary>
    public bool Start()
    {
        Stream stream;
        try
        {
            stream = _read();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Report($"no radio switch: {e.Message}");
            return false;
        }
        // A read of the device waits for the next event, and cannot be
        // called off: the thread ends with the program.
        new Thread(() => Follow(stream)) { IsBackground = true, Name = "radio switch" }.Start();
        return true;
    }

    void Follow(Stream stream)
    {
        using (stream)
        {
            var data = new byte[EventSize];
            try
            {
                while (!_disposed)
                {
                    stream.ReadExactly(data);
                    var index = BinaryPrimitives.ReadUInt32LittleEndian(data);
                    var (kind, what, off, held) = ((RadioKind)data[4], data[5], data[6] != 0, data[7] != 0);
                    Post(() => Heard(index, kind, what, off, held));
                }
            }
            catch (Exception e) when (e is IOException or EndOfStreamException or ObjectDisposedException)
            {
                Report($"the radio switch ended: {e.Message}");
            }
        }
    }

    void Heard(uint index, RadioKind kind, byte what, bool off, bool held)
    {
        var before = (Available, Airplane);
        var known = _radios.TryGetValue(index, out var old);
        if (what == Delete)
            _radios.Remove(index);
        else if (what is Add or Change)
            _radios[index] = (kind, off, held);
        if (before != (Available, Airplane))
            Changed?.Invoke(this, EventArgs.Empty);
        if (known != _radios.TryGetValue(index, out var now) || old != now)
            KindChanged?.Invoke(this, known ? old.Kind : kind);
    }

    /// <summary>
    /// Turns airplane mode on or off. Off turns on what was on before it
    /// (<see cref="Before"/>). Call it on the context. False when it cannot.
    /// </summary>
    public bool SetAirplane(bool on)
    {
        if (on == Airplane || !Available)
            return Available;
        try
        {
            using var stream = _write();
            if (on)
            {
                Before = [.. _radios.Values.Where(r => !r.Off).Select(r => r.Kind).Distinct().Order()];
                Send(stream, 0, off: true);
            }
            else if (Before.Count == 0)
                Send(stream, 0, off: false);
            else
                foreach (var kind in Before)
                    Send(stream, (byte)kind, off: false);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Report($"cannot switch the radios: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// Turns all radios of one kind on or off; systemd keeps that for the
    /// next start. Call it on the context. False when it cannot, also
    /// without such a radio.
    /// </summary>
    /// <param name="kind">Which.</param>
    /// <param name="on">On.</param>
    public bool Set(RadioKind kind, bool on)
    {
        if (!Has(kind))
            return false;
        try
        {
            using var stream = _write();
            Send(stream, (byte)kind, off: !on);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Report($"cannot switch the radios: {e.Message}");
            return false;
        }
    }

    /// <summary>One kind of radio, or all with 0. The kernel takes one event per write.</summary>
    static void Send(Stream stream, byte kind, bool off) =>
        stream.Write([0, 0, 0, 0, kind, ChangeAll, off ? (byte)1 : (byte)0, 0]);

    void Post(Action act) => _context.Post(_ =>
    {
        if (!_disposed)
            act();
    }, null);

    void Report(string what) => _context.Post(_ => Diagnostic?.Invoke(this, what), null);

    /// <summary>Stops following. The radios stay as they are.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _ownContext?.Dispose();
    }
}
