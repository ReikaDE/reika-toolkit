// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Reika.Services.Accounts;
using Tmds.DBus.Protocol;

namespace Reika.Services.Tests;

/// <summary>The users against stand-ins on a private bus. Never the machine's: that would change its users.</summary>
public sealed class AccountServiceTests : IAsyncLifetime
{
    const string Denied = "org.freedesktop.Accounts.Error.PermissionDenied";

    readonly string _folder = Directory.CreateTempSubdirectory("reika-accounts-test-").FullName;
    readonly ConcurrentQueue<string> _said = [];
    readonly SessionsStandIn _sessions = new();
    PrivateBus? _bus;
    DBusConnection? _connection;
    AccountStandIn _standIn = null!;
    AccountService _service = null!;

    static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        Assert.SkipWhen(PrivateBus.Daemon is null, "No dbus-daemon.");
        _bus = await PrivateBus.StartAsync();
        _connection = new DBusConnection(_bus.Address);
        await _connection.ConnectAsync();
        _standIn = new AccountStandIn(_connection)
        {
            Users =
            {
                new() { Uid = 1002, Login = "zoe", Name = "Zoe Second" },
                new() { Uid = 1001, Login = "alex", Name = "Alex First", Type = 1 },
                new() { Uid = 1000, Login = "you", Name = "You Yourself", Type = 1 },
                new() { Uid = 969, Login = "daemon", System = true, Type = 1 },
            },
        };
        _connection.AddMethodHandler(_standIn);
        _connection.AddMethodHandler(_sessions);
        _service = new AccountService(_bus.Address, uid: 1000);
        _service.Diagnostic += (_, what) => _said.Enqueue(what);
    }

    public async ValueTask DisposeAsync()
    {
        if (_service is not null)
            await _service.DisposeAsync();
        _connection?.Dispose();
        if (_bus is not null)
            await _bus.DisposeAsync();
        Directory.Delete(_folder, recursive: true);
        // Not whom it was about.
        Assert.DoesNotContain(_said, s => s.Contains("alex", StringComparison.OrdinalIgnoreCase) || s.Contains("zoe", StringComparison.OrdinalIgnoreCase));
    }

    async Task StartAsync()
    {
        await _connection!.RequestNameAsync(AccountStandIn.Name);
        await _connection.RequestNameAsync(SessionsStandIn.Name);
        Assert.True(await _service.StartAsync());
    }

    UserAccount User(string login) => _service.State.Users.Single(u => u.Login == login);

    async Task UntilAsync(Func<AccountState, bool> condition)
    {
        var waited = Stopwatch.StartNew();
        while (!condition(_service.State))
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(10), string.Join('\n', _service.State.Users));
            await Task.Delay(20, Token);
        }
    }

    [Fact]
    public async Task YouComeFirstAndSystemUsersAreLeftOut()
    {
        _standIn.Unlisted.Add(1000);
        await StartAsync();
        Assert.True(_service.State.IsAvailable);
        Assert.Equal(["you", "alex", "zoe"], _service.State.Users.Select(u => u.Login));
        Assert.Equal([true, false, false], _service.State.Users.Select(u => u.IsYou));
        Assert.Equal([true, true, false], _service.State.Users.Select(u => u.IsAdministrator));
        Assert.Equal("You Yourself", _service.State.You!.Name);
    }

    [Fact]
    public async Task NameAndPictureChangeAndAreFollowed()
    {
        await StartAsync();
        Assert.Equal(AccountResult.Done, await _service.SetNameAsync(User("you"), " A New Name "));
        Assert.Equal("A New Name", _service.State.You!.Name);
        Assert.Null(_service.State.You.Picture);

        var picture = Path.Combine(_folder, "you");
        File.WriteAllText(picture, "one");
        File.SetLastWriteTimeUtc(picture, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(AccountResult.Done, await _service.SetPictureAsync(User("you"), picture));
        var first = _service.State.You!;
        Assert.Equal(picture, first.Picture);
        // Another picture in the same file is a change, too.
        File.SetLastWriteTimeUtc(picture, new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc));
        _standIn.Changed(_standIn.Users.Single(u => u.Login == "you"));
        await UntilAsync(s => s.You!.PictureTime != first.PictureTime);
        Assert.Equal(AccountResult.Done, await _service.SetPictureAsync(User("you"), null));
        Assert.Null(_service.State.You!.Picture);

        // From elsewhere; a user without a name is shown by the login name.
        var zoe = _standIn.Users.Single(u => u.Login == "zoe");
        zoe.Name = "";
        _standIn.Changed(zoe);
        await UntilAsync(_ => User("zoe").Name == "zoe");
    }

    [Fact]
    public async Task AnAdministratorAlwaysRemains()
    {
        await StartAsync();
        Assert.False(_service.State.IsLastAdministrator(User("you")));
        Assert.Equal(AccountResult.Done, await _service.SetAdministratorAsync(User("alex"), false));
        Assert.True(_service.State.IsLastAdministrator(User("you")));
        Assert.Equal(AccountResult.LastAdministrator, await _service.SetAdministratorAsync(User("you"), false));
        Assert.Equal(1, _standIn.Users.Single(u => u.Login == "you").Type);

        // One without a password that works does not count.
        _standIn.Users.Single(u => u.Login == "zoe").Locked = true;
        Assert.Equal(AccountResult.Done, await _service.SetAdministratorAsync(User("zoe"), true));
        Assert.Equal(AccountResult.LastAdministrator, await _service.SetAdministratorAsync(User("you"), false));
        Assert.Equal(["SetAccountType", "SetAccountType"], _standIn.Calls);
    }

    [Fact]
    public async Task TheRuleGoesByTheUsersOfThatMoment()
    {
        await StartAsync();
        // Changed elsewhere, without a word: the service still believes in two.
        _standIn.Users.Single(u => u.Login == "alex").Type = 0;
        Assert.False(_service.State.IsLastAdministrator(User("you")));
        Assert.Equal(AccountResult.LastAdministrator, await _service.SetAdministratorAsync(User("you"), false));
        Assert.Empty(_standIn.Calls);
    }

    [Fact]
    public async Task TwoAtOnceDoNotBothGo()
    {
        await StartAsync();
        var results = await Task.WhenAll(_service.SetAdministratorAsync(User("you"), false), _service.SetAdministratorAsync(User("alex"), false));
        Assert.Equal([AccountResult.Done, AccountResult.LastAdministrator], results.Order());
        Assert.Single(_standIn.Users, u => u.Type == 1 && !u.System);
    }

    [Fact]
    public async Task NobodyWhoIsSignedInIsDeleted()
    {
        await StartAsync();
        var (you, alex, zoe) = (User("you"), User("alex"), User("zoe"));
        Assert.Equal(AccountResult.Yourself, await _service.DeleteAsync(you, files: false));
        _sessions.SignedIn.AddRange([1000, 1002]);
        Assert.Equal(AccountResult.SignedIn, await _service.DeleteAsync(zoe, files: false));
        Assert.Empty(_standIn.Calls);
        _sessions.SignedIn.Remove(1002);
        Assert.Equal(AccountResult.Done, await _service.DeleteAsync(zoe, files: false));
        Assert.Equal(AccountResult.Done, await _service.DeleteAsync(alex, files: true));
        Assert.Equal(["DeleteUser", "DeleteUser with files"], _standIn.Calls);
        Assert.Equal(["you"], _service.State.Users.Select(u => u.Login));
        // Gone already: nobody else with the number is meant.
        Assert.Equal(AccountResult.Failed, await _service.DeleteAsync(zoe, files: false));
    }

    [Fact]
    public async Task WithoutKnowingWhoIsSignedInNobodyIsDeleted()
    {
        await _connection!.RequestNameAsync(AccountStandIn.Name);
        Assert.True(await _service.StartAsync());
        Assert.Equal(AccountResult.Failed, await _service.DeleteAsync(User("zoe"), files: false));
        Assert.Empty(_standIn.Calls);
    }

    [Fact]
    public async Task ANewUserGetsAPassword()
    {
        await StartAsync();
        var password = Encoding.UTF8.GetBytes("correct horse ありがとう");
        Assert.Equal(AccountResult.Exists, await _service.CreateAsync("zoe", "Another Zoe", false, password));
        Assert.Equal(AccountResult.Done, await _service.CreateAsync("mia", "Mia Third", false, password));
        var made = _standIn.Users.Single(u => u.Login == "mia");
        Assert.StartsWith("$", made.Hash, StringComparison.Ordinal);
        Assert.DoesNotContain("horse", made.Hash, StringComparison.Ordinal);
        Assert.False(User("mia").IsLocked);
        // Another salt each time.
        Assert.NotEqual(PasswordHash.Of(password), PasswordHash.Of(password));

        _standIn.Refuse = ("SetPassword", Denied);
        Assert.Equal(AccountResult.WithoutPassword, await _service.CreateAsync("kai", "Kai Fourth", true, password));
        Assert.True(User("kai").IsLocked);
    }

    [Fact]
    public async Task WithoutThePasswordNothingChanges()
    {
        await StartAsync();
        _standIn.Refuse = ("", Denied);
        Assert.Equal(AccountResult.NotAllowed, await _service.SetAdministratorAsync(User("zoe"), true));
        Assert.Equal(AccountResult.NotAllowed, await _service.DeleteAsync(User("zoe"), files: true));
        Assert.Equal(AccountResult.NotAllowed, await _service.CreateAsync("mia", "Mia", false, "x"u8.ToArray()));
        _standIn.Refuse = ("", "org.freedesktop.Accounts.Error.Failed");
        Assert.Equal(AccountResult.Failed, await _service.SetNameAsync(User("you"), "Else"));
        Assert.Equal(3, _service.State.Users.Count);
    }

    [Fact]
    public async Task WithoutTheServiceNothingIsKnown()
    {
        Assert.False(await _service.StartAsync());
        Assert.Equal(AccountState.None, _service.State);
        Assert.Equal(AccountResult.Failed, await _service.CreateAsync("mia", "Mia", false, "x"u8.ToArray()));
    }

    [Theory]
    [InlineData("mia", true)]
    [InlineData("_mia-2", true)]
    [InlineData("", false)]
    [InlineData("Mia", false)]
    [InlineData("2mia", false)]
    [InlineData("-r", false)]
    [InlineData("mia\n", false)]
    [InlineData("mia:x", false)]
    [InlineData("みあ", false)]
    [InlineData("a23456789012345678901234567890123", false)]
    public void LoginNames(string text, bool fits) => Assert.Equal(fits, AccountNames.IsLogin(text));

    [Theory]
    [InlineData("Mia O'Hara", true)]
    [InlineData("山田 美亜", true)]
    [InlineData("  ", false)]
    [InlineData("a:b", false)]
    [InlineData("a,b", false)]
    [InlineData("a\nb", false)]
    public void FullNames(string text, bool fits) => Assert.Equal(fits, AccountNames.IsName(text));
}
