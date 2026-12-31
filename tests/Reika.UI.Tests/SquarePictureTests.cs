// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Buffers.Binary;
using System.Diagnostics;
using Reika.UI.Controls;
using SkiaSharp;

namespace Reika.UI.Tests;

public sealed class SquarePictureTests : IDisposable
{
    readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("reika-picture-");

    public void Dispose() => _folder.Delete(recursive: true);

    string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_folder.FullName, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>Red, green, blue, and yellow quarters, with black at both ends of the longer side.</summary>
    static SKBitmap Quarters(int width, int height)
    {
        var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Black);
        var side = Math.Min(width, height);
        var (x, y, half) = ((width - side) / 2, (height - side) / 2, side / 2);
        bitmap.Erase(SKColors.Red, SKRectI.Create(x, y, half, half));
        bitmap.Erase(SKColors.Lime, SKRectI.Create(x + half, y, half, half));
        bitmap.Erase(SKColors.Blue, SKRectI.Create(x, y + half, half, half));
        bitmap.Erase(SKColors.Yellow, SKRectI.Create(x + half, y + half, half, half));
        return bitmap;
    }

    static byte[] Encode(SKBitmap bitmap, SKEncodedImageFormat format)
    {
        using (bitmap)
        using (var data = bitmap.Encode(format, 100))
            return data.ToArray();
    }

    /// <summary>The quarters' colors, by letter: top left, top right, bottom left, bottom right.</summary>
    static string Corners(byte[] png, int size)
    {
        using var bitmap = SKBitmap.Decode(png);
        Assert.Equal((size, size), (bitmap.Width, bitmap.Height));
        // Near the outer corners, too, so that a wrong cut shows black.
        var (near, far) = (size / 16, size - 1 - size / 16);
        return string.Concat(new[] { (near, near), (far, near), (near, far), (far, far) }.Select(p =>
        {
            var c = bitmap.GetPixel(p.Item1, p.Item2);
            return (c.Red > 128, c.Green > 128, c.Blue > 128) switch
            {
                (true, false, false) => 'R',
                (false, true, false) => 'G',
                (false, false, true) => 'B',
                (true, true, false) => 'Y',
                _ => '?',
            };
        }));
    }

    [Theory]
    [InlineData(600, 200, SKEncodedImageFormat.Png)]
    [InlineData(200, 600, SKEncodedImageFormat.Webp)]
    [InlineData(3000, 2000, SKEncodedImageFormat.Jpeg)]
    public void TheMiddleIsKept(int width, int height, SKEncodedImageFormat format) =>
        Assert.Equal("RGBY", Corners(SquarePicture.Make(Write("a", Encode(Quarters(width, height), format)), 128)!, 128));

    [Fact]
    public void ASmallPictureStaysSmall() =>
        Assert.Equal("RGBY", Corners(SquarePicture.Make(Write("a", Encode(Quarters(48, 32), SKEncodedImageFormat.Png)), 128)!, 32));

    /// <summary>The turns a camera writes into a photo (EXIF's orientation).</summary>
    [Theory]
    [InlineData(1, "RGBY")]
    [InlineData(2, "GRYB")]
    [InlineData(3, "YBGR")]
    [InlineData(4, "BYRG")]
    [InlineData(5, "RBGY")]
    [InlineData(6, "BRYG")]
    [InlineData(7, "YGBR")]
    [InlineData(8, "GYRB")]
    public void APhotoIsTurnedAsItWasTaken(byte orientation, string corners)
    {
        var jpeg = Encode(Quarters(600, 400), SKEncodedImageFormat.Jpeg);
        // An APP1 segment after the start marker: TIFF with the one tag.
        byte[] exif = [.. "Exif\0\0MM\0*"u8, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, orientation, 0, 0, 0, 0, 0, 0];
        var length = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(length, (ushort)(exif.Length + 2));
        var photo = Write("photo.jpg", [.. jpeg[..2], 0xFF, 0xE1, .. length, .. exif, .. jpeg[2..]]);
        Assert.Equal(corners, Corners(SquarePicture.Make(photo, 96)!, 96));
    }

    [Fact]
    public void WhatIsNoPictureIsNone()
    {
        Assert.Null(SquarePicture.Make(Path.Combine(_folder.FullName, "none"), 96));
        Assert.Null(SquarePicture.Make(_folder.FullName, 96));
        Assert.Null(SquarePicture.Make(Write("empty", []), 96));
        Assert.Null(SquarePicture.Make(Write("text", "not a picture"u8.ToArray()), 96));
        Assert.Null(SquarePicture.Make("/dev/zero", 96));

        // One that says it is huge: its size is in the header, after the first 16 bytes.
        var png = Encode(Quarters(8, 8), SKEncodedImageFormat.Png);
        BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(16), 60000);
        BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(20), 60000);
        Assert.Null(SquarePicture.Make(Write("huge", png), 96));
    }

    [Fact]
    public async Task APipeIsNotWaitedFor()
    {
        var pipe = Path.Combine(_folder.FullName, "pipe");
        using (var make = Process.Start("mkfifo", [pipe]))
            await make.WaitForExitAsync(TestContext.Current.CancellationToken);
        var link = Path.Combine(_folder.FullName, "link");
        File.CreateSymbolicLink(link, pipe);
        foreach (var file in new[] { pipe, link })
            Assert.Null(await Task.Run(() => SquarePicture.Make(file, 96), TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
    }
}
