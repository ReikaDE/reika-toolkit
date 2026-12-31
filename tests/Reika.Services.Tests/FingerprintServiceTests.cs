// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using System.Diagnostics;
using Reika.Services.Fingerprints;
using Tmds.DBus.Protocol;

namespace Reika.Services.Tests;

/// <summary>The fingerprints against a stand-in for fprintd on a private bus. Never the machine's reader.</summary>
public sealed class FingerprintServiceTests : IAsyncLifetime
{
    readonly ConcurrentQueue<string> _said = [];
    readonly ConcurrentQueue<EnrollProgress> _progress = [];
    PrivateBus? _bus;
    DBusConnection? _connection;
    FingerprintStandIn _standIn = null!;
    FingerprintService _service = null!;

    static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        Assert.SkipWhen(PrivateBus.Daemon is null, "No dbus-daemon.");
        _bus = await PrivateBus.StartAsync();
        _connection = new DBusConnection(_bus.Address);
        await _connection.ConnectAsync();
        _standIn = new FingerprintStandIn(_connection);
        _connection.AddMethodHandler(_standIn);
        _service = new FingerprintService(_bus.Address);
        _service.Diagnostic += (_, what) => _said.Enqueue(what);
    }

    public async ValueTask DisposeAsync()
    {
        if (_service is not null)
            await _service.DisposeAsync();
        _connection?.Dispose();
        if (_bus is not null)
            await _bus.DisposeAsync();
        Assert.DoesNotContain(_said, s => s.Contains("finger-", StringComparison.Ordinal) || s.Contains("index", StringComparison.Ordinal));
    }

    async Task StartAsync()
    {
        await _connection!.RequestNameAsync(FingerprintStandIn.Name);
        Assert.True(await _service.StartAsync());
    }

    Task<FingerprintResult> EnrollAsync(Finger finger, CancellationToken cancel = default) => _service.EnrollAsync(finger, _progress.Enqueue, cancel);

    async Task UntilAsync(Func<bool> condition)
    {
        var waited = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(10), $"{string.Join('\n', _said)}\n{string.Join('\n', _progress)}");
            await Task.Delay(10, Token);
        }
    }

    [Fact]
    public async Task AFingerIsLearnedAndDeleted()
    {
        _standIn.Statuses = ["enroll-stage-passed", "enroll-retry-scan", "enroll-swipe-too-short", "enroll-finger-not-centered", "enroll-remove-and-retry", "enroll-stage-passed", "enroll-completed"];
        await StartAsync();
        Assert.Equal(new FingerprintState(true, false, []), _service.State);
        Assert.Equal(FingerprintResult.Done, await EnrollAsync(Finger.RightIndex, Token));
        Assert.Equal([Finger.RightIndex], _service.State.Fingers);
        await UntilAsync(() => _progress.Count == 7);
        Assert.Equal([EnrollStep.Ready, EnrollStep.Passed, EnrollStep.Again, EnrollStep.TooShort, EnrollStep.NotCentered, EnrollStep.Lift, EnrollStep.Passed], _progress.Select(p => p.Step));
        Assert.Equal(new EnrollProgress(EnrollStep.Passed, 2, 3), _progress.Last());
        Assert.False(_standIn.Claimed || _standIn.Running, "given back");

        Assert.Equal(FingerprintResult.Done, await EnrollAsync(Finger.LeftThumb, Token));
        Assert.Equal([Finger.LeftThumb, Finger.RightIndex], _service.State.Fingers);
        Assert.Equal(FingerprintResult.Done, await _service.DeleteAsync(Finger.RightIndex));
        Assert.Equal([Finger.LeftThumb], _service.State.Fingers);
        Assert.False(_standIn.Claimed);
    }

    [Theory]
    [InlineData("enroll-duplicate", FingerprintResult.Duplicate)]
    [InlineData("enroll-data-full", FingerprintResult.Full)]
    [InlineData("enroll-failed", FingerprintResult.Failed)]
    [InlineData("enroll-unknown-error", FingerprintResult.Failed)]
    [InlineData("enroll-disconnected", FingerprintResult.NoReader)]
    public async Task ItCanEndOtherwise(string status, FingerprintResult result)
    {
        _standIn.Statuses = ["enroll-stage-passed", status];
        await StartAsync();
        Assert.Equal(result, await EnrollAsync(Finger.RightIndex, Token));
        Assert.Empty(_service.State.Fingers);
        Assert.Equal(status != "enroll-disconnected", _standIn.Stopped);
        Assert.False(_standIn.Claimed);
    }

    [Fact]
    public async Task CancelingGivesTheReaderBack()
    {
        _standIn.Statuses = ["enroll-stage-passed"];
        await StartAsync();
        using var cancel = new CancellationTokenSource();
        var enrolling = EnrollAsync(Finger.RightIndex, cancel.Token);
        await UntilAsync(() => _progress.Count == 2);
        Assert.Equal(FingerprintResult.InUse, await EnrollAsync(Finger.LeftIndex, Token));
        cancel.Cancel();
        Assert.Equal(FingerprintResult.Canceled, await enrolling);
        Assert.True(_standIn.Stopped);
        Assert.False(_standIn.Claimed);
        Assert.Empty(_service.State.Fingers);
        Assert.Equal(FingerprintResult.Canceled, await EnrollAsync(Finger.RightIndex, cancel.Token));
    }

    [Theory]
    [InlineData("Claim", "net.reactivated.Fprint.Error.PermissionDenied", FingerprintResult.NotAllowed)]
    [InlineData("Claim", "net.reactivated.Fprint.Error.AlreadyInUse", FingerprintResult.InUse)]
    [InlineData("EnrollStart", "net.reactivated.Fprint.Error.PermissionDenied", FingerprintResult.NotAllowed)]
    [InlineData("EnrollStart", "net.reactivated.Fprint.Error.Internal", FingerprintResult.Failed)]
    public async Task ARefusalIsAResult(string member, string error, FingerprintResult result)
    {
        _standIn.Refuse = (member, error);
        await StartAsync();
        Assert.Equal(result, await EnrollAsync(Finger.RightIndex, Token));
        Assert.Empty(_progress);
        Assert.False(_standIn.Claimed);
        Assert.False(_standIn.Stopped, "it did not start");
    }

    [Fact]
    public async Task WithoutAReaderThereIsNone()
    {
        Assert.True(await _service.StartAsync());
        Assert.Equal(FingerprintState.None, _service.State);
        Assert.Equal(FingerprintResult.NoReader, await EnrollAsync(Finger.RightIndex, Token));
        await _connection!.RequestNameAsync(FingerprintStandIn.Name);
        _standIn.Refuse = ("GetDefaultDevice", "net.reactivated.Fprint.Error.NoSuchDevice");
        await _service.ReadAsync();
        Assert.False(_service.State.HasReader);
        _standIn.Refuse = null;
        await _service.ReadAsync();
        Assert.True(_service.State.HasReader);
    }
}

