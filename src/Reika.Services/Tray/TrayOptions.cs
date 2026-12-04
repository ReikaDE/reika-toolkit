// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Services.Tray;

/// <summary>
/// How long the tray waits, by who is waiting: a person for a menu (about
/// 2 s), nobody for an item's state (about 10 s, then retries with backoff).
/// The defaults are the ones the tray was tested with.
/// </summary>
public sealed record TrayOptions
{
    /// <summary>A menu, from asking for it to having it (AboutToShow and GetLayout).</summary>
    public TimeSpan MenuTimeout { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>The part of <see cref="MenuTimeout"/> that AboutToShow may take.</summary>
    public TimeSpan AboutToShowTimeout { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>A click: Activate, SecondaryActivate, Scroll, ContextMenu, and menu events.</summary>
    public TimeSpan CallTimeout { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>An item's properties.</summary>
    public TimeSpan PropertiesTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The first wait before asking again for properties that did not come; it doubles.</summary>
    public TimeSpan FirstRetry { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>The longest wait between retries.</summary>
    public TimeSpan LongestRetry { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Change signals within this time make one refresh.</summary>
    public TimeSpan Coalesce { get; init; } = TimeSpan.FromMilliseconds(200);
}
