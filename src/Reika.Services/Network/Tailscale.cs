// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace Reika.Services.Network;

/// <summary>What Tailscale does now.</summary>
public enum TailscaleState
{
    /// <summary>Not known (yet).</summary>
    Unknown,
    /// <summary>Not installed.</summary>
    Missing,
    /// <summary>Installed, but its service does not run.</summary>
    NoService,
    /// <summary>Nobody is logged in, or the computer waits to be approved.</summary>
    NeedsLogin,
    /// <summary>Off.</summary>
    Off,
    /// <summary>Connecting.</summary>
    Starting,
    /// <summary>On.</summary>
    On,
}

/// <summary>How turning Tailscale on or off ended.</summary>
public enum TailscaleResult
{
    /// <summary>Done.</summary>
    Done,
    /// <summary>The user may not: <c>sudo tailscale set --operator=USER</c> allows it.</summary>
    NotAllowed,
    /// <summary>Somebody has to log in first.</summary>
    NeedsLogin,
    /// <summary>It did not get there in time; it may still.</summary>
    NoAnswer,
    /// <summary>Anything else; the log says more.</summary>
    Failed,
}

/// <summary>
/// Tailscale on and off, through its own program: NetworkManager does not
/// know it. The state is read when asked, not followed.
/// </summary>
/// <param name="program">The <c>tailscale</c> program; null to look for it on <c>PATH</c>.</param>
/// <param name="limit">How long one run may take; 15 s by default.</param>
public sealed class Tailscale(string? program = null, TimeSpan? limit = null)
{
    // The status without other computers is about 2 KB.
    const int MostOutput = 256 * 1024;

    readonly TimeSpan _limit = limit ?? TimeSpan.FromSeconds(15);

    /// <summary>What happened, in English, for logs; raised on any thread.</summary>
    public event EventHandler<string>? Diagnostic;

    string? Program => program ?? (Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin")
        .Split(':', StringSplitOptions.RemoveEmptyEntries).Select(d => Path.Combine(d, "tailscale")).FirstOrDefault(File.Exists);

    /// <summary>Asks what it does now.</summary>
    public async Task<TailscaleState> ReadAsync()
    {
        if (Program is not { } path || !File.Exists(path))
            return TailscaleState.Missing;
        var run = await RunAsync(path, "status", "--json", "--peers=false").ConfigureAwait(false);
        if (run is null)
            return TailscaleState.Unknown;
        // Off, it may end with an error and still say so.
        if (Parse(run.Value.Output) is { } state)
            return state;
        if (run.Value.Error.Contains("tailscaled", StringComparison.Ordinal))
            return TailscaleState.NoService;
        Diagnostic?.Invoke(this, $"status: exit {run.Value.Exit}, not understood");
        return TailscaleState.Unknown;
    }

    internal static TailscaleState? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("BackendState", out var state) || state.ValueKind != JsonValueKind.String)
                return null;
            return state.GetString() switch
            {
                "Running" => TailscaleState.On,
                "Starting" => TailscaleState.Starting,
                "Stopped" => TailscaleState.Off,
                "NeedsLogin" or "NeedsMachineAuth" => TailscaleState.NeedsLogin,
                _ => TailscaleState.Unknown,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Turns it on or off, with the settings it has. It is not turned on
    /// where somebody would have to log in: that would wait for a browser.
    /// </summary>
    public async Task<TailscaleResult> SetAsync(bool on)
    {
        var state = await ReadAsync().ConfigureAwait(false);
        if (state is TailscaleState.Missing or TailscaleState.NoService || Program is not { } path)
            return TailscaleResult.Failed;
        if (on && state == TailscaleState.NeedsLogin)
            return TailscaleResult.NeedsLogin;
        var run = await RunAsync(path, on ? "up" : "down").ConfigureAwait(false);
        if (run is null)
            return TailscaleResult.NoAnswer;
        if (run.Value.Exit == 0)
            return TailscaleResult.Done;
        if (run.Value.Error.Contains("denied", StringComparison.OrdinalIgnoreCase))
            return TailscaleResult.NotAllowed;
        // Not what it wrote: that can have an address to log in with.
        Diagnostic?.Invoke(this, $"{(on ? "up" : "down")}: exit {run.Value.Exit}");
        return TailscaleResult.Failed;
    }

    /// <summary>Runs the program. Null when it does not start or takes too long; then it is ended.</summary>
    async Task<(int Exit, string Output, string Error)?> RunAsync(string path, params string[] arguments)
    {
        var info = new ProcessStartInfo(path)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        info.Environment["LC_ALL"] = "C.UTF-8";
        using var process = new Process { StartInfo = info };
        using var time = new CancellationTokenSource(_limit);
        try
        {
            process.Start();
            process.StandardInput.Close();
            var output = ReadAsync(process.StandardOutput, time.Token);
            var error = ReadAsync(process.StandardError, time.Token);
            await process.WaitForExitAsync(time.Token).ConfigureAwait(false);
            return (process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
        }
        catch (Win32Exception e)
        {
            Diagnostic?.Invoke(this, $"cannot start {path}: {e.Message}");
            return null;
        }
        catch (Exception e) when (e is OperationCanceledException or IOException)
        {
            Diagnostic?.Invoke(this, $"{arguments[0]}: {(e is IOException ? e.Message : $"not done after {_limit.TotalSeconds:F0} s")}");
            try
            {
                process.Kill();
            }
            catch (InvalidOperationException)
            {
                // It just ended.
            }
            return null;
        }
    }

    static async Task<string> ReadAsync(StreamReader reader, CancellationToken token)
    {
        var text = new System.Text.StringBuilder();
        var buffer = new char[4096];
        int read;
        while ((read = await reader.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
        {
            text.Append(buffer, 0, read);
            if (text.Length > MostOutput)
                throw new IOException("too much output");
        }
        return text.ToString();
    }
}
