// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Reika.Desktop;

/// <summary>
/// Icons as Avalonia bitmaps, found with an <see cref="IconLookup"/> and
/// kept. SVG through <see cref="Svg"/>, PNG through Avalonia; names ending
/// in <c>-symbolic</c> take the tint color.
/// </summary>
public sealed class Icons
{
    readonly ConcurrentDictionary<(string, int, int, uint), Bitmap?> _cache = new();

    /// <summary>Icons from a lookup.</summary>
    public Icons(IconLookup lookup) => Lookup = lookup;

    /// <summary>Where files are found.</summary>
    public IconLookup Lookup { get; }

    /// <summary>
    /// An icon at a logical size and scale, as a bitmap of <c>size × scale</c>
    /// pixels at <c>96 × scale</c> DPI, so that it shows at <paramref name="size"/>.
    /// <c>null</c> when it is not found or cannot be read.
    /// </summary>
    public Bitmap? Get(string name, int size, int scale, Color tint)
        => _cache.GetOrAdd((name, size, scale, tint.ToUInt32()), _ => Load(name, size, scale, tint));

    /// <summary>The first of several names that is found (an entry's icon, then a generic one).</summary>
    public Bitmap? First(IEnumerable<string> names, int size, int scale, Color tint)
    {
        foreach (var name in names)
        {
            if (Get(name, size, scale, tint) is { } bitmap)
                return bitmap;
        }
        return null;
    }

    /// <summary>Forgets every bitmap (the theme changed).</summary>
    public void Clear() => _cache.Clear();

    Bitmap? Load(string name, int size, int scale, Color tint)
    {
        var file = Lookup.Find(name, size, scale);
        if (file is null)
            return null;
        var px = size * scale;
        var dpi = new Vector(96.0 * scale, 96.0 * scale);
        if (file.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
        {
            var pixels = Svg.Render(file, px, px);
            if (pixels is null)
                return null;
            if (name.EndsWith("-symbolic", StringComparison.Ordinal))
                pixels = pixels.Tinted(tint.R, tint.G, tint.B);
            return ToBitmap(pixels, dpi);
        }
        try
        {
            using var stream = File.OpenRead(file);
            var bitmap = new Bitmap(stream);
            if (bitmap.PixelSize.Width == px && bitmap.PixelSize.Height == px)
                return bitmap;
            using (bitmap)
            {
                var scaled = bitmap.CreateScaledBitmap(new PixelSize(px, px), BitmapInterpolationMode.HighQuality);
                return scaled;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Pixels as a bitmap; Cairo's layout is Avalonia's BGRA premultiplied on little-endian machines.</summary>
    public static unsafe Bitmap ToBitmap(Pixels pixels, Vector dpi)
    {
        fixed (byte* data = pixels.Data)
        {
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, (nint)data,
                new PixelSize(pixels.Width, pixels.Height), dpi, pixels.Stride);
        }
    }
}
