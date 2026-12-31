// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Reika.Services.Accounts;

/// <summary>How changing your own password ended.</summary>
public enum PasswordResult
{
    /// <summary>Done.</summary>
    Done,
    /// <summary>The present password is wrong.</summary>
    WrongPassword,
    /// <summary>The system does not take the new one; <see cref="PasswordOutcome.Reason"/> says why.</summary>
    Refused,
    /// <summary>Anything else.</summary>
    Failed,
}

/// <summary>How changing your own password ended, and why.</summary>
/// <param name="Result">How it ended.</param>
/// <param name="Reason">The system's own words, in English; never a password.</param>
public sealed record PasswordOutcome(PasswordResult Result, string? Reason = null);

/// <summary>
/// Changes your own password with the system's <c>passwd</c>, which asks for
/// the present one: unlike with accountsservice, no administrator is needed.
/// A wallet that opens with the login password keeps the old one.
/// </summary>
public static class PasswordChange
{
    static readonly TimeSpan s_limit = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Changes the password. Both are UTF-8 without a line break, and the
    /// caller wipes them.
    /// </summary>
    public static Task<PasswordOutcome> RunAsync(ReadOnlyMemory<byte> present, ReadOnlyMemory<byte> next) =>
        RunAsync("/usr/bin/passwd", present, next, s_limit);

    internal static async Task<PasswordOutcome> RunAsync(string program, ReadOnlyMemory<byte> present, ReadOnlyMemory<byte> next, TimeSpan limit)
    {
        if (!IsLine(present.Span) || !IsLine(next.Span))
            throw new ArgumentException("a password is empty or has a line break");
        // passwd reads from a pipe as from a terminal. Its prompts go to stderr.
        var info = new ProcessStartInfo(program) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        info.Environment["LC_ALL"] = "C";
        info.Environment.Remove("LANGUAGE");
        Process process;
        try
        {
            process = Process.Start(info)!;
        }
        catch (Win32Exception e)
        {
            return new(PasswordResult.Failed, e.Message);
        }
        using (process)
        using (var ending = new CancellationTokenSource(limit))
        {
            // Read, or passwd could wait for room in the pipe.
            var ignored = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, ending.Token);
            try
            {
                return await TalkAsync(process, present, next, ending.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return new(PasswordResult.Failed, "passwd did not answer in time");
            }
            catch (IOException e)
            {
                return new(PasswordResult.Failed, e.Message);
            }
            finally
            {
                End(process);
                await ignored.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    static async Task<PasswordOutcome> TalkAsync(Process process, ReadOnlyMemory<byte> present, ReadOnlyMemory<byte> next, CancellationToken cancel)
    {
        var said = new StringBuilder();
        var buffer = new byte[1024];
        var lines = new List<string>();
        bool askedPresent = false, askedNew = false;
        int read;
        while ((read = await process.StandardError.BaseStream.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0)
        {
            said.Append(Encoding.UTF8.GetString(buffer, 0, read));
            var parts = said.ToString().Split('\n');
            lines.AddRange(parts[..^1].Select(l => l.Trim()).Where(l => l.Length > 0));
            said.Clear().Append(parts[^1]);
            // Only a prompt waits without a line break.
            var prompt = parts[^1];
            if (!prompt.EndsWith(": ", StringComparison.Ordinal))
                continue;
            said.Clear();
            if (prompt.StartsWith("Current ", StringComparison.Ordinal) && !askedPresent)
            {
                askedPresent = true;
                lines.Clear();
                await AnswerAsync(process, present, cancel).ConfigureAwait(false);
            }
            else if (prompt.StartsWith("New ", StringComparison.Ordinal) && !askedNew)
            {
                askedNew = true;
                lines.Clear();
                await AnswerAsync(process, next, cancel).ConfigureAwait(false);
            }
            else if (prompt.StartsWith("Retype ", StringComparison.Ordinal) && askedNew)
                await AnswerAsync(process, next, cancel).ConfigureAwait(false);
            else if (prompt.StartsWith("New ", StringComparison.Ordinal))
                // Asked again: it was not good enough.
                return new(PasswordResult.Refused, Reason(lines));
            else
                return new(PasswordResult.Failed, $"passwd asks something else: {prompt.Trim()}");
        }
        await process.WaitForExitAsync(cancel).ConfigureAwait(false);
        if (process.ExitCode == 0)
            return new(PasswordResult.Done);
        return new(askedNew ? PasswordResult.Refused : askedPresent && !lines.Any(l => l.Contains("wait longer", StringComparison.Ordinal))
            ? PasswordResult.WrongPassword : PasswordResult.Failed, Reason(lines));
    }

    static string? Reason(List<string> lines) => lines.Count == 0 ? null : lines[0].Replace("BAD PASSWORD: ", "", StringComparison.Ordinal);

    static bool IsLine(ReadOnlySpan<byte> password) => !password.IsEmpty && !password.ContainsAny((byte)'\n', (byte)'\r', (byte)0);

    static async Task AnswerAsync(Process process, ReadOnlyMemory<byte> password, CancellationToken cancel)
    {
        var line = GC.AllocateArray<byte>(password.Length + 1, pinned: true);
        try
        {
            password.Span.CopyTo(line);
            line[^1] = (byte)'\n';
            var input = process.StandardInput.BaseStream;
            await input.WriteAsync(line, cancel).ConfigureAwait(false);
            await input.FlushAsync(cancel).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(line);
        }
    }

    static void End(Process process)
    {
        try
        {
            // passwd is root's: it may not be killed, but ends without input.
            process.StandardInput.Close();
            if (!process.HasExited)
                process.Kill();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or Win32Exception)
        {
        }
    }
}
