// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.UI.Controls;

/// <summary>
/// Reika's functional line glyphs: the ones a control cannot work without
/// (window controls, arrows, search, check, the power actions, status
/// signs, the devices applets list). On a 24-unit grid, drawn with a
/// 1.5-unit stroke, square caps, and mitred joins. Program and category
/// glyphs are not here: they come with Reika's icon set, under its own
/// license.
/// </summary>
public static class IconGlyphs
{
    /// <summary>Stroked path data, and filled path data where a glyph has a solid part.</summary>
    internal static readonly Dictionary<string, (string Stroke, string? Fill)> Paths = new(StringComparer.Ordinal)
    {
        ["close"] = ("M6 6l12 12M18 6L6 18", null),
        ["minimize"] = ("M6 17h12", null),
        ["maximize"] = ("M6 6h12v12H6z", null),
        ["arrow"] = ("M4 12h15M13 6l6 6-6 6", null),
        ["chevron"] = ("M6 9l6 6 6-6", null),
        ["check"] = ("M4 12.5l5 5L20 6.5", null),
        ["search"] = ("M4 10.5a6.5 6.5 0 1 0 13 0a6.5 6.5 0 1 0 -13 0z M15.5 15.5L21 21", null),
        ["power"] = ("M7 6.5a8 8 0 1 0 10 0 M12 3v9", null),
        ["restart"] = ("M20 12a8 8 0 1 1-2.4-5.7 M20 4v5h-5", null),
        ["moon"] = ("M20 14.5A8.5 8.5 0 0 1 9.5 4a8.5 8.5 0 1 0 10.5 10.5z", null),
        ["logout"] = ("M10 4H4v16h6 M15 8l4 4-4 4M9 12h10", null),
        ["lock"] = ("M5 11h14v10H5z M8 11V8a4 4 0 0 1 8 0v3", null),
        ["user"] = ("M8 8a4 4 0 1 0 8 0a4 4 0 1 0 -8 0z M4 21a8 8 0 0 1 16 0", null),
        ["users"] = ("M5.5 8a3.5 3.5 0 1 0 7 0a3.5 3.5 0 1 0 -7 0z M2.5 20a6.5 6.5 0 0 1 13 0 M15 4.8a3.5 3.5 0 0 1 0 6.4M18 14a6.5 6.5 0 0 1 3.5 6", null),
        ["warning"] = ("M12 3l10 18H2z M12 10v5M11 17.5h2v2h-2z", null),
        ["info"] = ("M3 12a9 9 0 1 0 18 0a9 9 0 1 0 -18 0z M12 11v6M11 7h2v2h-2z", null),
        ["key"] = ("M3.5 15.5a4 4 0 1 0 8 0a4 4 0 1 0 -8 0z M10.5 12.5L20 3M15.5 7.5l3 3M13 10l2 2", null),
        ["fingerprint"] = ("M12 11v3.5a10 10 0 0 1-1.4 5 M9 15v-4a3 3 0 0 1 6 0v3.5a14 14 0 0 1-1.2 6 M6 17v-6a6 6 0 0 1 12 0v3.5a18 18 0 0 1-.7 4.5 M3 14v-3a9 9 0 0 1 13.5-7.8 M19.5 6a9 9 0 0 1 1.5 5v4", null),
        ["shield"] = ("M12 2.5l8 3v6.5c0 4.5-3.4 8-8 9.5-4.6-1.5-8-5-8-9.5V5.5z M8.5 12l2.5 2.5 4.5-5", null),
        ["window"] = ("M3 4h18v16H3z M3 8h18", null),
        ["settings"] = ("M4 6h9M17 6h3M4 12h3M11 12h9M4 18h11M19 18h1 M13 4v4h4V4zM7 10v4h4v-4zM15 16v4h4v-4z", null),
        // The tray's overflow popup: its title icon, and the action that keeps it open.
        ["apps"] = ("M4 6h16M4 12h16M4 18h16", null),
        ["pin"] = ("M9 3h6l-1 6 3 3H7l3-3z M12 12v9", null),
        // The calendar: its title icon, and the month buttons.
        ["clock"] = ("M12 3a9 9 0 1 1 0 18a9 9 0 1 1 0-18z M12 7v5l3 2", null),
        ["prev"] = ("M19 5L9 12l10 7z M6 5v14", null),
        ["next"] = ("M5 5l10 7-10 7z M18 5v14", null),
        // Notifications and the on-screen display: status signs.
        ["bell"] = ("M6 16v-5a6 6 0 0 1 12 0v5l2 2H4z M10 21h4", null),
        ["volume"] = ("M4 9h4l5-4v14l-5-4H4z M16 9a4 4 0 0 1 0 6M18.5 6.5a8 8 0 0 1 0 11", null),
        ["mute"] = ("M4 9h4l5-4v14l-5-4H4z M16.5 9.5l5 5M21.5 9.5l-5 5", null),
        ["mic"] = ("M9 3h6v10H9z M5 11a7 7 0 0 0 14 0M12 18v3M8 21h8", null),
        ["brightness"] = ("M8 12a4 4 0 1 0 8 0a4 4 0 1 0 -8 0z M12 2v2.5M12 19.5V22M2 12h2.5M19.5 12H22M4.9 4.9l1.8 1.8M17.3 17.3l1.8 1.8M4.9 19.1l1.8-1.8M17.3 6.7l1.8-1.8", null),
        ["grid"] = ("M4 4h6.5v6.5H4z M13.5 4H20v6.5h-6.5z M4 13.5h6.5V20H4z M13.5 13.5H20V20h-6.5z", null),
        ["battery"] = ("M2 7h18v10H2z M22 10v4", "M5 10h8v4H5z"),
        ["keyboard"] = ("M2 6h20v12H2z M6 10h.01M10 10h.01M14 10h.01M18 10h.01M7 14h10", null),
        ["display"] = ("M3 4h18v12H3z M8 20h8", null),
        ["panel"] = ("M3 4h18v16H3z M3 16h18", null),
        ["globe"] = ("M12 3a9 9 0 1 1 0 18a9 9 0 1 1 0-18z M3 12h18 M12 3c-2.5 2.5-3.5 5.5-3.5 9s1 6.5 3.5 9 M12 3c2.5 2.5 3.5 5.5 3.5 9s-1 6.5-3.5 9", null),
        // Networks: the signal in four steps, and the ways to have none.
        ["wifi"] = ("M2 9a15 15 0 0 1 20 0M5 12.5a10 10 0 0 1 14 0M8.5 16a5 5 0 0 1 7 0 M11 19h2v2h-2z", null),
        ["wifi-3"] = ("M5 12.5a10 10 0 0 1 14 0M8.5 16a5 5 0 0 1 7 0 M11 19h2v2h-2z", null),
        ["wifi-2"] = ("M8.5 16a5 5 0 0 1 7 0 M11 19h2v2h-2z", null),
        ["wifi-1"] = ("M11 19h2v2h-2z", null),
        ["wifi-off"] = ("M2 9a15 15 0 0 1 7-4M14 4.6a15 15 0 0 1 8 4.4M5 12.5a10 10 0 0 1 5-2.7M11 19h2v2h-2z M4 3l16 18", null),
        ["wired"] = ("M4 5h16v11h-4v3H8v-3H4z M8 5v4M12 5v4M16 5v4", null),
        ["airplane"] = ("M12 2.5L10.5 5v5L3 14.5v2l7.5-2V18L8 20v1.5l4-1 4 1V20l-2.5-2v-3.5l7.5 2v-2L13.5 10V5z", null),
        // Bluetooth, and its devices.
        ["bluetooth"] = ("M6.5 7.5l10 9-4.5 4.5V3l4.5 4.5-10 9", null),
        ["bluetooth-off"] = ("M12 3v6.5M12 14.5V21l4.5-4.5-2.2-2 M12 3l4.5 4.5-2.2 2 M6.5 7.5l3.5 3.2M6.5 16.5l3.5-3.2 M4 4l16 16", null),
        ["screens"] = ("M2 5h11v8H2zM15 8h7v10h-7z M5 17h5M7.5 13v4", null),
        ["mouse"] = ("M6 9a6 6 0 0 1 12 0v6a6 6 0 0 1-12 0z M12 5v4", null),
        ["headphones"] = ("M4 15v-3a8 8 0 0 1 16 0v3 M3 14h4v7H3zM17 14h4v7h-4z", null),
        ["speaker"] = ("M6 2h12v20H6z M8.5 14.5a3.5 3.5 0 1 0 7 0a3.5 3.5 0 1 0 -7 0z M12 6.5h.01", null),
        ["phone"] = ("M7 2h10v20H7z M11 18h2", null),
        ["gamepad"] = ("M7 7h10a5 5 0 0 1 5 5v4a2.5 2.5 0 0 1-4.6 1.4L16 15H8l-1.4 2.4A2.5 2.5 0 0 1 2 16v-4a5 5 0 0 1 5-5z M8 9.5v3M6.5 11h3 M16 11h.01", null),
        ["tracks"] = ("M9 17.5V5l11-2v12.5 M4 17.5a2.5 2.5 0 1 0 5 0a2.5 2.5 0 1 0 -5 0z M15 15.5a2.5 2.5 0 1 0 5 0a2.5 2.5 0 1 0 -5 0z", null),
    };

    /// <summary>The glyph names.</summary>
    public static IReadOnlyCollection<string> Names => Paths.Keys;
}
