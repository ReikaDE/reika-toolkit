// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace Reika.UI;

/// <summary>
/// Ends the process without the exit handlers of the libraries in it. They
/// run while other threads still work: Mesa's frees the EGL display that
/// Avalonia's Wayland thread is using, for one when the compositor ends at
/// the same moment, and the process crashes instead of ending.
/// </summary>
public static partial class ProcessEnd
{
    /// <summary>
    /// Ends the process at once, from any thread. Nothing runs after this, not
    /// even <see cref="AppDomain.ProcessExit"/>: save and stop things before.
    /// </summary>
    /// <param name="code">The exit status.</param>
    [DoesNotReturn]
    public static void Now(int code)
    {
        Console.Out.Flush();
        Console.Error.Flush();
        ExitNow(code);
        throw new InvalidOperationException("The process did not end.");
    }

    [LibraryImport("libc", EntryPoint = "_exit")]
    private static partial void ExitNow(int code);
}
