// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;

namespace Reika.Services.Audio;

/// <summary>
/// The parts of libpulse the audio mixer uses (PipeWire serves them
/// through <c>pipewire-pulse</c>). The offsets are libpulse's x86-64 ABI,
/// unchanged since 1.0, read with <c>offsetof</c> against its headers.
/// </summary>
static unsafe partial class PulseNative
{
    const string Lib = "libpulse.so.0";

    public const int ContextNoAutospawn = 1, ContextNoFail = 2;
    public const int StateReady = 4, StateFailed = 5, StateTerminated = 6;
    public const int MaskSink = 0x1, MaskSource = 0x2, MaskSinkInput = 0x4, MaskServer = 0x80, MaskCard = 0x200;
    public const uint VolumeNorm = 0x10000, InvalidIndex = uint.MaxValue;
    public const int CVolumeSize = 132;

    // pa_server_info
    public const int ServerDefaultSink = 48, ServerDefaultSource = 56;
    // pa_sink_info and pa_source_info share these.
    public const int InfoChannelMap = 36, ChannelMapSize = 132;
    public const int InfoName = 0, InfoIndex = 8, InfoDescription = 16, InfoVolume = 172, InfoMute = 304,
        InfoProplist = 344, InfoActivePort = 392;
    // pa_source_info only.
    public const int SourceMonitorOf = 308;
    // pa_sink_port_info and pa_source_port_info.
    public const int PortDescription = 8;
    // pa_sink_input_info
    public const int StreamIndex = 0, StreamName = 8, StreamSink = 24, StreamVolume = 172, StreamMute = 336,
        StreamProplist = 344, StreamCorked = 352, StreamHasVolume = 356, StreamVolumeWritable = 360;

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
    public static partial nint pa_context_get_sink_info_list(nint context, delegate* unmanaged<nint, nint, int, nint, void> callback, nint userdata);

    [LibraryImport(Lib)]
    public static partial nint pa_context_get_source_info_list(nint context, delegate* unmanaged<nint, nint, int, nint, void> callback, nint userdata);

    [LibraryImport(Lib)]
    public static partial nint pa_context_get_sink_input_info_list(nint context, delegate* unmanaged<nint, nint, int, nint, void> callback, nint userdata);

    [LibraryImport(Lib)]
    public static partial nint pa_context_set_sink_volume_by_name(nint context, nint name, nint volume, nint callback, nint userdata);

    [LibraryImport(Lib)]
    public static partial nint pa_context_set_source_volume_by_name(nint context, nint name, nint volume, nint callback, nint userdata);

    [LibraryImport(Lib)]
    public static partial nint pa_context_set_sink_mute_by_name(nint context, nint name, int mute, nint callback, nint userdata);

    [LibraryImport(Lib)]
    public static partial nint pa_context_set_source_mute_by_name(nint context, nint name, int mute, nint callback, nint userdata);

    [LibraryImport(Lib)]
    public static partial nint pa_context_set_sink_input_volume(nint context, uint index, nint volume, nint callback, nint userdata);

    [LibraryImport(Lib)]
    public static partial nint pa_context_set_sink_input_mute(nint context, uint index, int mute, nint callback, nint userdata);

    [LibraryImport(Lib)]
    public static partial nint pa_context_set_default_sink(nint context, nint name, nint callback, nint userdata);

    [LibraryImport(Lib)]
    public static partial nint pa_context_set_default_source(nint context, nint name, nint callback, nint userdata);

    [LibraryImport(Lib)]
    public static partial void pa_operation_unref(nint operation);

    [LibraryImport(Lib)]
    public static partial nint pa_cvolume_scale(nint volume, uint max);

    [LibraryImport(Lib)]
    public static partial nint pa_proplist_gets(nint proplist, nint key);

    [LibraryImport(Lib)]
    public static partial uint pa_cvolume_max(nint volume);

    [LibraryImport(Lib)]
    public static partial float pa_cvolume_get_balance(nint volume, nint map);

    [LibraryImport(Lib)]
    public static partial nint pa_cvolume_set_balance(nint volume, nint map, float balance);

    [LibraryImport(Lib)]
    public static partial int pa_channel_map_can_balance(nint map);

    // Recording a source's peaks, as pavucontrol's meters do.
    public const int SampleFloat32Le = 5;
    public const int StreamDontMove = 0x0200, StreamPeakDetect = 0x0800, StreamAdjustLatency = 0x2000;

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint pa_stream_new(nint context, string name, nint spec, nint map);

    [LibraryImport(Lib)]
    public static partial void pa_stream_set_read_callback(nint stream, delegate* unmanaged<nint, nuint, nint, void> callback, nint userdata);

    [LibraryImport(Lib)]
    public static partial int pa_stream_connect_record(nint stream, nint device, nint attributes, int flags);

    [LibraryImport(Lib)]
    public static partial int pa_stream_peek(nint stream, nint* data, nuint* length);

    [LibraryImport(Lib)]
    public static partial int pa_stream_drop(nint stream);

    [LibraryImport(Lib)]
    public static partial int pa_stream_disconnect(nint stream);

    [LibraryImport(Lib)]
    public static partial void pa_stream_unref(nint stream);

    /// <summary>A C string inside a struct, or empty.</summary>
    public static string String(nint structure, int offset) =>
        Marshal.PtrToStringUTF8(*(nint*)(structure + offset)) ?? "";

    /// <summary>A property from a proplist, or empty.</summary>
    public static string Property(nint proplist, string key)
    {
        if (proplist == 0)
            return "";
        var native = Marshal.StringToCoTaskMemUTF8(key);
        try
        {
            return Marshal.PtrToStringUTF8(pa_proplist_gets(proplist, native)) ?? "";
        }
        finally
        {
            Marshal.FreeCoTaskMem(native);
        }
    }

    /// <summary>A level in percent from a pa_cvolume: its loudest channel.</summary>
    public static int Percent(nint volume) => (int)Math.Round(pa_cvolume_max(volume) * 100.0 / VolumeNorm);

    public static void Unref(nint operation)
    {
        if (operation != 0)
            pa_operation_unref(operation);
    }
}
