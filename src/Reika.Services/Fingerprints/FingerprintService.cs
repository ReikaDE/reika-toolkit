// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Threading.Channels;
using Tmds.DBus.Protocol;

namespace Reika.Services.Fingerprints;

/// <summary>
/// Your fingerprints through fprintd on the system bus: which fingers the
/// reader knows, adding one, and deleting one. Adding and deleting ask for
/// your password, with the polkit agent. <b>fprintd announces no changes:</b>
/// ask with <see cref="ReadAsync"/>. Checking a finger is PAM's work, not
/// this class's. Events are raised on the context given to the constructor.
/// Which finger it is, is never in <see cref="Diagnostic"/>.
/// </summary>
public sealed class FingerprintService : IAsyncDisposable
{
    const string Name = "net.reactivated.Fprint", ManagerPath = "/net/reactivated/Fprint/Manager";
    const string ManagerInterface = "net.reactivated.Fprint.Manager", DeviceInterface = "net.reactivated.Fprint.Device";
    const string Errors = "net.reactivated.Fprint.Error.";

    // In the enum's order.
    static readonly string[] s_fingers = ["left-thumb", "left-index-finger", "left-middle-finger", "left-ring-finger", "left-little-finger",
        "right-thumb", "right-index-finger", "right-middle-finger", "right-ring-finger", "right-little-finger"];

    readonly string? _address;
    readonly SynchronizationContext _context;
    readonly SerialContext? _ownContext;
    readonly TimeSpan _callTimeout;
    readonly SemaphoreSlim _using = new(1);
    DBusConnection? _connection;
    volatile bool _disposed;

    /// <summary>A service; it starts with <see cref="StartAsync"/>.</summary>
    /// <param name="busAddress">The system bus; null for the machine's.</param>
    /// <param name="context">Where events are raised: the UI thread's context. Without one, a thread of its own.</param>
    /// <param name="callTimeout">How long a call may take that needs no password; 5 s by default.</param>
    public FingerprintService(string? busAddress = null, SynchronizationContext? context = null, TimeSpan? callTimeout = null)
    {
        _address = busAddress;
        _callTimeout = callTimeout ?? TimeSpan.FromSeconds(5);
        if (context is null)
        {
            _ownContext = new SerialContext("fingerprint service", e => Report($"unexpected failure: {e}"));
            context = _ownContext;
        }
        _context = context;
    }

    /// <summary>The reader and your fingers as last read; read on the context.</summary>
    public FingerprintState State { get; private set; } = FingerprintState.None;

    /// <summary>Something changed.</summary>
    public event EventHandler? Changed;

    /// <summary>What happened, in English, for logs.</summary>
    public event EventHandler<string>? Diagnostic;

    /// <summary>Connects and reads. False when the bus cannot be reached; no reader is a state.</summary>
    public async Task<bool> StartAsync()
    {
        var connection = new DBusConnection(_address ?? DBusAddress.System ?? SystemCalls.DefaultAddress);
        var connected = await Calls.Run(async () => await connection.ConnectAsync(), _callTimeout).ConfigureAwait(false);
        if (!connected.Ok)
        {
            Report($"cannot reach the system bus: {connected.Problem}");
            connection.Dispose();
            return false;
        }
        _connection = connection;
        await ReadAsync().ConfigureAwait(false);
        return true;
    }

