// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Text;

namespace Reika.Shell.Surfaces;

/// <summary>What was copied.</summary>
public enum ClipboardKind
{
    /// <summary>Text, perhaps with its formatting.</summary>
    Text,

    /// <summary>Files and folders; <see cref="ClipboardEntry.Text"/> has their paths, one on each line.</summary>
    Files,

    /// <summary>A picture.</summary>
    Picture,
}

/// <summary>
/// Something that was copied. It is not a record on purpose: nothing about
/// what it holds may reach a log by its <see cref="object.ToString"/>.
/// </summary>
public sealed class ClipboardEntry
{
    readonly IReadOnlyDictionary<string, byte[]> _data;

    internal ClipboardEntry(long id, ClipboardKind kind, string text, string? pictureType, IReadOnlyDictionary<string, byte[]> data)
    {
        Id = id;
        Kind = kind;
        Text = text;
        PictureType = pictureType;
        _data = data;
        Size = Encoding.UTF8.GetByteCount(text) + data.Values.Sum(d => (long)d.Length);
    }

    /// <summary>Its number, which stays when the same is copied again.</summary>
    public long Id { get; }

    /// <summary>What it is.</summary>
    public ClipboardKind Kind { get; }

    /// <summary>The text, or the paths; empty for a picture.</summary>
    public string Text { get; }

    /// <summary>The picture's MIME type, as <c>image/png</c>; null for others.</summary>
    public string? PictureType { get; }

    /// <summary>The picture's file; empty for others.</summary>
    public ReadOnlyMemory<byte> Picture => PictureType is null ? default : _data[PictureType];

    /// <summary>How many bytes it takes.</summary>
    public long Size { get; }

    /// <summary>The MIME types it can be pasted as.</summary>
    internal IEnumerable<string> Types =>
        Kind == ClipboardKind.Picture ? _data.Keys : ClipboardTypes.Text.Concat(_data.Keys).Distinct();

    /// <summary>What to send for a MIME type; null when it has none for it.</summary>
    internal byte[]? Data(string type)
    {
        if (_data.TryGetValue(type, out var data))
            return data;
        if (Kind == ClipboardKind.Picture || !ClipboardTypes.Text.Contains(type))
            return null;
        return Encoding.UTF8.GetBytes(Text);
    }

    /// <summary>Whether both are the same thing copied.</summary>
    internal bool IsSame(ClipboardEntry other) =>
        Kind == other.Kind && Text == other.Text && PictureType == other.PictureType && Picture.Span.SequenceEqual(other.Picture.Span);

    /// <summary>The same with another number.</summary>
    internal ClipboardEntry As(long id) => new(id, Kind, Text, PictureType, _data);
}

/// <summary>Which of the MIME types a program offers are kept, and what they make.</summary>
static class ClipboardTypes
{
    public const int LongestText = 1 << 20;
    public const int LargestPicture = 20 << 20;

    /// <summary>The names of plain text, the best first; X11 programs have their own.</summary>
    public static readonly string[] Text =
        ["text/plain;charset=utf-8", "text/plain;charset=UTF-8", "UTF8_STRING", "text/plain", "TEXT", "STRING"];

    /// <summary>The pictures kept, the best first: a program offers the same in several.</summary>
    static readonly string[] Pictures =
        ["image/png", "image/webp", "image/jpeg", "image/gif", "image/bmp", "image/x-bmp"];

    const string Html = "text/html";
    const string Files = "text/uri-list";

    /// <summary>
    /// Password managers mark with it what is not to be kept. (Its data
    /// says "secret"; no other value is in use.)
    /// </summary>
    const string Secret = "x-kde-passwordManagerHint";

    /// <summary>
    /// The types to read, each with the most bytes it may have, the main one
    /// first; none for a secret, and for what is neither text, files, nor a
    /// picture.
    /// </summary>
    public static IReadOnlyList<(string Type, int Limit)> Choose(IReadOnlyCollection<string> offered)
    {
        if (offered.Contains(Secret))
            return [];
        List<(string, int)> chosen = [];
        // Before the text that file managers offer beside them.
        if (offered.Contains(Files))
            chosen.Add((Files, LongestText));
        if (Text.FirstOrDefault(offered.Contains) is { } text)
            chosen.Add((text, LongestText));
        if (chosen.Count > 0)
        {
            // Office programs offer a picture of the text, too: not kept.
            if (offered.Contains(Html))
                chosen.Add((Html, LongestText));
        }
        else if (Pictures.FirstOrDefault(offered.Contains) is { } picture)
            chosen.Add((picture, LargestPicture));
        return chosen;
    }

    /// <summary>
    /// The entry of what was read; null when there is nothing to keep. What
    /// was too long, or did not come, is missing.
    /// </summary>
    public static ClipboardEntry? Entry(IReadOnlyDictionary<string, byte[]> data)
    {
        if (Pictures.FirstOrDefault(data.ContainsKey) is { } picture)
            return data[picture].Length > 0 ? new(0, ClipboardKind.Picture, "", picture, data) : null;
        var text = Text.FirstOrDefault(data.ContainsKey) is { } type ? Decode(data[type]) : null;
        if (data.TryGetValue(Files, out var list))
        {
            var lines = Decode(list).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Where(l => l[0] != '#').ToList();
            var paths = lines.Select(l => Uri.TryCreate(l, UriKind.Absolute, out var uri) && uri.IsFile ? uri.LocalPath : null).ToList();
            if (paths.Count > 0 && paths.All(p => p is not null))
                return new(0, ClipboardKind.Files, string.Join('\n', paths), null, Without(data, Text));
            text ??= string.Join('\n', lines);
        }
        return string.IsNullOrWhiteSpace(text) ? null : new(0, ClipboardKind.Text, text, null, Without(data, Text));
    }

    /// <summary>Plain text is sent from the entry's text, whatever its type's name was.</summary>
    static Dictionary<string, byte[]> Without(IReadOnlyDictionary<string, byte[]> data, string[] types) =>
        data.Where(d => !types.Contains(d.Key)).ToDictionary(d => d.Key, d => d.Value);

    // Some programs send the zero at the end of a C string.
    static string Decode(byte[] data) => Encoding.UTF8.GetString(data).TrimEnd('\0');
}

/// <summary>
/// What was copied, the latest first: at most <see cref="Most"/> entries of
/// <see cref="MostBytes"/> together. It is only in memory. Not thread-safe.
/// </summary>
sealed class ClipboardHistory
{
    public const int Most = 50;
    public const long MostBytes = 100 << 20;

    readonly List<ClipboardEntry> _entries = [];
    long _lastId;

    public IReadOnlyList<ClipboardEntry> Entries => _entries;

    /// <summary>Puts an entry first. The same thing from before moves up instead, with its number.</summary>
    public ClipboardEntry Add(ClipboardEntry entry)
    {
        var same = _entries.FindIndex(e => e.IsSame(entry));
        var id = same >= 0 ? _entries[same].Id : ++_lastId;
        if (same >= 0)
            _entries.RemoveAt(same);
        entry = entry.As(id);
        _entries.Insert(0, entry);
        while (_entries.Count > Most || (_entries.Count > 1 && _entries.Sum(e => e.Size) > MostBytes))
            _entries.RemoveAt(_entries.Count - 1);
        return entry;
    }

    public ClipboardEntry? Find(long id) => _entries.Find(e => e.Id == id);

    public bool Remove(long id) => _entries.RemoveAll(e => e.Id == id) > 0;

    public void Clear() => _entries.Clear();
}
