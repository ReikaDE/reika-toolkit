// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using System.Reflection;

namespace Reika.UI.Tests;

/// <summary>
/// <c>reika-comp</c> headless, in folders of its own: its own runtime folder
/// (and so its own socket), state, settings, and cache, and no session bus,
/// so nothing it or a client starts reaches the user's session; nor the
/// machine's system bus, unless a test names one. Programs
/// run with core dumps off. <c>REIKA_COMP</c> names the compositor; by
/// default the release build in the <c>reika-comp</c> checkout beside this one.
/// </summary>
sealed class HeadlessCompositor : IDisposable
{
    const string Socket = "wayland-reika-test";
    readonly string _root;
    readonly Process _process;

    HeadlessCompositor(string program, string root, IReadOnlyList<string> outputs, string? script, string? settings)
    {
        _root = root;
        if (settings is not null)
        {
            var folder = Path.Combine(root, "config", "reika", "comp");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "config.toml"), settings);
        }
        List<string> args = ["--backend", "headless", "--socket", Socket, "--no-xwayland"];
        foreach (var output in outputs.Count == 0 ? ["640x480"] : outputs)
            args.AddRange(["--output", output]);
        if (script is not null)
        {
            var path = Path.Combine(root, "script");
            File.WriteAllText(path, script);
            args.AddRange(["--script", path]);
        }
        _process = Start(program, args, client: false);
        // Its log is also in state/reika/comp.log. Unread pipes fill up and
        // stop the compositor.
        _process.OutputDataReceived += (_, _) => { };
        _process.ErrorDataReceived += (_, _) => { };
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
    }

    public static string? Program
    {
        get
        {
            var path = Environment.GetEnvironmentVariable("REIKA_COMP") ?? Metadata("Compositor");
            return File.Exists(path) ? Path.GetFullPath(path) : null;
        }
    }

    /// <summary>The socket's path, to connect from the test itself.</summary>
    public string SocketPath => Path.Combine(_root, "run", Socket);

    public static string Gallery => Path.GetFullPath(Metadata("Gallery"));

    static string Metadata(string key) =>
        typeof(HeadlessCompositor).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == key).Value!;

    /// <summary>
    /// Starts the compositor with these outputs (<c>WIDTHxHEIGHT</c>, with
    /// <c>*SCALE</c>), by default one at 640x480, running a script of its
    /// commands if given, with these settings (its <c>config.toml</c>).
    /// </summary>
    public static async Task<HeadlessCompositor> StartAsync(string program, string[]? outputs = null, string? script = null,
        string? settings = null)
    {
        var root = Directory.CreateTempSubdirectory("reika-test-").FullName;
        var comp = new HeadlessCompositor(program, root, outputs ?? [], script, settings);
        var socket = Path.Combine(root, "run", Socket);
        var deadline = Stopwatch.StartNew();
        while (!File.Exists(socket))
        {
            if (comp._process.HasExited || deadline.Elapsed > TimeSpan.FromSeconds(20))
            {
                comp.Dispose();
                throw new InvalidOperationException("reika-comp did not open its socket.");
            }
            await Task.Delay(50);
        }
        return comp;
    }

    /// <summary>
    /// Starts a program as a client of this compositor, with its standard
    /// output and error redirected: read both, or it stops once a pipe is full.
    /// </summary>
    /// <param name="program">The program.</param>
    /// <param name="args">Its arguments.</param>
    /// <param name="environment">Variables to set besides the compositor's.</param>
    public Process Start(string program, IEnumerable<string> args, IReadOnlyDictionary<string, string>? environment = null)
        => Start(program, args, client: true, environment);

    Process Start(string program, IEnumerable<string> args, bool client, IReadOnlyDictionary<string, string>? environment = null)
    {
        var info = new ProcessStartInfo
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        // A core limit of exactly 1 byte keeps the kernel from calling the
        // system's core dump handler.
        if (File.Exists("/usr/bin/prlimit"))
        {
            info.FileName = "/usr/bin/prlimit";
            info.ArgumentList.Add("--core=1:1");
            info.ArgumentList.Add("--");
            info.ArgumentList.Add(program);
        }
        else
        {
            info.FileName = program;
        }
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        var env = info.Environment;
        env.Remove("WAYLAND_DISPLAY");
        env.Remove("DISPLAY");
        env.Remove("WAYLAND_SOCKET");
        foreach (var (name, folder) in new[] { ("XDG_RUNTIME_DIR", "run"), ("XDG_STATE_HOME", "state"), ("XDG_CONFIG_HOME", "config"), ("XDG_CACHE_HOME", "cache") })
        {
            var path = Path.Combine(_root, folder);
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            env[name] = path;
        }
        env["DBUS_SESSION_BUS_ADDRESS"] = "unix:path=" + Path.Combine(_root, "no-bus");
        env["DBUS_SYSTEM_BUS_ADDRESS"] = "unix:path=" + Path.Combine(_root, "no-system-bus");
        // The letter, or a made-up picture: nobody's real one gets into a test's.
        env["REIKA_USER_PICTURE"] = Environment.GetEnvironmentVariable("REIKA_SHOTS_PICTURE") ?? "";
        if (client)
            env["WAYLAND_DISPLAY"] = Socket;
        foreach (var (name, value) in environment ?? new Dictionary<string, string>())
            env[name] = value;
        return Process.Start(info)!;
    }

    /// <summary>Ends the compositor at once, as a crash would.</summary>
    public void Kill()
    {
        _process.Kill();
        _process.WaitForExit();
    }

    public void Dispose()
    {
        if (!_process.HasExited)
            Kill();
        _process.Dispose();
        Directory.Delete(_root, recursive: true);
    }
}
