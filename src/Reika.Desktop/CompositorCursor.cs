// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Globalization;
using Reika.Config;

namespace Reika.Desktop;

/// <summary>
/// The cursor the user chose in the compositor's settings (<c>[cursor]</c>
/// in <c>comp/config.toml</c>): its theme, and its size in logical pixels.
/// Null where the settings leave it to the session (an empty theme, size 0)
/// or cannot be read.
/// </summary>
public sealed record CompositorCursor(string? Theme, int? Size)
{
    /// <summary>Reads the settings, from these layers or the compositor's standard ones.</summary>
    public static CompositorCursor Read(ConfigLayers? layers = null)
    {
        try
        {
            var schema = new ConfigSchema("[cursor]\ntheme = \"\"\nsize = 0\n", 1, []) { CheckTypes = false };
            var settings = ConfigLoader.Load(schema, layers ?? Layers);
            var theme = settings.TryGet<string>("cursor.theme", out var t) && t.Length > 0 ? t : null;
            int? size = settings.TryGet<long>("cursor.size", out var s) && s is > 0 and <= 1024 ? (int)s : null;
            return new(theme, size);
        }
        catch (ConfigException)
        {
            // A file with a mistake: nothing is known.
            return new(null, null);
        }
    }

    /// <summary>The compositor's standard layers.</summary>
    public static ConfigLayers Layers => ConfigLayers.Standard("comp", "config.toml");

    /// <summary>What the compositor gives the programs it starts: <c>XCURSOR_THEME</c> and <c>XCURSOR_SIZE</c>, only those set.</summary>
    public IReadOnlyDictionary<string, string> Variables
    {
        get
        {
            Dictionary<string, string> variables = [];
            if (Theme is { } theme)
                variables["XCURSOR_THEME"] = theme;
            if (Size is { } size)
                variables["XCURSOR_SIZE"] = size.ToString(CultureInfo.InvariantCulture);
            return variables;
        }
    }
}