    /// <summary>Asks for the reader and your fingers again.</summary>
    public async Task ReadAsync()
    {
        if (_connection is not { } connection || _disposed)
            return;
        var state = FingerprintState.None;
        if (await FindAsync(connection).ConfigureAwait(false) is { } device)
        {
            var properties = await SystemCalls.ReadAllAsync(connection, Name, device, DeviceInterface, _callTimeout).ConfigureAwait(false);
            var swipe = properties.Ok && properties.Value!.TryGetValue("scan-type", out var type) && type.Type == VariantValueType.String && type.GetString() == "swipe";
            var fingers = await Calls.Run(async () =>
            {
                try
                {
                    return await connection.CallMethodAsync(
                        SystemCalls.Prepare(connection, Name, device, DeviceInterface, "ListEnrolledFingers", "s", static (ref MessageWriter w) => w.WriteString("")),
                        static (Message m, object? _) => m.GetBodyReader().ReadArrayOfString(), null).ConfigureAwait(false);
                }
                catch (DBusErrorReplyException e) when (e.ErrorName == Errors + "NoEnrolledPrints")
                {
                    return [];
                }
            }, _callTimeout).ConfigureAwait(false);
            if (!fingers.Ok)
            {
                // Not "none": a finger could be offered that is there already.
                Report($"cannot list the fingers: {fingers.Problem}");
                return;
            }
            state = new FingerprintState(true, swipe, [.. fingers.Value!.Select(f => Array.IndexOf(s_fingers, f)).Where(i => i >= 0).Distinct().Order().Select(i => (Finger)i)]);
        }
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _context.Post(_ =>
        {
            try
            {
                if (!_disposed && !state.Equals(State))
                {
                    State = state;
                    Changed?.Invoke(this, EventArgs.Empty);
                }
            }
            finally
            {
                done.SetResult();
            }
        }, null);
        if (!_disposed)
            await done.Task.WaitAsync(_callTimeout).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>The reader's object; null without one.</summary>
    async Task<string?> FindAsync(DBusConnection connection)
    {
        var found = await Calls.Run(() => connection.CallMethodAsync(
            SystemCalls.Prepare(connection, Name, ManagerPath, ManagerInterface, "GetDefaultDevice"),
            static (Message m, object? _) => m.GetBodyReader().ReadObjectPathAsString(), null), _callTimeout).ConfigureAwait(false);
        if (found.Ok)
            return found.Value;
        Report($"no fingerprint reader: {found.Problem}");
        return null;
    }

    /// <summary>
    /// Has the reader learn a finger. First the user is asked for their
    /// password; then each touch is told to <paramref name="progress"/>, on
    /// the context. Canceling keeps nothing.
    /// </summary>
    public Task<FingerprintResult> EnrollAsync(Finger finger, Action<EnrollProgress> progress, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(progress);
        return UseAsync((connection, device) => EnrollAsync(connection, device, finger, progress, cancel), cancel);
    }

    /// <summary>Deletes a finger, after asking the user for their password.</summary>
    public Task<FingerprintResult> DeleteAsync(Finger finger) => UseAsync(async (connection, device) =>
    {
        await connection.CallMethodAsync(SystemCalls.Prepare(connection, Name, device, DeviceInterface, "DeleteEnrolledFinger", "s",
            (ref MessageWriter w) => w.WriteString(s_fingers[(int)finger]))).WaitAsync(SystemCalls.Typing).ConfigureAwait(false);
        return FingerprintResult.Done;
    }, CancellationToken.None);

    async Task<FingerprintResult> EnrollAsync(DBusConnection connection, string device, Finger finger, Action<EnrollProgress> progress, CancellationToken cancel)
    {
        var heard = Channel.CreateUnbounded<string>();
        using var watching = await connection.AddMatchAsync(
            new MatchRule { Type = MessageType.Signal, Sender = Name, Path = device, Interface = DeviceInterface, Member = "EnrollStatus" },
            static (Message m, object? _) => m.GetBodyReader().ReadString(),
            n =>
            {
                if (n.HasValue)
                    heard.Writer.TryWrite(n.Value);
                else
                    heard.Writer.TryComplete();
            },
            emitOnCapturedContext: false, ObserverFlags.EmitOnConnectionClosed, null).ConfigureAwait(false);
        // Known only while the reader is claimed.
        var properties = await SystemCalls.ReadAllAsync(connection, Name, device, DeviceInterface, _callTimeout).ConfigureAwait(false);
        var needed = properties.Ok && properties.Value!.TryGetValue("num-enroll-stages", out var stages) && stages.Type == VariantValueType.Int32 ? Math.Max(0, stages.GetInt32()) : 0;
        // Not canceled halfway: whether it started decides what has to be stopped.
        await connection.CallMethodAsync(SystemCalls.Prepare(connection, Name, device, DeviceInterface, "EnrollStart", "s",
            (ref MessageWriter w) => w.WriteString(s_fingers[(int)finger]))).WaitAsync(SystemCalls.Typing).ConfigureAwait(false);
        var passed = 0;
        var running = true;
        void Tell(EnrollStep step)
        {
            var now = new EnrollProgress(step, passed, needed);
            _context.Post(_ =>
            {
                if (!_disposed)
                    progress(now);
            }, null);
        }
        try
        {
            Tell(EnrollStep.Ready);
            await foreach (var status in heard.Reader.ReadAllAsync(cancel).ConfigureAwait(false))
            {
                switch (status)
                {
                    case "enroll-stage-passed":
                        passed++;
                        Tell(EnrollStep.Passed);
                        break;
                    case "enroll-completed":
                        return FingerprintResult.Done;
                    case "enroll-duplicate":
                        return FingerprintResult.Duplicate;
                    case "enroll-data-full":
                        return FingerprintResult.Full;
                    case "enroll-disconnected":
                        running = false;
                        return FingerprintResult.NoReader;
                    case "enroll-swipe-too-short" or "enroll-too-fast":
                        Tell(EnrollStep.TooShort);
                        break;
                    case "enroll-finger-not-centered":
                        Tell(EnrollStep.NotCentered);
                        break;
                    case "enroll-remove-and-retry":
                        Tell(EnrollStep.Lift);
                        break;
                    case "enroll-retry-scan":
                        Tell(EnrollStep.Again);
                        break;
                    default:
                        Report($"adding a finger: {status}");
                        return FingerprintResult.Failed;
                }
            }
            running = false;
            return FingerprintResult.NoReader;
        }
        finally
        {
            if (running)
            {
                var stopped = await Calls.Run(() => connection.CallMethodAsync(SystemCalls.Prepare(connection, Name, device, DeviceInterface, "EnrollStop")), _callTimeout).ConfigureAwait(false);
                if (!stopped.Ok)
                    Report($"cannot stop adding a finger: {stopped.Problem}");
            }
        }
    }

    /// <summary>Claims the reader for some work, and gives it back.</summary>
    async Task<FingerprintResult> UseAsync(Func<DBusConnection, string, Task<FingerprintResult>> work, CancellationToken cancel)
    {
        if (_connection is not { } connection || _disposed)
            return FingerprintResult.NoReader;
        if (!await _using.WaitAsync(0, CancellationToken.None).ConfigureAwait(false))
            return FingerprintResult.InUse;
        try
        {
            FingerprintResult result;
            var claimed = "";
            try
            {
                if (cancel.IsCancellationRequested)
                    return FingerprintResult.Canceled;
                if (await FindAsync(connection).ConfigureAwait(false) is not { } device)
                    return FingerprintResult.NoReader;
                await connection.CallMethodAsync(SystemCalls.Prepare(connection, Name, device, DeviceInterface, "Claim", "s",
                    static (ref MessageWriter w) => w.WriteString(""))).WaitAsync(SystemCalls.Typing).ConfigureAwait(false);
                claimed = device;
                result = await work(connection, device).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                result = FingerprintResult.Canceled;
            }
            catch (DBusErrorReplyException e)
            {
                Report($"the fingerprint reader: {e.ErrorName}");
                result = SystemCalls.IsNotAllowed(e.ErrorName) ? FingerprintResult.NotAllowed : e.ErrorName switch
                {
                    Errors + "AlreadyInUse" => FingerprintResult.InUse,
                    Errors + "FingerAlreadyEnrolled" => FingerprintResult.Duplicate,
                    Errors + "NoSuchDevice" => FingerprintResult.NoReader,
                    _ => FingerprintResult.Failed,
                };
            }
            catch (Exception e)
            {
                Report($"the fingerprint reader: {e.GetType().Name}: {e.Message}");
                result = FingerprintResult.Failed;
            }
            if (claimed.Length > 0 && !_disposed)
            {
                var released = await Calls.Run(() => connection.CallMethodAsync(SystemCalls.Prepare(connection, Name, claimed, DeviceInterface, "Release")), _callTimeout).ConfigureAwait(false);
                if (!released.Ok)
                    Report($"cannot give the reader back: {released.Problem}");
            }
            await ReadAsync().ConfigureAwait(false);
            return result;
        }
        finally
        {
            _using.Release();
        }
    }

    void Report(string what) => _context.Post(_ => Diagnostic?.Invoke(this, what), null);

    /// <summary>Disconnects from the bus, which gives the reader back and ends adding a finger.</summary>
    public ValueTask DisposeAsync()
    {
        if (_disposed)
            return default;
        _disposed = true;
        _connection?.Dispose();
        _ownContext?.Dispose();
        return default;
    }
}