/// <summary>fprintd with one reader, as far as the service needs it.</summary>
sealed class FingerprintStandIn(DBusConnection connection) : IPathMethodHandler
{
    public const string Name = "net.reactivated.Fprint";
    const string Device = "/net/reactivated/Fprint/Device/0", DeviceInterface = "net.reactivated.Fprint.Device";

    readonly List<string> _fingers = [];

    /// <summary>What the reader says while it learns.</summary>
    public string[] Statuses { get; set; } = ["enroll-completed"];

    public (string Member, string Error)? Refuse { get; set; }

    public bool Claimed { get; private set; }

    public bool Running { get; private set; }

    public bool Stopped { get; private set; }

    public string Path => "/net/reactivated/Fprint";

    public bool HandlesChildPaths => true;

    public ValueTask HandleMethodAsync(MethodContext context)
    {
        var member = context.Request.MemberAsString ?? "";
        var reader = context.Request.GetBodyReader();
        if (Refuse is { } refuse && refuse.Member == member)
        {
            context.ReplyError(refuse.Error, "refused");
            return default;
        }
        switch (member)
        {
            case "GetDefaultDevice":
                using (var writer = context.CreateReplyWriter("o"))
                {
                    writer.WriteObjectPath(Device);
                    context.Reply(writer.CreateMessage());
                }
                break;
            case "GetAll":
                using (var writer = context.CreateReplyWriter("a{sv}"))
                {
                    writer.WriteDictionary(new Dictionary<string, VariantValue> { ["name"] = "A reader", ["scan-type"] = "press", ["num-enroll-stages"] = Claimed ? 3 : -1 });
                    context.Reply(writer.CreateMessage());
                }
                break;
            case "ListEnrolledFingers" when _fingers.Count == 0:
                context.ReplyError("net.reactivated.Fprint.Error.NoEnrolledPrints", "none");
                break;
            case "ListEnrolledFingers":
                using (var writer = context.CreateReplyWriter("as"))
                {
                    writer.WriteArray(_fingers.ToArray());
                    context.Reply(writer.CreateMessage());
                }
                break;
            case "Claim" when !Claimed:
                Claimed = true;
                Done(context);
                break;
            case "Release" when Claimed && !Running:
                Claimed = false;
                Done(context);
                break;
            case "EnrollStart" when Claimed && !Running:
                var finger = reader.ReadString();
                Running = true;
                Done(context);
                foreach (var status in Statuses)
                    Say(status, status is not ("enroll-stage-passed" or "enroll-retry-scan"));
                if (Statuses[^1] == "enroll-completed")
                    _fingers.Add(finger);
                if (Statuses[^1] == "enroll-disconnected")
                    Running = false;
                break;
            case "EnrollStop" when Running:
                Running = false;
                Stopped = true;
                Done(context);
                break;
            case "DeleteEnrolledFinger" when Claimed:
                _fingers.Remove(reader.ReadString());
                Done(context);
                break;
            default:
                context.ReplyError("net.reactivated.Fprint.Error.Internal", member);
                break;
        }
        return default;
    }

    void Say(string status, bool done)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteSignalHeader(null, Device, DeviceInterface, "EnrollStatus", "sb");
        writer.WriteString(status);
        writer.WriteBool(done);
        connection.TrySendMessage(writer.CreateMessage());
    }

    static void Done(MethodContext context)
    {
        using var writer = context.CreateReplyWriter(null);
        context.Reply(writer.CreateMessage());
    }
}
