// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Tmds.DBus.Protocol;

namespace Reika.Services.Notifications;

/// <summary>
/// Reads what a program sent with <c>Notify</c>. Programs send hints with
/// the wrong types often enough (an urgency as an int, a flag as a
/// string): what can be read sensibly is, and the rest is ignored, never an
/// error.
/// </summary>
static class NotificationHints
{
    public static Notification Read(uint id, string sender, string appName, string appIcon, string summary, string body,
        string[] actions, IReadOnlyDictionary<string, VariantValue> hints, int expireTimeout, DateTime received)
    {
        var buttons = new List<NotificationAction>();
        var hasDefault = false;
        // Pairs of key and label; an odd one at the end is dropped.
        for (var i = 0; i + 1 < actions.Length; i += 2)
        {
            if (actions[i] == "default")
                hasDefault = true;
            else if (actions[i].Length > 0 && buttons.All(b => b.Key != actions[i]))
                buttons.Add(new NotificationAction(actions[i], actions[i + 1]));
        }
        var entry = String(hints, "desktop-entry");
        if (entry.EndsWith(".desktop", StringComparison.Ordinal))
            entry = entry[..^".desktop".Length];
        var value = Integer(hints, "value");
        return new Notification
        {
            Id = id,
            Sender = sender,
            AppName = appName,
            AppIcon = appIcon,
            Summary = summary,
            Body = body,
            Actions = buttons,
            HasDefaultAction = hasDefault,
            Urgency = Integer(hints, "urgency") switch
            {
                0 => NotificationUrgency.Low,
                2 => NotificationUrgency.Critical,
                _ => NotificationUrgency.Normal,
            },
            Category = String(hints, "category"),
            DesktopEntry = entry,
            Image = Image(hints, "image-data") ?? Image(hints, "image_data") ?? Image(hints, "icon_data"),
            ImagePath = String(hints, "image-path") is { Length: > 0 } path ? path : String(hints, "image_path"),
            Resident = Flag(hints, "resident"),
            Transient = Flag(hints, "transient"),
            Value = value is { } v ? (int)Math.Clamp(v, 0, 100) : null,
            ExpireTimeout = expireTimeout switch
            {
                < 0 => null,
                0 => TimeSpan.Zero,
                _ => TimeSpan.FromMilliseconds(expireTimeout),
            },
            Received = received,
        };
    }

    /// <summary>The <c>x-canonical-private-synchronous</c> tag: a later one with the same tag replaces it.</summary>
    public static string Synchronous(IReadOnlyDictionary<string, VariantValue> hints) =>
        String(hints, "x-canonical-private-synchronous") is { Length: > 0 } tag ? tag : String(hints, "synchronous");

    static VariantValue? Get(IReadOnlyDictionary<string, VariantValue> hints, string key)
    {
        if (!hints.TryGetValue(key, out var value))
            return null;
        // A variant inside the variant, as some bindings send.
        for (var depth = 0; value.Type == VariantValueType.Variant && depth < 4; depth++)
            value = value.GetVariantValue();
        return value;
    }

    static string String(IReadOnlyDictionary<string, VariantValue> hints, string key) =>
        Get(hints, key) is { Type: VariantValueType.String } v ? v.GetString() : "";

    static long? Integer(IReadOnlyDictionary<string, VariantValue> hints, string key) => Get(hints, key) switch
    {
        { Type: VariantValueType.Byte } v => v.GetByte(),
        { Type: VariantValueType.Int16 } v => v.GetInt16(),
        { Type: VariantValueType.UInt16 } v => v.GetUInt16(),
        { Type: VariantValueType.Int32 } v => v.GetInt32(),
        { Type: VariantValueType.UInt32 } v => v.GetUInt32(),
        { Type: VariantValueType.Int64 } v => v.GetInt64(),
        { Type: VariantValueType.UInt64 } v => (long)Math.Min(v.GetUInt64(), long.MaxValue),
        { Type: VariantValueType.String } v when long.TryParse(v.GetString(), out var n) => n,
        _ => null,
    };

    static bool Flag(IReadOnlyDictionary<string, VariantValue> hints, string key) => Get(hints, key) switch
    {
        { Type: VariantValueType.Bool } v => v.GetBool(),
        { Type: VariantValueType.String } v => v.GetString() is "true" or "1",
        not null => Integer(hints, key) is > 0,
        _ => false,
    };

    /// <summary>The <c>(iiibiiay)</c> picture: width, height, row stride, alpha, bits per sample, channels, pixels.</summary>
    static NotificationImage? Image(IReadOnlyDictionary<string, VariantValue> hints, string key)
    {
        try
        {
            if (Get(hints, key) is not { Type: VariantValueType.Struct, Count: 7 } s)
                return null;
            int width = s.GetItem(0).GetInt32(), height = s.GetItem(1).GetInt32(), stride = s.GetItem(2).GetInt32();
            bool alpha = s.GetItem(3).GetBool();
            int bits = s.GetItem(4).GetInt32(), channels = s.GetItem(5).GetInt32();
            var data = s.GetItem(6).GetArray<byte>();
            if (bits != 8 || channels != (alpha ? 4 : 3)
                || width is <= 0 or > NotificationImage.MaxSide || height is <= 0 or > NotificationImage.MaxSide
                || stride < width * channels
                || (long)stride * (height - 1) + (long)width * channels > data.Length)
                return null;
            return new NotificationImage(width, height, stride, alpha, data);
        }
        catch (Exception e) when (e is InvalidOperationException or InvalidCastException or ArgumentException)
        {
            return null;
        }
    }
}
