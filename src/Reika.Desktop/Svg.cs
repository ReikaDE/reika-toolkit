// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Reika.Desktop;

/// <summary>
/// Pixels in Cairo's ARGB32 layout: premultiplied, BGRA in memory on
/// little-endian machines, rows <see cref="Stride"/> bytes apart.
/// </summary>
public sealed record Pixels(byte[] Data, int Width, int Height, int Stride)
{
    /// <summary>The four bytes (B, G, R, A) at a point.</summary>
    public (byte B, byte G, byte R, byte A) At(int x, int y)
    {
        var i = y * Stride + x * 4;
        return (Data[i], Data[i + 1], Data[i + 2], Data[i + 3]);
    }

    /// <summary>
    /// Every pixel in one color, keeping its alpha: how symbolic icons take
    /// the text color.
    /// </summary>
    public Pixels Tinted(byte r, byte g, byte b)
    {
        var data = new byte[Data.Length];
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var i = y * Stride + x * 4;
                var a = Data[i + 3];
                data[i] = (byte)(b * a / 255);
                data[i + 1] = (byte)(g * a / 255);
                data[i + 2] = (byte)(r * a / 255);
                data[i + 3] = a;
            }
        }
        return this with { Data = data };
    }
}

/// <summary>Draws SVG files with librsvg into Cairo image surfaces.</summary>
public static partial class Svg
{
    const string Rsvg = "librsvg-2.so.2";
    const string Cairo = "libcairo.so.2";
    const string GObject = "libgobject-2.0.so.0";
    const string GLib = "libglib-2.0.so.0";
    const int FormatArgb32 = 0;

    /// <summary>Whether librsvg can be loaded here.</summary>
    public static bool Available { get; } = NativeLibrary.TryLoad(Rsvg, out _) && NativeLibrary.TryLoad(Cairo, out _);

    /// <summary>
    /// The file drawn to fit a square (or rectangle) of pixels, keeping its
    /// aspect ratio and centered. <c>null</c> when it cannot be read.
    /// </summary>
    public static Pixels? Render(string path, int width, int height)
    {
        if (!Available || width <= 0 || height <= 0)
            return null;
        var handle = rsvg_handle_new_from_file(path, out var error);
        if (handle == 0)
        {
            Free(error);
            return null;
        }
        var surface = cairo_image_surface_create(FormatArgb32, width, height);
        var cr = cairo_create(surface);
        try
        {
            var viewport = new Rectangle { Width = width, Height = height };
            if (rsvg_handle_render_document(handle, cr, ref viewport, out error) == 0)
            {
                Free(error);
                return null;
            }
            cairo_surface_flush(surface);
            var stride = cairo_image_surface_get_stride(surface);
            var data = new byte[stride * height];
            Marshal.Copy(cairo_image_surface_get_data(surface), data, 0, data.Length);
            return new Pixels(data, width, height, stride);
        }
        finally
        {
            cairo_destroy(cr);
            cairo_surface_destroy(surface);
            g_object_unref(handle);
        }
    }

    static void Free(nint error)
    {
        if (error != 0)
            g_error_free(error);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Rectangle
    {
        public double X, Y, Width, Height;
    }

    [LibraryImport(Rsvg, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint rsvg_handle_new_from_file(string path, out nint error);

    [LibraryImport(Rsvg)]
    private static partial int rsvg_handle_render_document(nint handle, nint cr, ref Rectangle viewport, out nint error);

    [LibraryImport(Cairo)]
    private static partial nint cairo_image_surface_create(int format, int width, int height);

    [LibraryImport(Cairo)]
    private static partial nint cairo_create(nint surface);

    [LibraryImport(Cairo)]
    private static partial void cairo_destroy(nint cr);

    [LibraryImport(Cairo)]
    private static partial void cairo_surface_flush(nint surface);

    [LibraryImport(Cairo)]
    private static partial void cairo_surface_destroy(nint surface);

    [LibraryImport(Cairo)]
    private static partial nint cairo_image_surface_get_data(nint surface);

    [LibraryImport(Cairo)]
    private static partial int cairo_image_surface_get_stride(nint surface);

    [LibraryImport(GObject)]
    private static partial void g_object_unref(nint obj);

    [LibraryImport(GLib)]
    private static partial void g_error_free(nint error);
}
