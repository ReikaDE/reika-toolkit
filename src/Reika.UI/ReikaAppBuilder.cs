// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;

namespace Reika.UI;

/// <summary>How every Reika program starts.</summary>
public static class ReikaAppBuilder
{
    /// <summary>
    /// Uses Reika's Wayland backend, Skia, and HarfBuzz, with the toolkit's
    /// rules: the program does not reconnect to a compositor, and exits with
    /// status 0 when the compositor goes away (the session starts it again
    /// with the next compositor). HarfBuzzSharp is opened first, so that its
    /// calls stay inside it (see <see cref="OwnHarfBuzz"/>).
    /// </summary>
    /// <param name="builder">The application builder.</param>
    /// <param name="appId">The Wayland app ID; the entry assembly's name when null.</param>
    public static AppBuilder UseReika(this AppBuilder builder, string? appId = null)
    {
        OwnHarfBuzz.Load();
        var options = new WaylandPlatformOptions { EnableReconnects = false };
        if (appId is not null)
            options.AppId = appId;
        return builder
            .UseWayland()
            .UseSkia()
            .UseHarfBuzz()
            .With(options)
            .AfterSetup(_ =>
            {
                CompositorLoss.Watch();
                TextAudit.StartIfAsked();
            });
    }
}
