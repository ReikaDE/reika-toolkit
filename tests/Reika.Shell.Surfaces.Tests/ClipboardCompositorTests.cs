// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Text;
using NWayland;
using NWayland.Protocols.ExtDataControlV1;
using NWayland.Protocols.Wayland;
using Reika.UI.Tests;

namespace Reika.Shell.Surfaces.Tests;

/// <summary>
/// The history under <c>reika-comp</c> headless, with programs that copy and
/// paste: connections of the test's own, never the user's clipboard.
/// </summary>
public sealed class ClipboardCompositorTests
{
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);
    const string Plain = "text/plain;charset=utf-8";

    /// <summary>What waits for a connection must not go on on its thread, which <c>Dispose</c> waits for.</summary>
    const TaskCreationOptions OnAnotherThread = TaskCreationOptions.RunContinuationsAsynchronously;

    static async Task<HeadlessCompositor> StartAsync(string groups = "\"clipboard\"", string? script = null)
    {
        var program = HeadlessCompositor.Program;
        Assert.SkipWhen(program is null, "No reika-comp: set REIKA_COMP, or build the reika-comp checkout beside this one.");
        var self = new FileInfo(Environment.ProcessPath!);
        var path = self.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? self.FullName;
        return await HeadlessCompositor.StartAsync(program!, script: script, settings: $"""
            version = 1

            [privileged]
            "{path}" = [{groups}]
            """);
    }

    [Fact]
    public async Task WhatIsCopiedIsKeptAndTheLatestIsFirst()
    {
        using var comp = await StartAsync();
        using var history = new History(comp);
        using var program = new Program(comp);
        program.Copy((Plain, "one"), ("text/html", "<b>one</b>"));
        await history.Until(e => e is ["one"]);
        program.Copy((Plain, "two"));
        await history.Until(e => e is ["two", "one"]);
        program.Copy(("image/png", "not really a picture"));
        await history.Until(e => e is ["image/png", "two", "one"]);
        program.Copy((Plain, "one"), ("text/html", "<b>one</b>"));
        await history.Until(e => e is ["one", "image/png", "two"]);
    }

    [Fact]
    public async Task WhatWasThereBeforeIsKept()
    {
        using var comp = await StartAsync();
        using var program = new Program(comp);
        program.Copy((Plain, "before"));
        await program.Pastes(Plain, "before");
        using var history = new History(comp);
        await history.Until(e => e is ["before"]);
    }

    [Fact]
    public async Task AnEntryCanBePutOnTheClipboard()
    {
        using var comp = await StartAsync();
        using var history = new History(comp);
        using var program = new Program(comp);
        program.Copy((Plain, "one"), ("text/html", "<b>one</b>"));
        await history.Until(e => e is ["one"]);
        program.Copy((Plain, "two"));
        await history.Until(e => e is ["two", "one"]);

        history.Watcher.Choose(history.Last.Entries[1].Id);
        await history.Until(e => e is ["one", "two"]);
        await program.Pastes(Plain, "one");
        await program.Pastes("text/html", "<b>one</b>");
        // An older name for the same.
        await program.Pastes("UTF8_STRING", "one");

        // And the next copy takes its place.
        program.Copy((Plain, "three"));
        await history.Until(e => e is ["three", "one", "two"]);
        await program.Pastes(Plain, "three");
    }

    [Fact]
    public async Task WhatWasCopiedStaysAfterItsProgramCloses()
    {
        using var comp = await StartAsync();
        using var history = new History(comp);
        using var other = new Program(comp);
        var picture = new byte[3 << 20];
        Random.Shared.NextBytes(picture);
        using (var program = new Program(comp))
        {
            program.Copy(("image/png", picture));
            await history.Until(e => e is ["image/png"]);
        }
        await other.Pastes("image/png", picture);
        // Its own offer is no new copy.
        Assert.Single(history.Last.Entries);
    }

    [Fact]
    public async Task ASecretIsNeitherKeptNorOfferedAgain()
    {
        using var comp = await StartAsync();
        using var history = new History(comp);
        using var other = new Program(comp);
        using (var program = new Program(comp))
        {
            program.Copy((Plain, "open"));
            await history.Until(e => e is ["open"]);
            program.Copy((Plain, "hidden"), ("x-kde-passwordManagerHint", "secret"));
            await other.Pastes(Plain, "hidden");
        }
        await other.IsEmpty();
        await Task.Delay(500, TestContext.Current.CancellationToken);
        await other.IsEmpty();
        Assert.Equal(["open"], history.Names);
    }

    [Fact]
    public async Task RemovedAndClearedEntriesAreGoneFromTheClipboardToo()
    {
        using var comp = await StartAsync();
        using var history = new History(comp);
        using var program = new Program(comp);
        program.Copy((Plain, "one"));
        await history.Until(e => e is ["one"]);
        program.Copy((Plain, "two"));
        await history.Until(e => e is ["two", "one"]);

        history.Watcher.Choose(history.Last.Entries[1].Id);
        await program.Pastes(Plain, "one");
        history.Watcher.Remove(history.Last.Entries.Single(e => e.Text == "one").Id);
        await history.Until(e => e is ["two"]);
        await program.IsEmpty();

        history.Watcher.Choose(history.Last.Entries[0].Id);
        await program.Pastes(Plain, "two");
        history.Watcher.Clear();
        await history.Until(e => e is []);
        await program.IsEmpty();
    }

    [Fact]
    public async Task ARemovedEntryDoesNotComeBackWhenItsProgramCloses()
    {
        using var comp = await StartAsync();
        using var history = new History(comp);
        using var other = new Program(comp);
        using (var program = new Program(comp))
        {
            program.Copy((Plain, "one"));
            await history.Until(e => e is ["one"]);
            history.Watcher.Clear();
            await history.Until(e => e is []);
            // The program's own is left alone.
            await other.Pastes(Plain, "one");
        }
        await other.IsEmpty();
        await Task.Delay(500, TestContext.Current.CancellationToken);
        await other.IsEmpty();
    }

    [Fact]
    public async Task SwitchedOffNothingIsKept()
    {
        using var comp = await StartAsync();
        using var history = new History(comp);
        using var program = new Program(comp);
        program.Copy((Plain, "one"));
        await history.Until(e => e is ["one"]);
        history.Watcher.SetEnabled(false);
        await history.Until(e => e is []);
        Assert.False(history.Last.Enabled);
        program.Copy((Plain, "two"));
        await program.Pastes(Plain, "two");
        // The history hears of it on a connection of its own.
        await Task.Delay(500, TestContext.Current.CancellationToken);
        history.Watcher.SetEnabled(true);
        // It is on once it says so: what is copied before is not kept.
        await history.Until(_ => history.Last.Enabled);
        program.Copy((Plain, "three"));
        await history.Until(e => e is ["three"]);
    }

    [Fact]
    public async Task AHangingProgramDoesNotStopTheHistory()
    {
        using var comp = await StartAsync();
        using var history = new History(comp);
        using var program = new Program(comp) { Hangs = true };
        program.Copy((Plain, "never sent"));
        await program.WasAsked();
        program.Hangs = false;
        program.Copy((Plain, "sent"));
        await history.Until(e => e is ["sent"]);
    }

    [Fact]
    public async Task TooLongATextIsLeftOut()
    {
        using var comp = await StartAsync();
        using var history = new History(comp);
        using var program = new Program(comp);
        program.Copy((Plain, new string('a', ClipboardTypes.LongestText + 1)));
        await program.WasAsked();
        program.Copy((Plain, new string('b', ClipboardTypes.LongestText)));
        await history.Until(e => e is [['b', ..]]);
    }

    [Fact]
    public async Task WithoutTheGroupThereIsNoClipboard()
    {
        using var comp = await StartAsync(groups: "\"windows\"");
        using var history = new History(comp);
        await history.Until(_ => true);
        Assert.False(history.Last.Available);
    }

    [Fact]
    public async Task TheKeyAsksForTheHistory()
    {
        using var comp = await StartAsync(groups: "\"windows\", \"clipboard\"", script: """
            wait 2500
            key super down
            key 47
            key super up
            wait 60000
            """);
        using var watcher = WindowWatcher.Connect(comp.SocketPath);
        var asked = new TaskCompletionSource<string>(OnAnotherThread);
        watcher.Clipboard += output => asked.TrySetResult(output);
        watcher.Start();
        Assert.Equal("HEADLESS-1", await asked.Task.WaitAsync(Patience, TestContext.Current.CancellationToken));
    }

    static async Task Eventually(Func<Task<bool>> what, Func<string> now)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (!await what())
        {
            Assert.True(DateTime.UtcNow < deadline, $"Not in time; now: {now()}");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    sealed class History : IDisposable
    {
        volatile ClipboardWatcher.Snapshot? _last;

        public History(HeadlessCompositor comp)
        {
            Watcher = ClipboardWatcher.Connect(comp.SocketPath);
            Watcher.Changed += s => _last = s;
            Watcher.Start();
        }

        public ClipboardWatcher Watcher { get; }

        public ClipboardWatcher.Snapshot Last => _last!;

        /// <summary>The texts, and the pictures' types.</summary>
        public string[] Names => [.. (_last?.Entries ?? []).Select(e => e.PictureType ?? e.Text)];

        public Task Until(Func<string[], bool> match)
            => Eventually(() => Task.FromResult(_last is not null && match(Names)), () => string.Join(", ", Names.Select(n => n[..Math.Min(20, n.Length)])));

        public void Dispose() => Watcher.Dispose();
    }

    /// <summary>A program that copies and pastes.</summary>
    sealed class Program : WaylandLoop
    {
        readonly SemaphoreSlim _asked = new(0);
        readonly List<int> _held = [];
        WlSeat? _seat;
        ExtDataControlManagerV1? _manager;
        ExtDataControlDeviceV1? _device;
        ExtDataControlOfferV1? _offer;

        public Program(HeadlessCompositor comp) : base(ConnectDisplay(comp.SocketPath), "Test program") => Start();

        /// <summary>Takes requests for what it copied, and sends nothing.</summary>
        public volatile bool Hangs;

        public void Copy(params (string Type, string Text)[] data)
            => Copy([.. data.Select(d => (d.Type, Encoding.UTF8.GetBytes(d.Text)))]);

        public void Copy(params (string Type, byte[] Data)[] data) => WhenReady(() =>
        {
            var source = _manager!.CreateDataSource(new SourceListener(this, data.ToDictionary(d => d.Type, d => d.Data)));
            foreach (var (type, _) in data)
                source.Offer(type);
            _device!.SetSelection(source);
        });

        public async Task WasAsked()
            => Assert.True(await _asked.WaitAsync(Patience, TestContext.Current.CancellationToken));

        public Task Pastes(string type, string text) => Pastes(type, Encoding.UTF8.GetBytes(text));

        public async Task Pastes(string type, byte[] data)
        {
            byte[]? last = null;
            await Eventually(async () => (last = await Paste(type)) is not null && last.AsSpan().SequenceEqual(data),
                () => last is null ? "nothing" : $"{last.Length} bytes");
        }

        public Task IsEmpty() => Eventually(() =>
        {
            var empty = new TaskCompletionSource<bool>(OnAnotherThread);
            WhenReady(() => empty.SetResult(_offer is null));
            return empty.Task;
        }, () => "not empty");

        Task<byte[]?> Paste(string type)
        {
            var pasted = new TaskCompletionSource<byte[]?>(OnAnotherThread);
            WhenReady(() =>
            {
                if (_offer is null)
                {
                    pasted.SetResult(null);
                    return;
                }
                var (read, write) = ClipboardPipe.Open()!.Value;
                _offer.Receive(type, write);
                _ = Native.Close(write);
                _ = Task.Run(() => pasted.SetResult(ClipboardPipe.Read(read, 100 << 20)));
            });
            return pasted.Task;
        }

        readonly List<Action> _before = [];

        void WhenReady(Action work) => Post(() =>
        {
            if (IsReady)
                work();
            else
                _before.Add(work);
        });

        protected override void Global(WlRegistry registry, uint name, string @interface, uint version)
        {
            if (@interface == "wl_seat")
                _seat = WlSeat.Bind(registry, name, 1);
            else if (@interface == "ext_data_control_manager_v1")
                _manager = ExtDataControlManagerV1.Bind(registry, name, 1);
            if (_device is null && _seat is not null && _manager is not null)
                _device = _manager.GetDataDevice(_seat, new DeviceListener(this));
        }

        protected override void GlobalRemove(WlRegistry registry, uint name)
        {
        }

        protected override void Ready()
        {
            foreach (var work in _before)
                work();
        }

        protected override void Release()
        {
            foreach (var fd in _held)
                _ = Native.Close(fd);
            _offer?.Dispose();
            _device?.Dispose();
            _manager?.Dispose();
            _seat?.Dispose();
            _asked.Dispose();
        }

        sealed class OfferListener : ExtDataControlOfferV1.Listener
        {
            protected override void Offer(ExtDataControlOfferV1 eventSender, string mimeType)
            {
            }
        }

        sealed class DeviceListener(Program p) : ExtDataControlDeviceV1.Listener
        {
            protected override void DataOffer(ExtDataControlDeviceV1 eventSender, NewId<ExtDataControlOfferV1, ExtDataControlOfferV1.Listener> id)
                => id.GetAndConsume(new OfferListener());

            protected override void Selection(ExtDataControlDeviceV1 eventSender, ExtDataControlOfferV1? id)
            {
                p._offer?.Destroy();
                p._offer = id;
            }

            protected override void PrimarySelection(ExtDataControlDeviceV1 eventSender, ExtDataControlOfferV1? id) => id?.Destroy();

            protected override void Finished(ExtDataControlDeviceV1 eventSender)
            {
            }
        }

        sealed class SourceListener(Program p, Dictionary<string, byte[]> data) : ExtDataControlSourceV1.Listener
        {
            protected override void Send(ExtDataControlSourceV1 eventSender, string mimeType, WaylandFd fd)
            {
                var pipe = fd.Consume();
                p._asked.Release();
                if (p.Hangs)
                    p._held.Add(pipe);
                else
                    _ = Task.Run(() => ClipboardPipe.Write(pipe, data.GetValueOrDefault(mimeType) ?? []));
            }

            protected override void Cancelled(ExtDataControlSourceV1 eventSender) => eventSender.Destroy();
        }
    }
}
