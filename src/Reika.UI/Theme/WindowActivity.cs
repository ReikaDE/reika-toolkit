// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;

namespace Reika.UI.Theme;

/// <summary>
/// Marks a window that lost the keyboard with the class
/// <c>reika-inactive</c>, so its text fields hide the caret and dim their
/// selection: only the active window shows where typing goes.
/// </summary>
internal static class WindowActivity
{
    /// <summary>The class on an inactive window.</summary>
    public const string InactiveClass = "reika-inactive";

    static int _watching;

    public static void Watch()
    {
        if (Interlocked.Exchange(ref _watching, 1) == 1)
            return;
        WindowBase.IsActiveProperty.Changed.AddClassHandler<WindowBase>((window, _) =>
            window.Classes.Set(InactiveClass, !window.IsActive));
    }
}
