// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Config;

/// <summary>A layer that could not be used. Keep the previous settings when loading fails.</summary>
public sealed class ConfigException : Exception
{
    internal ConfigException(string? path, int? line, int? column, string message)
        : base(Format(path, line, column, message))
    {
        FilePath = path;
        Line = line;
        Column = column;
        Reason = message;
    }

    /// <summary>The file; <c>null</c> for the built-in defaults.</summary>
    public string? FilePath { get; }

    /// <summary>The 1-based line, when known.</summary>
    public int? Line { get; }

    /// <summary>The 1-based column, when known.</summary>
    public int? Column { get; }

    /// <summary>What is wrong, without the place.</summary>
    public string Reason { get; }

    static string Format(string? path, int? line, int? column, string message)
    {
        var place = path ?? "built-in defaults";
        if (line is { } l)
            place += column is { } c ? $":{l}:{c}" : $":{l}";
        return $"{place}: {message}";
    }
}
