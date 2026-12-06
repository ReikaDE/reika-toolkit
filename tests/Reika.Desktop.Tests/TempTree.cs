// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Desktop.Tests;

/// <summary>A folder of files for one test, removed after it.</summary>
sealed class TempTree : IDisposable
{
    public TempTree() => Root = Directory.CreateTempSubdirectory("reika-desktop-").FullName;

    public string Root { get; }

    public string Write(string relative, string text = "")
    {
        var path = Path.Join(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    public string Program(string relative)
    {
        var path = Write(relative, "#!/bin/sh\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    public XdgEnvironment Environment(params string[] desktops) => new()
    {
        Home = Path.Join(Root, "home"),
        DataHome = Path.Join(Root, "home/.local/share"),
        DataDirs = [Path.Join(Root, "usr/local/share"), Path.Join(Root, "usr/share")],
        CurrentDesktops = desktops,
        Path = [Path.Join(Root, "bin")],
    };

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
