// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia.Threading;

namespace Reika.Shell.Surfaces;

/// <summary>
/// Every program's windows, the virtual desktops, the primary screen, and
/// the compositor's requests for the launcher, the overview, the clipboard's
/// history, the window switcher, and the menu of snap layouts, kept current from a connection of the shell's own. Only a program in the <c>windows</c>
/// privilege group sees the window list and the shell protocol; others get
/// empty lists. Everything here is used on the UI thread, and the events are
/// raised there.
/// </summary>
public static class ShellWindows
{
    static WindowWatcher? _watcher;
    static TaskCompletionSource? _known;
    static WindowWatcher.Snapshot _current = new([], [], null, false, false, false);

    /// <summary>The windows, oldest first. Empty until <see cref="WhenKnownAsync"/> completes.</summary>
    public static IReadOnlyList<ShellToplevel> Windows => Current.Windows;

    /// <summary>The desktops, in order.</summary>
    public static IReadOnlyList<ShellDesktop> Desktops => Current.Desktops;

    /// <summary>
    /// The primary screen's output name, as the compositor decides it
    /// (<c>primary = true</c> in its settings, otherwise the leftmost).
    /// <c>null</c> without the shell protocol.
    /// </summary>
    public static string? PrimaryOutput => Current.PrimaryOutput;

    /// <summary>Whether the window list is offered (the <c>windows</c> group).</summary>
    public static bool HasWindowList => Current.HasWindowList;

    /// <summary>Whether <c>reika_shell_v1</c> is offered: the extras, the launcher, the primary screen.</summary>
    public static bool HasShell => Current.HasShell;

    /// <summary>Whether the desktops are offered.</summary>
    public static bool HasDesktops => Current.HasDesktops;

    /// <summary>The window that has the keyboard, if one does.</summary>
    public static ShellToplevel? Active => Windows.FirstOrDefault(w => w.IsActive);

    static WindowWatcher.Snapshot Current
    {
        get
        {
            Dispatcher.UIThread.VerifyAccess();
            return _current;
        }
    }

    /// <summary>
    /// Raised after <see cref="Windows"/> changed, but not when windows
    /// only moved (<see cref="PlacesChanged"/>).
    /// </summary>
    public static event EventHandler? WindowsChanged;

    /// <summary>Raised after the <see cref="ShellToplevel.Place"/> of a window changed.</summary>
    public static event EventHandler? PlacesChanged;

    /// <summary>Raised after <see cref="Desktops"/> changed.</summary>
    public static event EventHandler? DesktopsChanged;

    /// <summary>Raised after <see cref="PrimaryOutput"/> changed.</summary>
    public static event EventHandler? PrimaryOutputChanged;

    /// <summary>Raised when the compositor asks for the launcher, with the output it should open on.</summary>
    public static event EventHandler<string>? LauncherRequested;

    /// <summary>
    /// Raised when the compositor asks for the overview of the desktops and
    /// their windows, with the output it should open on.
    /// </summary>
    public static event EventHandler<string>? OverviewRequested;

    /// <summary>
    /// Raised when the compositor asks for what was copied lately
    /// (<see cref="ShellClipboard"/>), with the output it should open on.
    /// </summary>
    public static event EventHandler<string>? ClipboardRequested;

    /// <summary>
    /// The window switcher while it is open; null otherwise, and always
    /// without <see cref="ShowSwitcher"/>.
    /// </summary>
    public static ShellSwitch? Switcher { get; private set; }

    /// <summary>Raised after <see cref="Switcher"/> changed.</summary>
    public static event EventHandler? SwitcherChanged;

    /// <summary>
    /// The menu of snap layouts while it is open; null otherwise, and always
    /// without <see cref="ShowSnapMenu"/>.
    /// </summary>
    public static ShellSnapMenu? SnapMenu { get; private set; }

    /// <summary>Raised after <see cref="SnapMenu"/> changed.</summary>
    public static event EventHandler? SnapMenuChanged;

    /// <summary>Raised when the connection ended (the compositor went away).</summary>
    public static event EventHandler? Lost;

