// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;

namespace Reika.Services.Audio;

/// <summary>
/// The parts of libpulse the audio watcher uses (PipeWire serves them
/// through <c>pipewire-pulse</c>). The offsets are libpulse's x86-64 ABI,
/// unchanged since 1.0, read with <c>offsetof</c> against its headers.
/// </summary>
static unsafe partial class PulseNative
{
    const string Lib = "libpulse.so.0";

    public const int ContextNoAutospawn = 1, ContextNoFail = 2;
    public const int StateReady = 4, StateFailed = 5, StateTerminated = 6;
    public const int MaskSink = 0x1, MaskSource = 0x2, MaskServer = 0x80;
    public const int FacilityMask = 0xf, FacilitySink = 0, FacilitySource = 1, FacilityServer = 7;
    public const uint VolumeNorm = 0x10000;

    // pa_server_info
    public const int ServerDefaultSink = 48, ServerDefaultSource = 56;
    // pa_sink_info and pa_source_info share these.
    public const int InfoName = 0, InfoDescription = 16, InfoVolume = 172, InfoMute = 304;

    [LibraryImport(Lib)]
    public static partial nint pa_threaded_mainloop_new();

    [LibraryImport(Lib)]
    public static partial nint pa_threaded_mainloop_get_api(nint loop);

    [LibraryImport(Lib)]
    public static partial int pa_threaded_mainloop_start(nint loop);

    [LibraryImport(Lib)]
    public static partial void pa_threaded_mainloop_stop(nint loop);

    [LibraryImport(Lib)]
    public static partial void pa_threaded_mainloop_free(nint loop);

    [LibraryImport(Lib)]
    public static partial void pa_threaded_mainloop_lock(nint loop);

    [LibraryImport(Lib)]
    public static partial void pa_threaded_mainloop_unlock(nint loop);

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint pa_context_new(nint api, string name);

    [LibraryImport(Lib)]
    public static partial int pa_context_connect(nint context, nint server, int flags, nint spawnApi);

    [LibraryImport(Lib)]
    public static partial void pa_context_disconnect(nint context);

    [LibraryImport(Lib)]
    public static partial void pa_context_unref(nint context);

    [LibraryImport(Lib)]
    public static partial int pa_context_get_state(nint context);

    [LibraryImport(Lib)]
    public static partial void pa_context_set_state_callback(nint context, delegate* unmanaged<nint, nint, void> callback, nint userdata);

    [LibraryImport(Lib)]
    public static partial void pa_context_set_subscribe_callback(nint context, delegate* unmanaged<nint, int, uint, nint, void> callback, nint userdata);

    [LibraryImport(Lib)]
    public static partial nint pa_context_subscribe(nint context, int mask, nint callback, nint userdata);

    [LibraryImport(Lib)]
    public static partial nint pa_context_get_server_info(nint context, delegate* unmanaged<nint, nint, nint, void> callback, nint userdata);

    [LibraryImport(Lib)]
    public static partial nint pa_context_get_sink_info_by_name(nint context, nint name, delegate* unmanaged<nint, nint, int, nint, void> callback, nint userdata);

    [LibraryImport(Lib)]
    public static partial nint pa_context_get_source_info_by_name(nint context, nint name, delegate* unmanaged<nint, nint, int, nint, void> callback, nint userdata);

    [LibraryImport(Lib)]
    public static partial void pa_operation_unref(nint operation);

    [LibraryImport(Lib)]
    public static partial uint pa_cvolume_max(nint volume);

    /// <summary>A C string inside a struct, or empty.</summary>
    public static string String(nint structure, int offset) =>
        Marshal.PtrToStringUTF8(*(nint*)(structure + offset)) ?? "";

    public static void Unref(nint operation)
    {
        if (operation != 0)
            pa_operation_unref(operation);
    }
}
