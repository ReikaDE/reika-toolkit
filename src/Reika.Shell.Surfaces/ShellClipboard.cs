// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia.Threading;

namespace Reika.Shell.Surfaces;

/// <summary>
/// What was copied lately, text, files, and pictures, kept from a connection
/// of the shell's own. Only a program in the <c>clipboard</c> privilege group
/// sees the clipboard; for others <see cref="IsAvailable"/> is false. The
/// entries are only in memory, and what a password manager marks as secret
/// is not among them. When the program that copied the latest one closes,
/// the entry stays on the clipboard. Everything here is used on the UI
/// thread, and the events are raised there.
/// </summary>
public static class ShellClipboard
{
    static ClipboardWatcher? _watcher;
    static TaskCompletionSource? _known;
    static ClipboardWatcher.Snapshot _current = new([], false, true);

    /// <summary>The entries, the latest first. Empty until <see cref="WhenKnownAsync"/> completes.</summary>
    public static IReadOnlyList<ClipboardEntry> Entries => Current.Entries;

    /// <summary>Whether the compositor lets this program see the clipboard.</summary>
    public static bool IsAvailable => Current.Available;

    /// <summary>Whether copies are kept.</summary>
    public static bool IsEnabled => Current.Enabled;

    static ClipboardWatcher.Snapshot Current
    {
        get
        {
            Dispatcher.UIThread.VerifyAccess();
            return _current;
        }
    }

    /// <summary>Raised after any of these changed.</summary>
    public static event EventHandler? Changed;

    /// <summary>
    /// Connects, if not yet, and completes on the UI thread once it is known
    /// whether the clipboard can be seen. From then on, copies are kept.
    /// </summary>
    /// <param name="enabled">Whether to keep copies, from the start.</param>
    public static Task WhenKnownAsync(bool enabled = true)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_known is not null)
            return _known.Task;
        _known = new TaskCompletionSource();
        var watcher = ClipboardWatcher.Connect();
        watcher.SetEnabled(enabled);
        watcher.Changed += s => Dispatcher.UIThread.Post(() =>
        {
            _current = s;
            _known?.TrySetResult();
            Changed?.Invoke(null, EventArgs.Empty);
        });
        _watcher = watcher;
        watcher.Start();
        return _known.Task;
    }

    /// <summary>Puts an entry on the clipboard, to be pasted. It becomes the first one.</summary>
    public static void Choose(ClipboardEntry entry) => _watcher?.Choose((entry ?? throw new ArgumentNullException(nameof(entry))).Id);

    /// <summary>
    /// Forgets an entry. If it is on the clipboard from here, that is
    /// emptied; what a program still offers itself stays.
    /// </summary>
    public static void Remove(ClipboardEntry entry) => _watcher?.Remove((entry ?? throw new ArgumentNullException(nameof(entry))).Id);

    /// <summary>Forgets every entry, as <see cref="Remove"/> does.</summary>
    public static void Clear() => _watcher?.Clear();

    /// <summary>Keeps copies from now on, or stops and forgets every entry.</summary>
    public static void SetEnabled(bool enabled) => _watcher?.SetEnabled(enabled);
}
