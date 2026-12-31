// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Text;
using Reika.Services.Accounts;

namespace Reika.Services.Tests;

/// <summary>Changing the password with a script in passwd's place, which talks as PAM's modules do. Never the real one.</summary>
public sealed class PasswordChangeTests : IDisposable
{
    const string Script = """
        #!/bin/sh
        [ "$LC_ALL" = C ] || exit 9
        echo "Changing password for you."
        printf 'Current password: ' >&2
        IFS= read -r old
        [ "$old" = 'old pass' ] || { echo 'passwd: Authentication token manipulation error' >&2; echo 'passwd: password unchanged' >&2; exit 10; }
        for try in 1 2 3; do
            printf 'New password: ' >&2
            IFS= read -r new || exit 10
            [ "${#new}" -ge 6 ] || { echo 'You must choose a longer password.' >&2; continue; }
            [ "$new" != hang-here ] || sleep 60
            [ "$new" != short-of-disk ] || { echo 'passwd: Authentication token lock busy' >&2; exit 5; }
            printf 'Retype new password: ' >&2
            IFS= read -r again
            [ "$again" = "$new" ] || exit 10
            printf '%s' "$new" > "$0.set"
            echo 'passwd: password updated successfully'
            exit 0
        done
        exit 10
        """;

    readonly string _folder = Directory.CreateTempSubdirectory("reika-passwd-test-").FullName;
    readonly string _program;

    public PasswordChangeTests()
    {
        _program = Path.Combine(_folder, "passwd");
        File.WriteAllText(_program, Script);
        File.SetUnixFileMode(_program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    Task<PasswordOutcome> RunAsync(string present, string next, int seconds = 20) =>
        PasswordChange.RunAsync(_program, Encoding.UTF8.GetBytes(present), Encoding.UTF8.GetBytes(next), TimeSpan.FromSeconds(seconds));

    string? Set => File.Exists(_program + ".set") ? File.ReadAllText(_program + ".set") : null;

    [Fact]
    public async Task ItChanges()
    {
        Assert.Equal(new PasswordOutcome(PasswordResult.Done), await RunAsync("old pass", "new päss: ありがとう"));
        Assert.Equal("new päss: ありがとう", Set);
    }

    [Fact]
    public async Task AWrongOneIsToldFromABadNewOne()
    {
        Assert.Equal(PasswordResult.WrongPassword, (await RunAsync("not it", "long enough")).Result);
        Assert.Equal(new PasswordOutcome(PasswordResult.Refused, "You must choose a longer password."), await RunAsync("old pass", "abc"));
        Assert.Equal(PasswordResult.Refused, (await RunAsync("old pass", "short-of-disk")).Result);
        Assert.Null(Set);
    }

    [Fact]
    public async Task ItDoesNotWaitForever()
    {
        Assert.Equal(PasswordResult.Failed, (await RunAsync("old pass", "hang-here", seconds: 2)).Result);
        Assert.Equal(PasswordResult.Failed, (await PasswordChange.RunAsync("/nowhere/passwd", "a"u8.ToArray(), "b"u8.ToArray(), TimeSpan.FromSeconds(2))).Result);
        await Assert.ThrowsAsync<ArgumentException>(() => RunAsync("old pass", "two\nlines"));
        await Assert.ThrowsAsync<ArgumentException>(() => RunAsync("", "something"));
        Assert.Null(Set);
    }
}
