// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Diagnostics;

namespace Reika.Services.Tests;

/// <summary>
/// A dbus-daemon of the tests' own. It activates nothing (no service
/// folders), so no real program or portal starts on it, and it is gone with
/// the test.
/// </summary>
sealed class PrivateBus : IAsyncDisposable
{
    readonly Process _daemon;
    readonly string _folder;

    PrivateBus(Process daemon, string folder, string address)
    {
        _daemon = daemon;
        _folder = folder;
        Address = address;
    }

    public string Address { get; }

    public static string? Daemon => new[] { "/usr/bin/dbus-daemon", "/bin/dbus-daemon" }.FirstOrDefault(File.Exists);

    public static async Task<PrivateBus> StartAsync()
    {
        var daemon = Daemon ?? throw new InvalidOperationException("no dbus-daemon");
        var folder = Directory.CreateTempSubdirectory("reika-services-bus-").FullName;
        var config = Path.Combine(folder, "bus.conf");
        await File.WriteAllTextAsync(config, $"""
            <!DOCTYPE busconfig PUBLIC "-//freedesktop//DTD D-Bus Bus Configuration 1.0//EN"
             "http://www.freedesktop.org/standards/dbus/1.0/busconfig.dtd">
            <busconfig>
              <type>session</type>
              <listen>unix:dir={folder}</listen>
              <auth>EXTERNAL</auth>
              <policy context="default">
                <allow send_destination="*" eavesdrop="true"/>
                <allow eavesdrop="true"/>
                <allow own="*"/>
              </policy>
            </busconfig>
            """);
        var info = new ProcessStartInfo { RedirectStandardOutput = true, UseShellExecute = false };
        // A crash must not leave a core dump on the machine.
        if (File.Exists("/usr/bin/prlimit"))
        {
            info.FileName = "/usr/bin/prlimit";
            info.ArgumentList.Add("--core=1:1");
            info.ArgumentList.Add("--");
            info.ArgumentList.Add(daemon);
        }
        else
            info.FileName = daemon;
        info.ArgumentList.Add($"--config-file={config}");
        info.ArgumentList.Add("--nofork");
        info.ArgumentList.Add("--print-address=1");
        var process = Process.Start(info)!;
        var address = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
        if (string.IsNullOrEmpty(address))
            throw new InvalidOperationException("dbus-daemon printed no address");
        return new PrivateBus(process, folder, address.Trim());
    }

    public async ValueTask DisposeAsync()
    {
        if (!_daemon.HasExited)
            _daemon.Kill();
        await _daemon.WaitForExitAsync();
        _daemon.Dispose();
        Directory.Delete(_folder, recursive: true);
    }
}
