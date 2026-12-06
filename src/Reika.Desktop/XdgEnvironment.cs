// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Desktop;

/// <summary>
/// The XDG folders and names this library reads, taken from the process
/// environment or given (tests).
/// </summary>
public sealed record XdgEnvironment
{
    /// <summary><c>XDG_DATA_HOME</c>, or <c>~/.local/share</c>.</summary>
    public required string DataHome { get; init; }

    /// <summary><c>XDG_DATA_DIRS</c>, or <c>/usr/local/share:/usr/share</c>.</summary>
    public required IReadOnlyList<string> DataDirs { get; init; }

    /// <summary><c>XDG_CURRENT_DESKTOP</c>'s names.</summary>
    public IReadOnlyList<string> CurrentDesktops { get; init; } = [];

    /// <summary><c>PATH</c>'s folders.</summary>
    public IReadOnlyList<string> Path { get; init; } = [];

    /// <summary>The home folder.</summary>
    public string Home { get; init; } = "";

    /// <summary>Data folders in order of priority: the home one first.</summary>
    public IEnumerable<string> AllDataDirs => DataDirs.Prepend(DataHome);

    /// <summary>Whether this is a Reika session (<c>XDG_CURRENT_DESKTOP</c> names Reika).</summary>
    public bool IsReika => CurrentDesktops.Contains("Reika");

    /// <summary>From the process environment.</summary>
    public static XdgEnvironment FromProcess()
    {
        var home = Environment.GetEnvironmentVariable("HOME") is { Length: > 0 } h
            ? h : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new XdgEnvironment
        {
            Home = home,
            DataHome = Absolute(Environment.GetEnvironmentVariable("XDG_DATA_HOME")) ?? System.IO.Path.Join(home, ".local/share"),
            DataDirs = Folders(Environment.GetEnvironmentVariable("XDG_DATA_DIRS")) is { Count: > 0 } dirs
                ? dirs : ["/usr/local/share", "/usr/share"],
            CurrentDesktops = (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "")
                .Split(':', StringSplitOptions.RemoveEmptyEntries),
            Path = Folders(Environment.GetEnvironmentVariable("PATH")),
        };
    }

    /// <summary>Finds a program as a shell would: a path as it is, a name in <see cref="Path"/>.</summary>
    public string? FindProgram(string program)
    {
        if (program.Contains('/'))
            return IsExecutable(program) ? program : null;
        foreach (var dir in Path)
        {
            var candidate = System.IO.Path.Join(dir, program);
            if (IsExecutable(candidate))
                return candidate;
        }
        return null;
    }

    static bool IsExecutable(string path)
    {
        try
        {
            return !OperatingSystem.IsWindows() && File.Exists(path)
                && (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    static string? Absolute(string? path) => path is { Length: > 0 } && path[0] == '/' ? path : null;

    // Relative entries are invalid in XDG lists and skipped.
    static List<string> Folders(string? value)
        => (value ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries).Where(p => p[0] == '/').ToList();
}
