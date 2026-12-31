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
