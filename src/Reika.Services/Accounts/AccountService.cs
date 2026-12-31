// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using Tmds.DBus.Protocol;

namespace Reika.Services.Accounts;

/// <summary>
/// The users of this computer through accountsservice on the system bus:
/// your picture and name, other users, and who is an administrator. Most
/// changes ask for an administrator's password, with the polkit agent.
/// <b>Two rules are this class's own,</b> since accountsservice has neither:
/// an administrator who can sign in always remains, and nobody is deleted
/// who is signed in. Both are checked again right before the change. Your
/// own password is changed by <see cref="PasswordChange"/>. Events are raised
/// on the context given to the constructor; user names are never in
/// <see cref="Diagnostic"/>.
/// </summary>
public sealed class AccountService : IAsyncDisposable
{
    const string Name = "org.freedesktop.Accounts", Root = "/org/freedesktop/Accounts", UserInterface = "org.freedesktop.Accounts.User";
    const string Login = "org.freedesktop.login1", LoginPath = "/org/freedesktop/login1", LoginInterface = "org.freedesktop.login1.Manager";

    readonly string? _address;
    readonly SynchronizationContext _context;
    readonly SerialContext? _ownContext;
    readonly TimeSpan _callTimeout;
    readonly uint _uid;
    readonly List<IDisposable> _subscriptions = [];
    // One reading, or one change with its check, at a time.
    readonly SemaphoreSlim _reading = new(1), _changing = new(1);
    DBusConnection? _connection;
    int _signals;
    volatile bool _disposed;

    /// <summary>A service; it starts with <see cref="StartAsync"/>.</summary>
    /// <param name="busAddress">The system bus; null for the machine's.</param>
    /// <param name="context">Where events are raised: the UI thread's context. Without one, a thread of its own.</param>
    /// <param name="callTimeout">How long a call may take that needs no password; 5 s by default.</param>
    /// <param name="uid">Who you are; null for this program's user.</param>
    public AccountService(string? busAddress = null, SynchronizationContext? context = null, TimeSpan? callTimeout = null, uint? uid = null)
    {
        _address = busAddress;
        _callTimeout = callTimeout ?? TimeSpan.FromSeconds(5);
        _uid = uid ?? GetUid();
        if (context is null)
        {
            _ownContext = new SerialContext("account service", e => Report($"unexpected failure: {e}"));
            context = _ownContext;
        }
        _context = context;
    }

    [DllImport("libc", EntryPoint = "getuid")]
    static extern uint GetUid();

    /// <summary>The users as last heard; read on the context.</summary>
    public AccountState State { get; private set; } = AccountState.None;

    /// <summary>Something changed.</summary>
    public event EventHandler? Changed;

    /// <summary>What happened, in English, for logs.</summary>
    public event EventHandler<string>? Diagnostic;

    /// <summary>Connects and reads the users. False when there is no accounts service.</summary>
    public async Task<bool> StartAsync()
    {
        var connection = new DBusConnection(_address ?? DBusAddress.System ?? SystemCalls.DefaultAddress);
        var connected = await Calls.Run(async () => await connection.ConnectAsync(), _callTimeout).ConfigureAwait(false);
        if (!connected.Ok)
        {
            Report($"cannot reach the system bus: {connected.Problem}");
            connection.Dispose();
            return false;
        }
        _connection = connection;
        var watching = await Calls.Run(async () => _subscriptions.Add(await connection.AddMatchAsync(
            new MatchRule { Type = MessageType.Signal, Sender = Name },
            static (Message m, object? _) => true,
            n =>
            {
                // Several come for one change: the first waits for the rest.
                if (n.HasValue && Interlocked.Increment(ref _signals) == 1)
                    _ = FollowAsync();
            },
            emitOnCapturedContext: false, ObserverFlags.None, null)), _callTimeout).ConfigureAwait(false);
        if (!watching.Ok)
            Report($"cannot watch the users: {watching.Problem}");
        return await ReadAsync().ConfigureAwait(false);
    }

    async Task FollowAsync()
    {
        await Task.Delay(50).ConfigureAwait(false);
        Interlocked.Exchange(ref _signals, 0);
        await ReadAsync().ConfigureAwait(false);
    }

