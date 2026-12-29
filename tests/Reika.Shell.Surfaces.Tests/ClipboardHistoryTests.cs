// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Text;

namespace Reika.Shell.Surfaces.Tests;

public sealed class ClipboardHistoryTests
{
    static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    static ClipboardEntry Text(string text) => ClipboardTypes.Entry(new Dictionary<string, byte[]> { ["text/plain"] = Bytes(text) })!;

    static ClipboardEntry Picture(int size, byte fill = 1)
    {
        var data = new byte[size];
        Array.Fill(data, fill);
        return ClipboardTypes.Entry(new Dictionary<string, byte[]> { ["image/png"] = data })!;
    }

    [Theory]
    [InlineData("text/plain;charset=utf-8", "UTF8_STRING", "text/plain;charset=utf-8", "text/plain")]
    [InlineData("STRING", "STRING")]
    [InlineData("text/plain,text/html", "text/plain", "text/html", "text/rtf", "image/png")]
    [InlineData("text/uri-list,text/plain", "text/plain", "text/uri-list", "application/x-kde-cutselection")]
    [InlineData("image/png", "image/bmp", "image/png", "text/html")]
    [InlineData("", "application/x-color", "text/html")]
    [InlineData("", "text/plain", "x-kde-passwordManagerHint")]
    public void OnlyWhatCanBeKeptIsRead(string read, params string[] offered)
        => Assert.Equal(read, string.Join(',', ClipboardTypes.Choose(offered).Select(t => t.Type)));

    [Fact]
    public void TextIsPastedUnderEachOfItsNames()
    {
        var entry = ClipboardTypes.Entry(new Dictionary<string, byte[]>
        {
            ["UTF8_STRING"] = Bytes("レイカ\0"),
            ["text/html"] = Bytes("<b>レイカ</b>"),
        })!;
        Assert.Equal((ClipboardKind.Text, "レイカ"), (entry.Kind, entry.Text));
        Assert.Contains("text/plain;charset=utf-8", entry.Types);
        Assert.Contains("text/html", entry.Types);
        Assert.Equal(Bytes("レイカ"), entry.Data("text/plain;charset=utf-8"));
        Assert.Equal(Bytes("<b>レイカ</b>"), entry.Data("text/html"));
        Assert.Null(entry.Data("image/png"));
        Assert.True(entry.Picture.IsEmpty);
        // Its text is not in what a log would get.
        Assert.DoesNotContain("レイカ", entry.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void FilesAreTheirPaths()
    {
        var list = Bytes("# from a file manager\r\nfile:///home/a/My%20file.txt\r\nfile:///home/a/%E5%86%99%E7%9C%9F\r\n");
        var entry = ClipboardTypes.Entry(new Dictionary<string, byte[]> { ["text/uri-list"] = list, ["text/plain"] = Bytes("other") })!;
        Assert.Equal((ClipboardKind.Files, "/home/a/My file.txt\n/home/a/写真"), (entry.Kind, entry.Text));
        Assert.Equal(list, entry.Data("text/uri-list"));
    }

    [Fact]
    public void LinksToTheWebAreText()
    {
        var entry = ClipboardTypes.Entry(new Dictionary<string, byte[]> { ["text/uri-list"] = Bytes("https://example.com/\r\n") })!;
        Assert.Equal((ClipboardKind.Text, "https://example.com/"), (entry.Kind, entry.Text));
    }

    [Fact]
    public void NothingIsKeptOfWhatIsEmptyOrDidNotCome()
    {
        Assert.Null(ClipboardTypes.Entry(new Dictionary<string, byte[]>()));
        Assert.Null(ClipboardTypes.Entry(new Dictionary<string, byte[]> { ["text/plain"] = Bytes(" \n") }));
        Assert.Null(ClipboardTypes.Entry(new Dictionary<string, byte[]> { ["text/html"] = Bytes("<b>x</b>") }));
        Assert.Null(ClipboardTypes.Entry(new Dictionary<string, byte[]> { ["image/png"] = [] }));
    }

    [Fact]
    public void TheSameCopiedAgainMovesUpWithItsNumber()
    {
        var history = new ClipboardHistory();
        var first = history.Add(Text("a"));
        history.Add(Text("b"));
        history.Add(Picture(3));
        history.Add(Picture(3, fill: 2));
        Assert.Equal(first.Id, history.Add(Text("a")).Id);
        Assert.Equal(["a", "", "", "b"], history.Entries.Select(e => e.Text));
    }

    [Fact]
    public void TheOldestGoFirst()
    {
        var history = new ClipboardHistory();
        for (var i = 0; i <= ClipboardHistory.Most; i++)
            history.Add(Text($"{i}"));
        Assert.Equal(ClipboardHistory.Most, history.Entries.Count);
        Assert.Equal("1", history.Entries[^1].Text);

        const int Large = 20 << 20;
        for (byte i = 0; i < 6; i++)
            history.Add(Picture(Large, fill: i));
        // Five of them are the most there may be together.
        Assert.Equal(5, history.Entries.Count);
        Assert.Equal(5, history.Entries[0].Picture.Span[0]);
        Assert.Equal(1, history.Entries[^1].Picture.Span[0]);
    }

    [Fact]
    public void TheSizeCountsTheText()
        => Assert.Equal(9, Text("レイカ").Size);

    [Fact]
    public async Task APipeCarriesMoreThanItHolds()
    {
        var data = new byte[3 << 20];
        Random.Shared.NextBytes(data);
        var (read, write) = ClipboardPipe.Open()!.Value;
        var writing = Task.Run(() => ClipboardPipe.Write(write, data), TestContext.Current.CancellationToken);
        Assert.Equal(data, ClipboardPipe.Read(read, data.Length));
        Assert.True(await writing);
    }

    [Fact]
    public async Task APipeStopsAtTheLimit()
    {
        var (read, write) = ClipboardPipe.Open()!.Value;
        var writing = Task.Run(() => ClipboardPipe.Write(write, new byte[1 << 20]), TestContext.Current.CancellationToken);
        Assert.Null(ClipboardPipe.Read(read, 1000));
        // And the writer learns that nobody reads.
        Assert.False(await writing);
    }

    [Fact]
    public async Task AHangingProgramIsGivenUp()
    {
        // The other end stays open, and nothing comes, or is read.
        var (read, heldWrite) = ClipboardPipe.Open()!.Value;
        var (heldRead, write) = ClipboardPipe.Open()!.Value;
        var reading = Task.Run(() => ClipboardPipe.Read(read, 1000), TestContext.Current.CancellationToken);
        var writing = Task.Run(() => ClipboardPipe.Write(write, new byte[1 << 20]), TestContext.Current.CancellationToken);
        var limit = ClipboardPipe.Patience + TimeSpan.FromSeconds(10);
        Assert.Null(await reading.WaitAsync(limit, TestContext.Current.CancellationToken));
        Assert.False(await writing.WaitAsync(limit, TestContext.Current.CancellationToken));
        _ = Native.Close(heldWrite);
        _ = Native.Close(heldRead);
    }
}
