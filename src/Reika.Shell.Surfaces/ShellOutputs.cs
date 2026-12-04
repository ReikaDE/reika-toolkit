// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia.Threading;

namespace Reika.Shell.Surfaces;

/// <summary>
/// The compositor's outputs by name, known before any window exists and kept
/// current as monitors are plugged in and out. Everything here is used on
/// the UI thread; <see cref="Changed"/> is raised there.
/// </summary>
public static class ShellOutputs
{
    static OutputWatcher? _watcher;
    static TaskCompletionSource? _known;
    static IReadOnlyList<ShellOutput> _current = [];

    /// <summary>The outputs, ordered by name; empty until <see cref="WhenKnownAsync"/> completes.</summary>
    public static IReadOnlyList<ShellOutput> Current
    {
        get
        {
            Dispatcher.UIThread.VerifyAccess();
            return _current;
        }
    }

    /// <summary>Raised on the UI thread after <see cref="Current"/> changed.</summary>
    public static event EventHandler? Changed;

    /// <summary>
    /// Starts watching, if not yet, and completes on the UI thread once the
    /// outputs are known (an empty list is possible: everything is unplugged).
    /// </summary>
    public static Task WhenKnownAsync()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_known is not null)
            return _known.Task;
        _known = new TaskCompletionSource();
        var watcher = OutputWatcher.Connect();
        watcher.Changed += list => Dispatcher.UIThread.Post(() => Update(list));
        _watcher = watcher;
        watcher.Start();
        return _known.Task;
    }

    /// <summary>The output with this name, if it is plugged in.</summary>
    public static ShellOutput? Find(string name) => Current.FirstOrDefault(o => o.Name == name);

    static void Update(IReadOnlyList<ShellOutput> list)
    {
        var changed = !list.SequenceEqual(_current);
        _current = list;
        _known?.TrySetResult();
        if (changed)
            Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>For tests: a list as the watcher would deliver it.</summary>
    internal static void Set(IReadOnlyList<ShellOutput> list)
    {
        _known ??= new TaskCompletionSource();
        Update(list);
    }

    /// <summary>For tests: forgets everything.</summary>
    internal static void Reset()
    {
        _watcher?.Dispose();
        _watcher = null;
        _known = null;
        _current = [];
        Changed = null;
    }
}