    /// <summary>Reads the users again; they are followed anyway.</summary>
    public async Task<bool> ReadAsync() => await FetchAsync().ConfigureAwait(false) is { IsAvailable: true };

    /// <summary>Reads the users, and makes them the state. Null when they could not be read.</summary>
    async Task<AccountState?> FetchAsync()
    {
        if (_connection is not { } connection || _disposed)
            return null;
        await _reading.WaitAsync().ConfigureAwait(false);
        try
        {
            var list = await Calls.Run(() => connection.CallMethodAsync(
                SystemCalls.Prepare(connection, Name, Root, Name, "ListCachedUsers"),
                static (Message m, object? _) => m.GetBodyReader().ReadArrayOfObjectPath().Select(p => p.ToString()).ToList(), null), _callTimeout).ConfigureAwait(false);
            if (!list.Ok)
            {
                Report($"cannot list the users: {list.Problem}");
                return null;
            }
            var paths = list.Value!;
            // The list can be without a user whose home is elsewhere, say.
            var own = await Calls.Run(() => connection.CallMethodAsync(
                SystemCalls.Prepare(connection, Name, Root, Name, "FindUserById", "x", (ref MessageWriter w) => w.WriteInt64(_uid)),
                static (Message m, object? _) => m.GetBodyReader().ReadObjectPathAsString(), null), _callTimeout).ConfigureAwait(false);
            if (own is { Ok: true, Value: { } you } && !paths.Contains(you))
                paths.Add(you);
            var users = new List<UserAccount>();
            foreach (var path in paths)
            {
                var read = await SystemCalls.ReadAllAsync(connection, Name, path, UserInterface, _callTimeout).ConfigureAwait(false);
                if (!read.Ok)
                {
                    // Without one, a rule about administrators could be wrong.
                    Report($"cannot read a user: {read.Problem}");
                    return null;
                }
                if (Read(path, read.Value!) is { } user)
                    users.Add(user);
            }
            var state = new AccountState(true, [.. users.DistinctBy(u => u.Uid).OrderByDescending(u => u.IsYou)
                .ThenBy(u => u.Name, StringComparer.CurrentCulture).ThenBy(u => u.Uid)]);
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _context.Post(_ =>
            {
                try
                {
                    if (!_disposed && !state.Equals(State))
                    {
                        State = state;
                        Changed?.Invoke(this, EventArgs.Empty);
                    }
                }
                finally
                {
                    done.SetResult();
                }
            }, null);
            if (!_disposed)
                await done.Task.WaitAsync(_callTimeout).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            return state;
        }
        finally
        {
            _reading.Release();
        }
    }

    UserAccount? Read(string path, Dictionary<string, VariantValue> values)
    {
        string Text(string key) => values.TryGetValue(key, out var v) && v.Type == VariantValueType.String ? v.GetString() : "";
        bool Flag(string key) => values.TryGetValue(key, out var v) && v.Type == VariantValueType.Bool && v.GetBool();
        if (!values.TryGetValue("Uid", out var number) || number.Type != VariantValueType.UInt64 || Text("UserName") is not { Length: > 0 } login)
            return null;
        var uid = (uint)number.GetUInt64();
        if (uid == 0 || Flag("SystemAccount"))
            return null;
        var name = Text("RealName").Trim();
        var picture = Text("IconFile");
        var time = default(DateTime);
        try
        {
            // Also false when it may not be read, as in another user's home.
            if (picture.Length > 0 && File.Exists(picture))
                time = File.GetLastWriteTimeUtc(picture);
            else
                picture = "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            picture = "";
        }
        var administrator = values.TryGetValue("AccountType", out var type) && type.Type == VariantValueType.Int32 && type.GetInt32() == 1;
        return new UserAccount(uid, login, name.Length > 0 ? Names.Clean(name) : login, administrator, Flag("Locked"), uid == _uid,
            picture.Length > 0 ? picture : null, time)
        { Path = path };
    }

