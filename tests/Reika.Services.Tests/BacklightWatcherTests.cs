// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using Reika.Services.Power;

namespace Reika.Services.Tests;

/// <summary>The backlight watcher on a folder laid out as sysfs is.</summary>
public sealed class BacklightWatcherTests : IDisposable
{
    readonly string _root = Directory.CreateTempSubdirectory("reika-services-backlight-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    void Light(string name, string type, int level, int max)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        File.WriteAllText(Path.Combine(dir, "type"), type + "\n");
        File.WriteAllText(Path.Combine(dir, "max_brightness"), $"{max}\n");
        File.WriteAllText(Path.Combine(dir, "actual_brightness"), $"{level}\n");
    }

    [Fact]
    public void TheKernelsChoiceIsPicked()
    {
        Light("raw0", "raw", 1, 10);
        Light("platform0", "platform", 1, 10);
        Assert.Equal("platform0", BacklightWatcher.Pick(_root));
        Light("firmware0", "firmware", 1, 10);
        Assert.Equal("firmware0", BacklightWatcher.Pick(_root));
    }

    [Fact]
    public void NoneIsNone()
    {
        using var watcher = new BacklightWatcher(root: _root);
        Assert.False(watcher.Start());
        Assert.Null(watcher.Level);
        using var missing = new BacklightWatcher(root: Path.Combine(_root, "missing"));
        Assert.False(missing.Start());
    }

    [Theory]
    [InlineData(0, 255, 0)]
    [InlineData(128, 255, 50)]
    [InlineData(255, 255, 100)]
    [InlineData(300, 255, 100)]
    public void LevelsArePercent(int level, int max, int percent)
    {
        Light("b", "raw", level, max);
        Assert.Equal(percent, BacklightWatcher.Read(_root, "b"));
    }

    [Fact]
    public void AnUnreadableLevelIsNull()
    {
        Light("b", "raw", 5, 0);
        Assert.Null(BacklightWatcher.Read(_root, "b"));
    }

    [Fact]
    public async Task AChangeIsHeard()
    {
        Light("amdgpu_bl1", "raw", 100, 200);
        using var watcher = new BacklightWatcher(root: _root);
        var changes = 0;
        watcher.Changed += (_, _) => Interlocked.Increment(ref changes);
        Assert.True(watcher.Start());
        Assert.Equal(("amdgpu_bl1", 50), (watcher.Device, watcher.Level));
        // Written as a program writes: emptied first, then the new level.
        // The empty moment must not read as no backlight.
        await File.WriteAllTextAsync(Path.Combine(_root, "amdgpu_bl1", "actual_brightness"), "150\n", TestContext.Current.CancellationToken);
        var waited = Stopwatch.StartNew();
        // The level is set just before the event is raised, on the watcher's thread: wait for both.
        while ((watcher.Level != 75 || Volatile.Read(ref changes) == 0) && waited.Elapsed < TimeSpan.FromSeconds(5))
        {
            Assert.NotNull(watcher.Level);
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
        Assert.Equal(75, watcher.Level);
        Assert.True(Volatile.Read(ref changes) >= 1);

        // A level that cannot be read for a moment keeps the last one.
        await File.WriteAllTextAsync(Path.Combine(_root, "amdgpu_bl1", "actual_brightness"), "", TestContext.Current.CancellationToken);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.Equal(75, watcher.Level);
    }
}
