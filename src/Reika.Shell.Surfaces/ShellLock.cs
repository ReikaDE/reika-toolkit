// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.Wayland;

namespace Reika.Shell.Surfaces;

/// <summary>
/// A session lock (<c>ext_session_lock_v1</c>): a lock window on every
/// output, made again for outputs plugged in while locked. The compositor
/// confirms with <see cref="Locked"/> once nothing of the session shows,
/// and keeps it locked if this program dies. Use on the UI thread.
/// </summary>
public sealed class ShellLock
{
    readonly WaylandSessionLock _lock;
    PerOutput<Window>? _windows;

    ShellLock(WaylandSessionLock sessionLock)
    {
        _lock = sessionLock;
        _lock.Locked += () => Locked?.Invoke(this, EventArgs.Empty);
        _lock.Finished += () =>
        {
            CloseWindows();
            Finished?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>Whether the compositor offers session locks.</summary>
    public static bool IsSupported => WaylandSessionLock.IsSupported;

    /// <summary>Raised when the compositor confirms the lock.</summary>
    public event EventHandler? Locked;

    /// <summary>Raised when the compositor ends or refuses the lock (another program holds one).</summary>
    public event EventHandler? Finished;

    /// <summary>Whether the compositor has confirmed the lock and it is not unlocked yet.</summary>
    public bool IsLocked => _lock.IsLocked;

    /// <summary>The lock windows by output name.</summary>
    public IReadOnlyDictionary<string, Window> Windows =>
        _windows?.Windows ?? new Dictionary<string, Window>();

    /// <summary>
    /// Locks the session once the outputs are known, with a lock window per
    /// output; <paramref name="content"/> makes each window's content.
    /// </summary>
    /// <exception cref="InvalidOperationException">The compositor offers no session lock.</exception>
    public static async Task<ShellLock> LockAsync(Func<ShellOutput, Control> content)
    {
        ArgumentNullException.ThrowIfNull(content);
        Dispatcher.UIThread.VerifyAccess();
        if (!WaylandSessionLock.IsSupported)
            throw new InvalidOperationException("The compositor offers no session lock (ext_session_lock_manager_v1).");
        await ShellOutputs.WhenKnownAsync();
        var shellLock = new ShellLock(WaylandSessionLock.Lock());
        shellLock._windows = new PerOutput<Window>(output => new Window(shellLock._lock.CreateSurfaceImpl(output.Name))
        {
            Content = content(output),
            Title = output.Name,
        });
        return shellLock;
    }

    /// <summary>Unlocks (after the user is authenticated) and closes the lock windows.</summary>
    public void Unlock()
    {
        Dispatcher.UIThread.VerifyAccess();
        _lock.Unlock();
        CloseWindows();
    }

    void CloseWindows()
    {
        _windows?.Dispose();
        _windows = null;
    }
}
