// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Diagnostics;

namespace Reika.Desktop;

/// <summary>
/// Starts applications. In a Reika session with <c>reika-session</c>
/// installed, each one goes through <c>reika-session run --</c>, which
/// gives it a systemd scope of its own.
/// </summary>
public sealed class Launcher
{
    readonly XdgEnvironment _environment;

    /// <summary>A launcher for an environment.</summary>
    public Launcher(XdgEnvironment environment) => _environment = environment;

    /// <summary>The terminal for <c>Terminal=true</c> entries, with the flag before the command.</summary>
    public IReadOnlyList<string> Terminal { get; init; } = ["alacritty", "-e"];

    /// <summary>The full command line for an entry and files or URLs, wrapper included. <c>null</c> when its Exec is malformed.</summary>
    public IReadOnlyList<string>? CommandLine(DesktopEntry entry, IReadOnlyList<string>? files = null)
    {
        var args = Exec.Arguments(entry.Exec, files, entry.Icon, entry.Name.Value, entry.Path);
        if (args is null)
            return null;
        if (entry.Terminal)
            args = [.. Terminal, .. args];
        return Wrap(args);
    }

    /// <summary>A command with the session's wrapper, when there is one.</summary>
    public IReadOnlyList<string> Wrap(IReadOnlyList<string> args)
        => _environment.IsReika && _environment.FindProgram("reika-session") is { } session
            ? [session, "run", "--", .. args]
            : args;

    /// <summary>Starts an entry. False when it could not be started.</summary>
    public bool Launch(DesktopEntry entry, IReadOnlyList<string>? files = null)
    {
        var line = CommandLine(entry, files);
        if (line is null)
            return false;
        var dir = entry.WorkingDirectory is { } d && Directory.Exists(d) ? d : _environment.Home;
        return Start(line, dir);
    }

    /// <summary>Starts a command line as it is, wrapped.</summary>
    public bool Run(IReadOnlyList<string> args, string? workingDirectory = null)
        => args.Count > 0 && Start(Wrap(args), workingDirectory ?? _environment.Home);

    static bool Start(IReadOnlyList<string> line, string dir)
    {
        var info = new ProcessStartInfo(line[0])
        {
            UseShellExecute = false,
            WorkingDirectory = dir,
        };
        foreach (var a in line.Skip(1))
            info.ArgumentList.Add(a);
        // Not the shell's own activation token or startup ID.
        info.Environment.Remove("XDG_ACTIVATION_TOKEN");
        info.Environment.Remove("DESKTOP_STARTUP_ID");
        try
        {
            using var process = Process.Start(info);
            return process is not null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
