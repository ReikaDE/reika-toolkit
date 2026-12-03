// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia.Wayland;

namespace Reika.UI;

/// <summary>
/// Ends the process with status 0 when the compositor goes away. With
/// reconnection off, Avalonia's Wayland thread throws a plain
/// <see cref="AvaloniaWaylandException"/> when the connection is lost; its
/// subclasses (protocol, read, flush, and poll errors) are failures of the
/// program and still end it with an error. Avalonia's own shutdown would
/// wait on the dead connection, so the process exits at once.
/// </summary>
internal static class CompositorLoss
{
    static int _watching;

    internal static void Watch()
    {
        if (Interlocked.Exchange(ref _watching, 1) == 0)
            AppDomain.CurrentDomain.UnhandledException += OnUnhandled;
    }

    internal static bool IsCompositorGone(object exception) =>
        exception.GetType() == typeof(AvaloniaWaylandException);

    static void OnUnhandled(object? sender, UnhandledExceptionEventArgs e)
    {
        if (!IsCompositorGone(e.ExceptionObject))
            return;
        Console.Error.WriteLine("The compositor went away; exiting.");
        Environment.Exit(0);
    }
}