    /// <summary>
    /// Connects, if not yet, and completes on the UI thread once the first
    /// state is known.
    /// </summary>
    public static Task WhenKnownAsync()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_known is not null)
            return _known.Task;
        _known = new TaskCompletionSource();
        var watcher = WindowWatcher.Connect();
        watcher.Changed += s => Dispatcher.UIThread.Post(() => Update(s));
        watcher.Launcher += output => Dispatcher.UIThread.Post(() => LauncherRequested?.Invoke(null, output));
        watcher.Overview += output => Dispatcher.UIThread.Post(() => OverviewRequested?.Invoke(null, output));
        watcher.Clipboard += output => Dispatcher.UIThread.Post(() => ClipboardRequested?.Invoke(null, output));
        watcher.Switcher += s => Dispatcher.UIThread.Post(() => SetSwitcher(s));
        watcher.SnapMenu += m => Dispatcher.UIThread.Post(() => SetSnapMenu(m));
        watcher.Lost += () => Dispatcher.UIThread.Post(() => Lost?.Invoke(null, EventArgs.Empty));
        _watcher = watcher;
        watcher.Start();
        return _known.Task;
    }

    /// <summary>Raises a window and gives it the keyboard (restoring it if minimized).</summary>
    public static void Activate(ShellToplevel window) => _watcher?.Activate(window.Id);

    /// <summary>Minimizes or restores a window.</summary>
    public static void SetMinimized(ShellToplevel window, bool minimized) => _watcher?.SetMinimized(window.Id, minimized);

    /// <summary>Maximizes or restores a window.</summary>
    public static void SetMaximized(ShellToplevel window, bool maximized) => _watcher?.SetMaximized(window.Id, maximized);

    /// <summary>Makes a window fullscreen on its screen, or not.</summary>
    public static void SetFullscreen(ShellToplevel window, bool fullscreen) => _watcher?.SetFullscreen(window.Id, fullscreen);

    /// <summary>Asks a window to close; its program may ask first.</summary>
    public static void Close(ShellToplevel window) => _watcher?.Close(window.Id);

    /// <summary>
    /// What a click on a task button does: the active window minimizes,
    /// any other comes forward.
    /// </summary>
    public static void Toggle(ShellToplevel window)
    {
        if (window.IsActive && !window.IsMinimized)
            SetMinimized(window, true);
        else
            Activate(window);
    }

    /// <summary>Whether <see cref="MoveToDesktop"/> works: the compositor has <c>reika_shell_v1</c> version 2.</summary>
    public static bool CanMoveToDesktop => Current.CanMoveToDesktop;

    /// <summary>Moves a window to the desktop with this number, from 1 (see <see cref="ShellDesktop.Number"/>).</summary>
    public static void MoveToDesktop(ShellToplevel window, int number) => _watcher?.MoveToDesktop(window.Id, number);

    /// <summary>
    /// Makes this program the one that shows the window switcher, from now
    /// on. Nothing happens with a compositor that has no
    /// <c>reika_shell_v1</c> version 4: it shows the windows themselves.
    /// </summary>
    public static void ShowSwitcher() => _watcher?.ShowSwitcher();

    /// <summary>Selects a window in the switcher, as pointing at it does.</summary>
    public static void Select(ShellSwitch switcher, string window) =>
        _watcher?.Select((switcher ?? throw new ArgumentNullException(nameof(switcher))).Serial, window);

    /// <summary>Switches to a window of the switcher, as a click on it does.</summary>
    public static void Choose(ShellSwitch switcher, string window) =>
        _watcher?.Choose((switcher ?? throw new ArgumentNullException(nameof(switcher))).Serial, window);

    /// <summary>Ends the switcher without switching.</summary>
    public static void Cancel(ShellSwitch switcher) =>
        _watcher?.Cancel((switcher ?? throw new ArgumentNullException(nameof(switcher))).Serial);

    static void SetSwitcher(ShellSwitch? switcher)
    {
        Switcher = switcher;
        SwitcherChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Makes this program the one that shows the menu of snap layouts, from
    /// now on. Nothing happens with a compositor that has no
    /// <c>reika_shell_v1</c> version 6: it has no such menu.
    /// </summary>
    public static void ShowSnapMenu() => _watcher?.ShowSnapMenu();

    /// <summary>Puts the menu's window into a zone, and closes the menu.</summary>
    /// <exception cref="ArgumentException">The zone is empty or not within the area.</exception>
    public static void Choose(ShellSnapMenu menu, ShellZone zone)
    {
        ArgumentNullException.ThrowIfNull(menu);
        // The compositor would end the connection.
        if (!zone.IsValid)
            throw new ArgumentException("The zone is empty or not within the area.", nameof(zone));
        _watcher?.Snap(menu.Serial, zone);
    }

    /// <summary>Closes the menu; the window stays as it is.</summary>
    public static void Cancel(ShellSnapMenu menu) =>
        _watcher?.CancelSnapMenu((menu ?? throw new ArgumentNullException(nameof(menu))).Serial);

    static void SetSnapMenu(ShellSnapMenu? menu)
    {
        SnapMenu = menu;
        SnapMenuChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Shows a desktop.</summary>
    public static void ActivateDesktop(ShellDesktop desktop) => _watcher?.ActivateDesktop(desktop.Id);

    /// <summary>Adds a desktop at the end. The compositor has at most six, and ignores one more.</summary>
    public static void AddDesktop() => _watcher?.AddDesktop();

    /// <summary>Removes a desktop. The compositor keeps one that has windows, and the last one.</summary>
    public static void RemoveDesktop(ShellDesktop desktop) =>
        _watcher?.RemoveDesktop((desktop ?? throw new ArgumentNullException(nameof(desktop))).Id);

    static void Update(WindowWatcher.Snapshot next)
    {
        var before = _current;
        _current = next;
        _known?.TrySetResult();
        if (!before.Windows.SequenceEqual(next.Windows))
            WindowsChanged?.Invoke(null, EventArgs.Empty);
        if (!before.Windows.Select(w => (w.Id, w.Place)).SequenceEqual(next.Windows.Select(w => (w.Id, w.Place))))
            PlacesChanged?.Invoke(null, EventArgs.Empty);
        if (!before.Desktops.SequenceEqual(next.Desktops))
            DesktopsChanged?.Invoke(null, EventArgs.Empty);
        if (before.PrimaryOutput != next.PrimaryOutput)
            PrimaryOutputChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>For tests: a state as the watcher would deliver it.</summary>
    internal static void Set(IReadOnlyList<ShellToplevel> windows, IReadOnlyList<ShellDesktop> desktops, string? primary)
    {
        _known ??= new TaskCompletionSource();
        Update(new WindowWatcher.Snapshot(windows, desktops, primary, true, true, true, true));
    }

    /// <summary>For tests: forgets everything.</summary>
    internal static void Reset()
    {
        _watcher?.Dispose();
        _watcher = null;
        _known = null;
        _current = new([], [], null, false, false, false);
        WindowsChanged = null;
        DesktopsChanged = null;
        PrimaryOutputChanged = null;
        LauncherRequested = null;
        OverviewRequested = null;
        ClipboardRequested = null;
        PlacesChanged = null;
        Switcher = null;
        SwitcherChanged = null;
        SnapMenu = null;
        SnapMenuChanged = null;
        Lost = null;
    }
}
