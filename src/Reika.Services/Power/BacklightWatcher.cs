// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Services.Power;

/// <summary>
/// Watches the screen's backlight in sysfs (a laptop's panel; external
/// monitors have none), as the kernel picks it: firmware, then platform,
/// then raw. The kernel tells watchers of <c>actual_brightness</c> when the
/// level changes, from a key, <c>brightnessctl</c>, or logind. Events are
/// raised on the context given to the constructor.
/// </summary>
public sealed class BacklightWatcher : IDisposable
{
    const string Sysfs = "/sys/class/backlight";

    readonly SynchronizationContext? _context;
    readonly string _root;
    FileSystemWatcher? _watcher;
    string? _device;
    bool _disposed;

    /// <summary>A watcher of the backlights in <paramref name="root"/> (sysfs's, unless a test gives another).</summary>
    public BacklightWatcher(SynchronizationContext? context = null, string root = Sysfs)
    {
        _context = context;
        _root = root;
    }

    /// <summary>The backlight's name (<c>amdgpu_bl1</c>), or null without one.</summary>
    public string? Device => _device;

    /// <summary>The level in percent, or null without a backlight.</summary>
    public int? Level { get; private set; }

    /// <summary>The level changed.</summary>
    public event EventHandler? Changed;

    /// <summary>Finds the backlight and watches it; false when there is none.</summary>
    public bool Start()
    {
        if (_disposed || _watcher is not null)
            return _watcher is not null;
        _device = Pick(_root);
        if (_device is null)
            return false;
        Level = Read(_root, _device);
        try
        {
            _watcher = new FileSystemWatcher(Path.Combine(_root, _device), "actual_brightness")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.Attributes,
            };
            _watcher.Changed += (_, _) => Post(Update);
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            _watcher?.Dispose();
            _watcher = null;
            return false;
        }
        return true;
    }

    void Update()
    {
        if (_disposed || _device is null)
            return;
        // A read that fails (a file being written, a moment's error) keeps
        // the last level: the backlight is still there.
        var level = Read(_root, _device);
        if (level is null || level == Level)
            return;
        Level = level;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    void Post(Action work)
    {
        if (_context is null)
            work();
        else
            _context.Post(_ => work(), null);
    }

    /// <summary>The kernel's choice of backlight in <paramref name="root"/>.</summary>
    internal static string? Pick(string root)
    {
        try
        {
            return Directory.EnumerateDirectories(root)
                .Concat(Directory.EnumerateFileSystemEntries(root).Where(e => new FileInfo(e).LinkTarget is not null))
                .Select(Path.GetFileName)
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)
                .Select(name => (Name: name, Rank: ReadText(Path.Combine(root, name, "type")) switch
                {
                    "firmware" => 0,
                    "platform" => 1,
                    "raw" => 2,
                    _ => -1,
                }))
                .Where(b => b.Rank >= 0)
                .OrderBy(b => b.Rank)
                .ThenBy(b => b.Name, StringComparer.Ordinal)
                .Select(b => b.Name)
                .FirstOrDefault();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>A backlight's level in percent, rounded; null when it cannot be read.</summary>
    internal static int? Read(string root, string device)
    {
        var dir = Path.Combine(root, device);
        if (!long.TryParse(ReadText(Path.Combine(dir, "actual_brightness")), out var level)
            || !long.TryParse(ReadText(Path.Combine(dir, "max_brightness")), out var max) || max <= 0)
            return null;
        return (int)Math.Round(Math.Clamp(level, 0, max) * 100.0 / max);
    }

    /// <summary>
    /// The raw level for a percentage of the watched backlight, for logind's
    /// <c>SetBrightness</c>; null without a backlight. Never 0 for a level
    /// above 0, so a screen is not turned off by a low setting.
    /// </summary>
    public uint? Raw(int percent)
    {
        if (_device is null || !long.TryParse(ReadText(Path.Combine(_root, _device, "max_brightness")), out var max) || max <= 0)
            return null;
        var raw = (long)Math.Round(Math.Clamp(percent, 0, 100) * max / 100.0);
        return (uint)Math.Clamp(percent > 0 ? Math.Max(raw, 1) : raw, 0, uint.MaxValue);
    }

    static string? ReadText(string path)
    {
        try
        {
            return File.ReadAllText(path).Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Stops watching.</summary>
    public void Dispose()
    {
        _disposed = true;
        _watcher?.Dispose();
        _watcher = null;
    }
}
