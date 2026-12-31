// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using SkiaSharp;

namespace Reika.UI.Controls;

/// <summary>Makes a user's picture from any picture: the middle of it, square and small, turned as the camera was held.</summary>
public static class SquarePicture
{
    // A small file can say that it is huge, and would take the memory for it.
    const long MostPixels = 100_000_000, MostBytes = 64 << 20;

    /// <summary>
    /// The picture as a PNG file's bytes; null when the file is no picture
    /// that can be read, or far too large. Takes a moment: not on the UI
    /// thread. A smaller picture is not made larger.
    /// </summary>
    /// <param name="file">The picture's file.</param>
    /// <param name="size">The most pixels on a side.</param>
    public static byte[]? Make(string file, int size)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
        try
        {
            var info = new FileInfo(file);
            info = info.ResolveLinkTarget(true) as FileInfo ?? info;
            // A pipe or a device, which could wait forever, has no length.
            if (!info.Exists || info.Length is 0 or > MostBytes)
                return null;
            using var data = SKData.CreateCopy(File.ReadAllBytes(file));
            using var codec = SKCodec.Create(data);
            if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0 || (long)codec.Info.Width * codec.Info.Height > MostPixels)
                return null;
            // A photo is read smaller at once, where its format can.
            var least = Math.Min(codec.Info.Width, codec.Info.Height);
            var read = codec.GetScaledDimensions(Math.Min(1f, 2f * size / least));
            using var whole = new SKBitmap(new SKImageInfo(read.Width, read.Height, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()));
            if (codec.GetPixels(whole.Info, whole.GetPixels()) is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
                return null;
            var side = Math.Min(read.Width, read.Height);
            var made = Math.Min(size, side);
            using var small = new SKBitmap(new SKImageInfo(made, made, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()));
            using (var canvas = new SKCanvas(small))
            {
                canvas.Clear(SKColors.Transparent);
                canvas.Translate(made / 2f, made / 2f);
                Turn(canvas, codec.EncodedOrigin);
                using var image = SKImage.FromBitmap(whole);
                canvas.DrawImage(image, SKRect.Create((read.Width - side) / 2, (read.Height - side) / 2, side, side),
                    SKRect.Create(-made / 2f, -made / 2f, made, made), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            }
            using var png = SKImage.FromBitmap(small).Encode(SKEncodedImageFormat.Png, 100);
            return png?.ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>Turns and mirrors about the middle, as the picture says it has to be.</summary>
    static void Turn(SKCanvas canvas, SKEncodedOrigin origin)
    {
        var (mirrorX, mirrorY, degrees) = origin switch
        {
            SKEncodedOrigin.TopRight => (-1, 1, 0),
            SKEncodedOrigin.BottomRight => (1, 1, 180),
            SKEncodedOrigin.BottomLeft => (1, -1, 0),
            SKEncodedOrigin.LeftTop => (-1, 1, 90),
            SKEncodedOrigin.RightTop => (1, 1, 90),
            SKEncodedOrigin.RightBottom => (1, -1, 90),
            SKEncodedOrigin.LeftBottom => (1, 1, 270),
            _ => (1, 1, 0),
        };
        canvas.Scale(mirrorX, mirrorY);
        canvas.RotateDegrees(degrees);
    }
}
