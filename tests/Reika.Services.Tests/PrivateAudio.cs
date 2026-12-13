// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Diagnostics;

namespace Reika.Services.Tests;

/// <summary>
/// PipeWire, its Pulse server, and WirePlumber of the tests' own, in a
/// runtime folder of their own and with every device monitor off: no sound
/// card, Bluetooth, or camera is opened, and the session's audio server is
/// never reached. Devices are null sinks made with <c>pactl</c>.
/// </summary>
sealed class PrivateAudio : IAsyncDisposable
{
    const string Monitors = """
        wireplumber.profiles = {
          main = {
            monitor.alsa = disabled
            monitor.alsa-midi = disabled
            monitor.bluez = disabled
            monitor.bluez.seat-monitoring = disabled
            monitor.v4l2 = disabled
            monitor.libcamera = disabled
            support.dbus = disabled
            support.reserve-device = disabled
            support.portal-permissionstore = disabled
            support.logind = disabled
          }
        }
        """;

    readonly string _folder;
    readonly Dictionary<string, Process> _processes = [];

    PrivateAudio(string folder) => _folder = folder;

    /// <summary>The Pulse server's address, for <c>AudioMixer</c>.</summary>
    public string Server => $"unix:{Path.Combine(_folder, "run", "pulse", "native")}";

    public static bool Available => new[] { "/usr/bin/pipewire", "/usr/bin/wireplumber", "/usr/bin/pactl" }.All(File.Exists);

    public static async Task<PrivateAudio> StartAsync()
    {
        var folder = Directory.CreateTempSubdirectory("reika-services-audio-").FullName;
        var audio = new PrivateAudio(folder);
        var run = Directory.CreateDirectory(Path.Combine(folder, "run"));
        run.UnixFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        var conf = Directory.CreateDirectory(Path.Combine(folder, "config", "wireplumber", "wireplumber.conf.d"));
        await File.WriteAllTextAsync(Path.Combine(conf.FullName, "no-devices.conf"), Monitors);
        audio.Spawn("pipewire", "/usr/bin/pipewire");
        await audio.UntilAsync(() => File.Exists(Path.Combine(folder, "run", "pipewire-0")), "pipewire");
        await audio.StartPulseAsync();
        audio.Spawn("wireplumber", "/usr/bin/wireplumber");
        // The session manager is there once it made the default metadata.
        await audio.UntilAsync(() => audio.Pactl("info").Contains("Default Sink:", StringComparison.Ordinal), "wireplumber");
        return audio;
    }

    /// <summary>Starts the Pulse server (again).</summary>
    public async Task StartPulseAsync()
    {
        Spawn("pipewire-pulse", "/usr/bin/pipewire", "-c", "pipewire-pulse.conf");
        await UntilAsync(() => File.Exists(Path.Combine(_folder, "run", "pulse", "native")), "pipewire-pulse");
    }

    /// <summary>Ends the Pulse server, as when it crashes.</summary>
    public async Task StopPulseAsync()
    {
        if (_processes.Remove("pipewire-pulse", out var pulse))
        {
            pulse.Kill();
            await pulse.WaitForExitAsync();
            pulse.Dispose();
        }
        File.Delete(Path.Combine(_folder, "run", "pulse", "native"));
    }

    /// <summary>A null sink as the default output, and a virtual source as the default input.</summary>
    public async Task AddDevicesAsync()
    {
        Pactl("load-module", "module-null-sink", "sink_name=test_out", "sink_properties=device.description=Speakers");
        Pactl("load-module", "module-null-sink", "sink_name=test_in", "media.class=Audio/Source/Virtual");
        await UntilAsync(() => Pactl("list", "short", "sinks").Contains("test_out", StringComparison.Ordinal)
            && Pactl("list", "short", "sources").Contains("test_in", StringComparison.Ordinal), "the devices");
        Pactl("set-default-sink", "test_out");
        Pactl("set-default-source", "test_in");
    }

    void Spawn(string name, string program, params string[] arguments)
    {
        var info = new ProcessStartInfo("/usr/bin/prlimit")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        // A crash must not leave a core dump on the machine.
        foreach (var a in (string[])["--core=1:1", "--", program, .. arguments])
            info.ArgumentList.Add(a);
        Isolate(info);
        var process = Process.Start(info)!;
        // Read and dropped, so a full pipe never stops it.
        process.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        _processes[name] = process;
    }

    /// <summary>A program that plays silence on the default output until the test ends.</summary>
    public void Play(string program, string icon = "") =>
        Spawn("play " + program, "/usr/bin/pacat", "--raw", $"--property=application.name={program}",
            $"--property=application.icon_name={icon}", "/dev/zero");

    /// <summary>Plays a steady signal at half of full scale on an output, for 20 seconds.</summary>
    public void PlayHalf(string sink)
    {
        var file = Path.Combine(_folder, "half.raw");
        if (!File.Exists(file))
        {
            var samples = new float[48000 * 20];
            Array.Fill(samples, 0.5f);
            File.WriteAllBytes(file, System.Runtime.InteropServices.MemoryMarshal.AsBytes(samples.AsSpan()).ToArray());
        }
        Spawn("half " + sink, "/usr/bin/pacat", "--raw", "--format=float32le", "--channels=1", "--rate=48000",
            $"--device={sink}", file);
    }

    /// <summary>Runs <c>pactl</c> against this server; its output.</summary>
    public string Pactl(params string[] arguments)
    {
        var info = new ProcessStartInfo("/usr/bin/pactl") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in arguments)
            info.ArgumentList.Add(a);
        Isolate(info);
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output;
    }

    void Isolate(ProcessStartInfo info)
    {
        info.Environment.Clear();
        info.Environment["HOME"] = _folder;
        info.Environment["PATH"] = "/usr/bin";
        info.Environment["XDG_RUNTIME_DIR"] = Path.Combine(_folder, "run");
        info.Environment["XDG_CONFIG_HOME"] = Path.Combine(_folder, "config");
        info.Environment["XDG_STATE_HOME"] = Path.Combine(_folder, "state");
        info.Environment["XDG_DATA_HOME"] = Path.Combine(_folder, "data");
    }

    async Task UntilAsync(Func<bool> ready, string what)
    {
        var waited = Stopwatch.StartNew();
        while (!ready())
        {
            if (waited.Elapsed > TimeSpan.FromSeconds(10))
                throw new InvalidOperationException($"{what} did not start");
            await Task.Delay(50);
        }
    }

    public async ValueTask DisposeAsync()
    {
        // Players first, then the servers in reverse order.
        foreach (var name in (string[])[.. _processes.Keys.Where(k => k.StartsWith("play ", StringComparison.Ordinal)), "wireplumber", "pipewire-pulse", "pipewire"])
        {
            if (!_processes.Remove(name, out var process))
                continue;
            if (!process.HasExited)
                process.Kill();
            await process.WaitForExitAsync();
            process.Dispose();
        }
        Directory.Delete(_folder, recursive: true);
    }
}
