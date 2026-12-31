// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace Reika.UI.Controls;

/// <summary>
/// A user, as the design's <c>rk-avatar</c>: their picture, or the first
/// letter of their name in magenta. The letter is there at once, and stays
/// when there is no picture or it cannot be read, so nothing waits for it:
/// the picture is read off the UI thread each time the control is shown.
/// </summary>
public class Avatar : ChamferBorder
{
    readonly TextBlock _letter;
    readonly Image _image = new() { Stretch = Stretch.UniformToFill };
    readonly int _pixels;
    Func<string?> _find = static () => null;
    int _loading;

    /// <param name="size">Its width and height.</param>
    /// <param name="fontSize">The letter's size.</param>
    /// <param name="shown">The user's name, as shown.</param>
    public Avatar(double size, double fontSize, string shown)
    {
        Width = Height = size;
        // Sharp at a scale of 2 as well.
        _pixels = (int)Math.Ceiling(size * 2);
        EdgeThickness = 1;
        _letter = new TextBlock
        {
            Text = LetterOf(shown),
            FontSize = fontSize,
            // Its own, as a page sets one for its text.
            LineHeight = Math.Ceiling(fontSize * 1.25),
            FontWeight = FontWeight.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        }.AsData();
        RenderOptions.SetBitmapInterpolationMode(_image, BitmapInterpolationMode.HighQuality);
        Bind(BackgroundProperty, this.GetResourceObservable("Reika.Brush.Surface300"));
        Bind(EdgeBrushProperty, this.GetResourceObservable("Reika.Brush.Magenta"));
        _letter.Bind(TextBlock.ForegroundProperty, _letter.GetResourceObservable("Reika.Brush.Magenta"));
        Child = _letter;
    }

    /// <summary>The user's name; its first letter shows without a picture.</summary>
    public string Shown { set => _letter.Text = LetterOf(value); }

    /// <summary>Whether a picture is shown, not the letter.</summary>
    public bool HasPicture => Child == _image;

    /// <summary>Shows this file's picture, or the letter for null.</summary>
    public void Show(string? file)
    {
        _find = () => file;
        Load();
    }

    /// <summary>Shows the picture that the user chose (<see cref="UserPicture"/>), and looks again each time it is shown.</summary>
    public void ShowUser(string login)
    {
        _find = () => UserPicture.Find(login);
        Load();
    }

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Load();
    }

    /// <inheritdoc/>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _loading++;
    }

    async void Load()
    {
        if (!this.IsAttachedToVisualTree())
            return;
        var loading = ++_loading;
        var find = _find;
        var bitmap = await Task.Run(() =>
        {
            try
            {
                if (find() is not { } file || SquarePicture.Make(file, _pixels) is not { } png)
                    return null;
                using var stream = new MemoryStream(png);
                return new Bitmap(stream);
            }
            catch (Exception)
            {
                // Whatever is wrong with a picture, the letter is enough.
                return null;
            }
        });
        if (loading != _loading)
            return;
        _image.Source = bitmap;
        Child = bitmap is null ? _letter : _image;
    }

    static string LetterOf(string shown) =>
        shown.Length == 0 ? "?" : StringInfo.GetNextTextElement(shown).ToUpper(CultureInfo.CurrentCulture);
}

/// <summary>Where a user's picture is.</summary>
public static class UserPicture
{
    /// <summary>
    /// The picture's file, or null. Where accountsservice keeps it, and
    /// where programs put it before: read directly, so the lock screen needs
    /// no service. <c>REIKA_USER_PICTURE</c> names another file, or none if
    /// it is empty; tests use it, so that no real picture gets into theirs.
    /// </summary>
    public static string? Find(string login)
    {
        ArgumentNullException.ThrowIfNull(login);
        if (Environment.GetEnvironmentVariable("REIKA_USER_PICTURE") is { } other)
            return File.Exists(other) ? other : null;
        if (login.Length == 0 || login.Contains('/', StringComparison.Ordinal))
            return null;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new[] { $"/var/lib/AccountsService/icons/{login}", Path.Combine(home, ".face") }.FirstOrDefault(File.Exists);
    }
}
