// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Reika.UI;

/// <summary>
/// Waiting for the compositor's outputs. The backend learns them after it
/// starts, so a window's <see cref="TopLevel.Screens"/> can be empty at
/// first: anything decided per output waits for
/// <see cref="WhenKnownAsync"/>. Decide nothing from
/// <see cref="Screen.Scaling"/> (always 1 on Wayland, where scale is per
/// window) or from <see cref="Screen.Bounds"/>.
/// </summary>
public static class ReikaScreens
{
    /// <summary>Completes on the UI thread once the window's screens list at least one output.</summary>
    /// <param name="topLevel">A window or other top level of this program.</param>
    public static Task WhenKnownAsync(TopLevel topLevel)
    {
        ArgumentNullException.ThrowIfNull(topLevel);
        Dispatcher.UIThread.VerifyAccess();
        var screens = topLevel.Screens
            ?? throw new InvalidOperationException("This top level has no screens.");
        if (screens.ScreenCount > 0)
            return Task.CompletedTask;
        var done = new TaskCompletionSource();
        void OnChanged(object? sender, EventArgs e)
        {
            if (screens.ScreenCount == 0)
                return;
            screens.Changed -= OnChanged;
            done.TrySetResult();
        }
        screens.Changed += OnChanged;
        return done.Task;
    }
}
