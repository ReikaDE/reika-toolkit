// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Reika.Shell.Surfaces;

/// <summary>
/// The pipes that carry what is copied. The program at the other end can be
/// slow, hang, or go away, so each wait ends.
/// </summary>
static unsafe class ClipboardPipe
{
    /// <summary>How long nothing may come or go.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    /// <summary>How long all of it may take.</summary>
    static readonly TimeSpan Longest = TimeSpan.FromSeconds(30);

    /// <summary>A pipe that programs started from here do not get; null when no more can be open.</summary>
    public static (int Read, int Write)? Open()
    {
        var fds = stackalloc int[2];
        return Native.Pipe2(fds, Native.OCloexec) == 0 ? (fds[0], fds[1]) : null;
    }

    /// <summary>
    /// Reads to the end, and closes the pipe. Null when it is longer than
    /// the limit, or the other end took too long.
    /// </summary>
    public static byte[]? Read(int fd, int limit)
    {
        try
        {
            using var all = new MemoryStream();
            var buffer = stackalloc byte[65536];
            var start = Stopwatch.StartNew();
            while (start.Elapsed < Longest && WaitFor(fd, Native.PollIn))
            {
                var count = Native.Read(fd, buffer, 65536);
                if (count == 0)
                    return all.ToArray();
                if (count < 0)
                {
                    if (Marshal.GetLastPInvokeError() is Native.EIntr or Native.EAgain)
                        continue;
                    return null;
                }
                if (all.Length + count > limit)
                    return null;
                all.Write(new ReadOnlySpan<byte>(buffer, (int)count));
            }
            return null;
        }
        finally
        {
            _ = Native.Close(fd);
        }
    }

    /// <summary>Writes all of it, and closes the pipe. False when the other end closed it before, or took too long.</summary>
    public static bool Write(int fd, ReadOnlySpan<byte> data)
    {
        // What a pipe takes without blocking once poll says it can be written.
        const int AtOnce = 4096;
        try
        {
            var start = Stopwatch.StartNew();
            fixed (byte* bytes = data)
            {
                for (var done = 0; done < data.Length;)
                {
                    if (start.Elapsed > Longest || !WaitFor(fd, Native.PollOut))
                        return false;
                    var count = Native.Write(fd, bytes + done, (nuint)Math.Min(AtOnce, data.Length - done));
                    if (count > 0)
                        done += (int)count;
                    else if (Marshal.GetLastPInvokeError() is not (Native.EIntr or Native.EAgain))
                        return false;
                }
            }
            return true;
        }
        finally
        {
            _ = Native.Close(fd);
        }
    }

    static bool WaitFor(int fd, short events)
    {
        var poll = new Native.PollFd { Fd = fd, Events = events };
        var start = Stopwatch.StartNew();
        while (Patience - start.Elapsed is { Ticks: > 0 } left)
        {
            var ready = Native.Poll(&poll, 1, (int)Math.Ceiling(left.TotalMilliseconds));
            if (ready > 0)
                return true;
            if (ready < 0 && Marshal.GetLastPInvokeError() != Native.EIntr)
                return false;
        }
        return false;
    }
}
