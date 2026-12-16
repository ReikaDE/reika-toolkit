// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;

namespace Reika.UI;

/// <summary>
/// Keeps HarfBuzzSharp's calls inside HarfBuzzSharp.
/// </summary>
/// <remarks>
/// <c>libHarfBuzzSharp.so</c> is a HarfBuzz of its own (8.x) that exports
/// every <c>hb_*</c> function and calls many of them through its own
/// exports. The system's FreeType, which Skia reaches through fontconfig,
/// can load the system's <c>libharfbuzz.so.0</c> into the global scope, for
/// instance while fontconfig scans fonts without a cache. That library has
/// no symbol versions, so it satisfies HarfBuzzSharp's versioned
/// references: each of its calls bound after that point goes to another
/// HarfBuzz, with other structures, and the heap is corrupted (seen as
/// <c>free(): invalid size</c> in <c>hb_ot_font_set_funcs</c>). Opened here
/// first, with <c>RTLD_DEEPBIND</c>, it finds its own functions before any
/// in the global scope; .NET's own load of the same file later gets this
/// handle, with these flags.
/// </remarks>
internal static partial class OwnHarfBuzz
{
    private const string FileName = "libHarfBuzzSharp.so";
    private const int RtldNow = 0x2;
    private const int RtldDeepBind = 0x8;
    private static readonly Lock Gate = new();
    private static string? _loaded;

    /// <summary>
    /// Opens the program's <c>libHarfBuzzSharp.so</c> unless already done.
    /// </summary>
    /// <returns>Its path, or null where there is none to open (not Linux,
    /// or not found beside the program or in its <c>runtimes</c> folder).</returns>
    public static string? Load()
    {
        if (!OperatingSystem.IsLinux())
            return null;
        lock (Gate)
        {
            if (_loaded is not null)
                return _loaded;
            if (Find() is not { } path)
                return null;
            if (DlOpen(path, RtldNow | RtldDeepBind) == 0)
            {
                var error = Marshal.PtrToStringUTF8(DlError());
                Console.Error.WriteLine($"harfbuzz: {path} not opened ahead: {error}");
                return null;
            }
            return _loaded = path;
        }
    }

    private static string? Find()
    {
        // NativeAOT: beside the program. Otherwise: in the NuGet package's
        // runtimes folder, copied into the build's output.
        var arch = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, FileName),
            Path.Combine(AppContext.BaseDirectory, "runtimes", $"linux-{arch}", "native", FileName),
        ];
        return candidates.FirstOrDefault(File.Exists);
    }

    [LibraryImport("libc", EntryPoint = "dlopen", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint DlOpen(string path, int flags);

    [LibraryImport("libc", EntryPoint = "dlerror")]
    private static partial nint DlError();
}
