// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Config.Tests;

public sealed class ConfigWatcherTests : IDisposable
{
    readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("reika-config-");

    public void Dispose() => _dir.Delete(recursive: true);

    static async Task<bool> Fires(ConfigWatcher watcher, Action change)
    {
        var fired = new TaskCompletionSource();
        void OnChanged(object? s, EventArgs e) => fired.TrySetResult();
        watcher.Changed += OnChanged;
        try
        {
            change();
            return await Task.WhenAny(fired.Task, Task.Delay(TimeSpan.FromSeconds(5))) == fired.Task;
        }
        finally
        {
            watcher.Changed -= OnChanged;
            // Let the burst settle before the next step.
            await Task.Delay(200);
        }
    }

    [Fact]
    public async Task SeesFilesCreatedReplacedAndWrittenInPlace()
    {
        var path = Path.Combine(_dir.FullName, "reika", "shell", "shell.toml");
        using var watcher = new ConfigWatcher(new([path]), TimeSpan.FromMilliseconds(50));

        // The folders do not exist yet: the closest existing one is watched.
        Assert.True(await Fires(watcher, () => Directory.CreateDirectory(Path.GetDirectoryName(path)!)), "folders created");
        Assert.True(await Fires(watcher, () => ConfigFiles.WriteAtomic(path, "a = 1\n")), "created by a rename");
        Assert.True(await Fires(watcher, () => File.WriteAllText(path, "a = 2\n")), "written in place");
        Assert.True(await Fires(watcher, () => File.Delete(path)), "deleted");
    }

    [Fact]
    public async Task IgnoresOtherFiles()
    {
        var path = Path.Combine(_dir.FullName, "shell.toml");
        using var watcher = new ConfigWatcher(new([path]), TimeSpan.FromMilliseconds(50));
        Assert.False(await Fires(watcher, () => File.WriteAllText(Path.Combine(_dir.FullName, "other.toml"), "")));
    }
}
