// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Tmds.DBus.Protocol;

namespace Reika.Services.Tests;

/// <summary>A user of the stand-in.</summary>
sealed class StandInUser
{
    public required uint Uid { get; init; }
    public required string Login { get; init; }
    public string Name { get; set; } = "";
    public int Type { get; set; }
    public bool Locked { get; set; }
    public bool System { get; set; }
    public string Icon { get; set; } = "";
    public string? Hash { get; set; }
    public string Path => $"/org/freedesktop/Accounts/User{Uid}";
}

/// <summary>
/// accountsservice, as far as <see cref="Accounts.AccountService"/> needs it,
/// and as careless: it deletes and demotes whoever it is told to.
/// </summary>
sealed class AccountStandIn(DBusConnection connection) : IPathMethodHandler
{
    public const string Name = "org.freedesktop.Accounts";

    public List<StandInUser> Users { get; } = [];

    /// <summary>Users that the list leaves out.</summary>
    public HashSet<uint> Unlisted { get; } = [];

    /// <summary>The error instead of a change, for one member or all ("").</summary>
    public (string Member, string Error)? Refuse { get; set; }

    /// <summary>The changes asked for.</summary>
    public List<string> Calls { get; } = [];

    /// <summary>Where it keeps its copies of the pictures; without one, it only knows their files.</summary>
    public string? Icons { get; set; }

    /// <summary>What happens before a user's properties are answered.</summary>
    public Action? OnRead { get; set; }

    public string Path => "/org/freedesktop/Accounts";

    public bool HandlesChildPaths => true;

    public void Changed(StandInUser user) => Signal(user.Path, "org.freedesktop.Accounts.User", "Changed", null);

    void Signal(string path, string name, string member, string? user)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteSignalHeader(null, path, name, member, user is null ? null : "o");
        if (user is not null)
            writer.WriteObjectPath(user);
        connection.TrySendMessage(writer.CreateMessage());
    }

    public ValueTask HandleMethodAsync(MethodContext context)
    {
        var request = context.Request;
        var member = request.MemberAsString ?? "";
        var reader = request.GetBodyReader();
        if (member is not ("ListCachedUsers" or "FindUserById" or "GetAll"))
        {
            Calls.Add(member);
            Assert.True((request.MessageFlags & MessageFlags.AllowInteractiveAuthorization) != 0, "polkit may ask");
            if (Refuse is { } refuse && refuse.Member is var m && (m.Length == 0 || m == member))
            {
                context.ReplyError(refuse.Error, "refused");
                return default;
            }
        }
        var user = Users.FirstOrDefault(u => u.Path == request.PathAsString);
        switch (member)
        {
            case "ListCachedUsers":
                using (var writer = context.CreateReplyWriter("ao"))
                {
                    writer.WriteArray(Users.Where(u => !Unlisted.Contains(u.Uid)).Select(u => new ObjectPath(u.Path)).ToArray());
                    context.Reply(writer.CreateMessage());
                }
                break;
            case "FindUserById":
                var uid = reader.ReadInt64();
                if (Users.FirstOrDefault(u => u.Uid == uid) is { } found)
                    ReplyPath(context, found.Path);
                else
                    context.ReplyError("org.freedesktop.Accounts.Error.Failed", "none");
                break;
            case "GetAll" when user is not null:
                OnRead?.Invoke();
                using (var writer = context.CreateReplyWriter("a{sv}"))
                {
                    writer.WriteDictionary(new Dictionary<string, VariantValue>
                    {
                        ["Uid"] = (ulong)user.Uid,
                        ["UserName"] = user.Login,
                        ["RealName"] = user.Name,
                        ["AccountType"] = user.Type,
                        ["Locked"] = user.Locked,
                        ["SystemAccount"] = user.System,
                        ["IconFile"] = user.Icon,
                    });
                    context.Reply(writer.CreateMessage());
                }
                break;
            case "CreateUser":
                var login = reader.ReadString();
                if (Users.Any(u => u.Login == login))
                {
                    context.ReplyError("org.freedesktop.Accounts.Error.UserExists", $"{login} is there");
                    break;
                }
                // As with useradd: no password yet.
                var made = new StandInUser { Uid = Users.Max(u => u.Uid) + 1, Login = login, Name = reader.ReadString(), Type = reader.ReadInt32(), Locked = true };
                Users.Add(made);
                Signal(Path, Name, "UserAdded", made.Path);
                ReplyPath(context, made.Path);
                break;
            case "DeleteUser":
                var gone = reader.ReadInt64();
                Calls[^1] += reader.ReadBool() ? " with files" : "";
                Users.RemoveAll(u => u.Uid == gone);
                Signal(Path, Name, "UserDeleted", $"/org/freedesktop/Accounts/User{gone}");
                Done(context);
                break;
            case "SetRealName" when user is not null:
                user.Name = reader.ReadString();
                Changed(user);
                Done(context);
                break;
            case "SetIconFile" when user is not null:
                user.Icon = reader.ReadString();
                if (Icons is { } folder && user.Icon.Length > 0)
                {
                    var kept = System.IO.Path.Combine(folder, user.Login);
                    File.Copy(user.Icon, kept, overwrite: true);
                    user.Icon = kept;
                }
                Changed(user);
                Done(context);
                break;
            case "SetAccountType" when user is not null:
                user.Type = reader.ReadInt32();
                Changed(user);
                Done(context);
                break;
            case "SetPassword" when user is not null:
                user.Hash = reader.ReadString();
                user.Locked = false;
                Changed(user);
                Done(context);
                break;
            default:
                context.ReplyUnknownMethodError();
                break;
        }
        return default;
    }

    static void ReplyPath(MethodContext context, string path)
    {
        using var writer = context.CreateReplyWriter("o");
        writer.WriteObjectPath(path);
        context.Reply(writer.CreateMessage());
    }

    static void Done(MethodContext context)
    {
        using var writer = context.CreateReplyWriter(null);
        context.Reply(writer.CreateMessage());
    }
}

/// <summary>logind, which says who is signed in.</summary>
sealed class SessionsStandIn : IPathMethodHandler
{
    public const string Name = "org.freedesktop.login1";

    public List<uint> SignedIn { get; } = [];

    public string Path => "/org/freedesktop/login1";

    public bool HandlesChildPaths => false;

    public ValueTask HandleMethodAsync(MethodContext context)
    {
        if (context.Request.MemberAsString != "ListSessions")
        {
            context.ReplyUnknownMethodError();
            return default;
        }
        using var writer = context.CreateReplyWriter("a(susso)");
        var start = writer.WriteArrayStart(DBusType.Struct);
        foreach (var uid in SignedIn)
        {
            writer.WriteStructureStart();
            writer.WriteString($"{uid}");
            writer.WriteUInt32(uid);
            writer.WriteString("somebody");
            writer.WriteString("seat0");
            writer.WriteObjectPath($"/org/freedesktop/login1/session/_{uid}");
        }
        writer.WriteArrayEnd(start);
        context.Reply(writer.CreateMessage());
        return default;
    }
}
