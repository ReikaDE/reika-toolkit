// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Config;

/// <summary>
/// Change notification for every layer of a component. It watches the
/// closest existing folder of each file too, so files created later or
/// replaced by a rename (as editors and <see cref="ConfigFiles.WriteAtomic"/>
/// save) are seen. Bursts of events are reported once, after they settle.
/// Reports may be spurious: load again and compare before acting.
/// </summary>
public sealed class ConfigWatcher : IDisposable
{
    readonly IReadOnlyList<string> _paths;
    readonly TimeSpan _settle;
    readonly Timer _timer;
    readonly Lock _lock = new();
    readonly List<FileSystemWatcher> _watchers = [];
    bool _disposed;

    /// <summary>Starts watching.</summary>
    /// <param name="layers">The files to watch.</param>
    /// <param name="settle">How long events must stop before <see cref="Changed"/> (100 ms when null).</param>
    public ConfigWatcher(ConfigLayers layers, TimeSpan? settle = null)
    {
        ArgumentNullException.ThrowIfNull(layers);
        _paths = [.. layers.Paths.Select(Path.GetFullPath)];
        _settle = settle ?? TimeSpan.FromMilliseconds(100);
        _timer = new Timer(_ => Fire());
        Arm();
    }

    /// <summary>A layer may have changed. Raised on a thread-pool thread: move to the UI thread before touching controls.</summary>
    public event EventHandler? Changed;

    void Arm()
    {
        lock (_lock)
        {
            if (_disposed)
                return;
            foreach (var w in _watchers)
                w.Dispose();
            _watchers.Clear();
            foreach (var dir in _paths.Select(ClosestDirectory).OfType<string>().Distinct())
            {
                var watcher = new FileSystemWatcher(dir)
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    IncludeSubdirectories = false,
                };
                watcher.Changed += OnEvent;
                watcher.Created += OnEvent;
                watcher.Deleted += OnEvent;
                watcher.Renamed += OnEvent;
                watcher.Error += (_, _) => Schedule();
                watcher.EnableRaisingEvents = true;
                _watchers.Add(watcher);
            }
        }
    }

    static string? ClosestDirectory(string file)
    {
        var dir = Path.GetDirectoryName(file);
        while (dir is not null && !Directory.Exists(dir))
            dir = Path.GetDirectoryName(dir);
        return dir;
    }

    void OnEvent(object sender, FileSystemEventArgs e)
    {
        if (Concerns(e.FullPath) || (e is RenamedEventArgs r && Concerns(r.OldFullPath)))
            Schedule();
    }

    // The file itself, or a folder on the way to it.
    bool Concerns(string path) =>
        _paths.Any(p => p == path || p.StartsWith(path + Path.DirectorySeparatorChar, StringComparison.Ordinal));

    void Schedule()
    {
        lock (_lock)
        {
            if (!_disposed)
                _timer.Change(_settle, Timeout.InfiniteTimeSpan);
        }
    }

    void Fire()
    {
        // Folders created since are watched from now on.
        Arm();
        lock (_lock)
        {
            if (_disposed)
                return;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Stops watching.</summary>
    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
                return;
            _disposed = true;
            foreach (var w in _watchers)
                w.Dispose();
            _watchers.Clear();
            _timer.Dispose();
        }
    }
}
