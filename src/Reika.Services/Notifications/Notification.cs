// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Services.Notifications;

/// <summary>How urgent a notification is (the <c>urgency</c> hint).</summary>
public enum NotificationUrgency
{
    /// <summary>Background information.</summary>
    Low,

    /// <summary>Most notifications.</summary>
    Normal,

    /// <summary>Stays until dismissed, and shows during Do not disturb.</summary>
    Critical,
}

/// <summary>Why a notification closed, as the specification numbers it.</summary>
public enum NotificationCloseReason : uint
{
    /// <summary>Its time ran out.</summary>
    Expired = 1,

    /// <summary>The user dismissed it.</summary>
    Dismissed = 2,

    /// <summary>Its program closed it (<c>CloseNotification</c>).</summary>
    Closed = 3,

    /// <summary>Anything else, such as the server ending.</summary>
    Undefined = 4,
}

/// <summary>A button of a notification: the key sent back, and its label.</summary>
public sealed record NotificationAction(string Key, string Label);

/// <summary>
/// A picture sent with a notification (the <c>image-data</c> hint): rows of
/// 8-bit RGB or RGBA pixels. Only consistent pictures are kept.
/// </summary>
public sealed record NotificationImage(int Width, int Height, int RowStride, bool HasAlpha, byte[] Data)
{
    /// <summary>The largest side accepted.</summary>
    public const int MaxSide = 4096;

    /// <summary>Bytes per pixel: 4 with alpha, 3 without.</summary>
    public int Channels => HasAlpha ? 4 : 3;
}

/// <summary>A notification as a program sent it, with its hints read.</summary>
public sealed record Notification
{
    /// <summary>The server's number for it; a replacement keeps it.</summary>
    public required uint Id { get; init; }

    /// <summary>The program's name, as it gave it (may be empty).</summary>
    public string AppName { get; init; } = "";

    /// <summary>An icon name, a file path, or a <c>file://</c> URI (may be empty).</summary>
    public string AppIcon { get; init; } = "";

    /// <summary>The title, plain text.</summary>
    public string Summary { get; init; } = "";

    /// <summary>The body, with the markup the specification allows (see <see cref="NotificationMarkup"/>).</summary>
    public string Body { get; init; } = "";

    /// <summary>The buttons, without the default action.</summary>
    public IReadOnlyList<NotificationAction> Actions { get; init; } = [];

    /// <summary>Whether a click on the notification itself invokes the <c>default</c> action.</summary>
    public bool HasDefaultAction { get; init; }

    /// <summary>How urgent it is.</summary>
    public NotificationUrgency Urgency { get; init; } = NotificationUrgency.Normal;

    /// <summary>The <c>category</c> hint (<c>email.arrived</c>), or empty.</summary>
    public string Category { get; init; } = "";

    /// <summary>The program's desktop entry without <c>.desktop</c> (<c>firefox</c>), or empty.</summary>
    public string DesktopEntry { get; init; } = "";

    /// <summary>A picture sent with it, if any and valid.</summary>
    public NotificationImage? Image { get; init; }

    /// <summary>A picture's path or URI (<c>image-path</c>), or empty.</summary>
    public string ImagePath { get; init; } = "";

    /// <summary>Stays after an action was invoked (<c>resident</c>).</summary>
    public bool Resident { get; init; }

    /// <summary>Not kept in the history (<c>transient</c>).</summary>
    public bool Transient { get; init; }

    /// <summary>A level, 0 to 100, for progress or volume (<c>value</c>), if sent.</summary>
    public int? Value { get; init; }

    /// <summary>
    /// The program's own time limit: null for the server's default, zero
    /// for never.
    /// </summary>
    public TimeSpan? ExpireTimeout { get; init; }

    /// <summary>The bus name of the program that sent it.</summary>
    public string Sender { get; init; } = "";

    /// <summary>When it came (or was last replaced), in UTC.</summary>
    public DateTime Received { get; init; }
}

/// <summary>A notification came: new, or replacing one with the same <see cref="Notification.Id"/>.</summary>
public sealed class NotificationEventArgs(Notification notification, bool replaces) : EventArgs
{
    /// <summary>The notification.</summary>
    public Notification Notification { get; } = notification;

    /// <summary>Whether it replaces one that is still open.</summary>
    public bool Replaces { get; } = replaces;
}