    /// <summary>Changes a user's full name. Yours needs no password.</summary>
    public Task<AccountResult> SetNameAsync(UserAccount user, string name)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (!AccountNames.IsName(name))
            throw new ArgumentException("not a full name", nameof(name));
        return ChangeAsync(user, "SetRealName", "s", (ref MessageWriter w) => w.WriteString(name.Trim()));
    }

    /// <summary>
    /// Changes a user's picture to a copy of this file, up to 1 MB; null for
    /// none. Yours needs no password.
    /// </summary>
    public Task<AccountResult> SetPictureAsync(UserAccount user, string? file)
    {
        ArgumentNullException.ThrowIfNull(user);
        return ChangeAsync(user, "SetIconFile", "s", (ref MessageWriter w) => w.WriteString(file ?? ""));
    }

    /// <summary>Makes a user an administrator, or a standard user again; never the last administrator.</summary>
    public Task<AccountResult> SetAdministratorAsync(UserAccount user, bool administrator)
    {
        ArgumentNullException.ThrowIfNull(user);
        return ChangeAsync(user, "SetAccountType", "i", (ref MessageWriter w) => w.WriteInt32(administrator ? 1 : 0),
            (state, now) => Task.FromResult<AccountResult?>(!administrator && state.IsLastAdministrator(now) ? AccountResult.LastAdministrator : null));
    }

    /// <summary>Gives another user a new password (UTF-8), which the caller wipes.</summary>
    public Task<AccountResult> SetPasswordAsync(UserAccount user, ReadOnlyMemory<byte> password)
    {
        ArgumentNullException.ThrowIfNull(user);
        return SetPasswordHereAsync(user, password);
    }

    async Task<AccountResult> SetPasswordHereAsync(UserAccount user, ReadOnlyMemory<byte> password)
    {
        string hash;
        try
        {
            // The method is slow on purpose: not on the caller's thread.
            hash = await Task.Run(() => PasswordHash.Of(password.Span)).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Report($"cannot make a password's hash: {e.GetType().Name}: {e.Message}");
            return AccountResult.Failed;
        }
        return await ChangeAsync(user, "SetPassword", "ss", (ref MessageWriter w) =>
        {
            w.WriteString(hash);
            w.WriteString("");
        }).ConfigureAwait(false);
    }

    /// <summary>Adds a user with this password (UTF-8), which the caller wipes.</summary>
    public async Task<AccountResult> CreateAsync(string login, string name, bool administrator, ReadOnlyMemory<byte> password)
    {
        if (!AccountNames.IsLogin(login))
            throw new ArgumentException("not a login name", nameof(login));
        if (!AccountNames.IsName(name))
            throw new ArgumentException("not a full name", nameof(name));
        if (_connection is not { } connection || _disposed)
            return AccountResult.Failed;
        var path = "";
        var made = await CallAsync("CreateUser", async () => path = await connection.CallMethodAsync(
            SystemCalls.Prepare(connection, Name, Root, Name, "CreateUser", "ssi", (ref MessageWriter w) =>
            {
                w.WriteString(login);
                w.WriteString(name.Trim());
                w.WriteInt32(administrator ? 1 : 0);
            }), static (Message m, object? _) => m.GetBodyReader().ReadObjectPathAsString(), null).ConfigureAwait(false)).ConfigureAwait(false);
        if (made != AccountResult.Done)
            return made;
        var state = await FetchAsync().ConfigureAwait(false);
        var user = state?.Users.FirstOrDefault(u => u.Path == path);
        return user is not null && await SetPasswordHereAsync(user, password).ConfigureAwait(false) == AccountResult.Done
            ? AccountResult.Done : AccountResult.WithoutPassword;
    }

    /// <summary>
    /// Deletes a user: never you, one who is signed in, or the last
    /// administrator. With <paramref name="files"/>, everything in their
    /// home folder is deleted, too, and cannot be brought back.
    /// </summary>
    public Task<AccountResult> DeleteAsync(UserAccount user, bool files)
    {
        ArgumentNullException.ThrowIfNull(user);
        return ChangeAsync(user, "DeleteUser", "xb", (ref MessageWriter w) =>
        {
            w.WriteInt64(user.Uid);
            w.WriteBool(files);
        }, async (state, now) => now.IsYou ? AccountResult.Yourself
            : state.IsLastAdministrator(now) ? AccountResult.LastAdministrator
            : await IsSignedInAsync(now.Uid).ConfigureAwait(false) switch
            {
                true => AccountResult.SignedIn,
                false => null,
                // Not known: accountsservice would delete them all the same.
                null => AccountResult.Failed,
            }, ofService: true);
    }

    /// <summary>Whether a user has a session; null if logind does not say.</summary>
    async Task<bool?> IsSignedInAsync(uint uid)
    {
        if (_connection is not { } connection)
            return null;
        var sessions = await Calls.Run(() => connection.CallMethodAsync(
            SystemCalls.Prepare(connection, Login, LoginPath, LoginInterface, "ListSessions"),
            static (Message m, object? _) =>
            {
                var uids = new List<uint>();
                var reader = m.GetBodyReader();
                var end = reader.ReadArrayStart(DBusType.Struct);
                while (reader.HasNext(end))
                {
                    reader.AlignStruct();
                    reader.ReadString();
                    uids.Add(reader.ReadUInt32());
                    reader.ReadString();
                    reader.ReadString();
                    reader.ReadObjectPathAsString();
                }
                return uids;
            }, null), _callTimeout).ConfigureAwait(false);
        if (sessions.Ok)
            return sessions.Value!.Contains(uid);
        Report($"cannot tell who is signed in: {sessions.Problem}");
        return null;
    }

    /// <summary>
    /// A change of one user. With a rule, the users are read again first,
    /// and no other change of this service comes between.
    /// </summary>
    async Task<AccountResult> ChangeAsync(UserAccount user, string member, string signature, WriteArguments write,
        Func<AccountState, UserAccount, Task<AccountResult?>>? rule = null, bool ofService = false)
    {
        if (_connection is not { } connection || _disposed)
            return AccountResult.Failed;
        await _changing.WaitAsync().ConfigureAwait(false);
        try
        {
            if (rule is not null)
            {
                if (await FetchAsync().ConfigureAwait(false) is not { } state || state.Users.FirstOrDefault(u => u.Uid == user.Uid && u.Login == user.Login) is not { } now)
                {
                    Report($"{member}: the user cannot be read");
                    return AccountResult.Failed;
                }
                if (await rule(state, now).ConfigureAwait(false) is { } refused)
                {
                    Report($"{member}: refused ({refused})");
                    return refused;
                }
            }
            var result = await CallAsync(member, () => connection.CallMethodAsync(SystemCalls.Prepare(connection, Name,
                ofService ? Root : user.Path, ofService ? Name : UserInterface, member, signature, write))).ConfigureAwait(false);
            if (result == AccountResult.Done)
                await FetchAsync().ConfigureAwait(false);
            return result;
        }
        finally
        {
            _changing.Release();
        }
    }

    async Task<AccountResult> CallAsync(string member, Func<Task> call)
    {
        var set = await Calls.Run(async () =>
        {
            try
            {
                await call().ConfigureAwait(false);
                return AccountResult.Done;
            }
            // The messages have user names in them.
            catch (DBusErrorReplyException e)
            {
                Report($"{member}: {e.ErrorName}");
                return SystemCalls.IsNotAllowed(e.ErrorName) ? AccountResult.NotAllowed
                    : e.ErrorName == "org.freedesktop.Accounts.Error.UserExists" ? AccountResult.Exists : AccountResult.Failed;
            }
        }, SystemCalls.Typing).ConfigureAwait(false);
        if (set.Ok)
            return set.Value;
        Report($"{member}: {set.Problem}");
        return AccountResult.Failed;
    }

    void Report(string what) => _context.Post(_ => Diagnostic?.Invoke(this, what), null);

    /// <summary>Disconnects from the bus.</summary>
    public ValueTask DisposeAsync()
    {
        if (_disposed)
            return default;
        _disposed = true;
        foreach (var s in _subscriptions)
            s.Dispose();
        _connection?.Dispose();
        _ownContext?.Dispose();
        return default;
    }
}
