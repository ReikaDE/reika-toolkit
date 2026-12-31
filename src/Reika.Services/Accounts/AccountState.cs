// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Services.Accounts;

/// <summary>A user of this computer.</summary>
/// <param name="Uid">The user's number.</param>
/// <param name="Login">The login name.</param>
/// <param name="Name">The full name to show; the login name if there is none.</param>
/// <param name="IsAdministrator">May change the system, with their password.</param>
/// <param name="IsLocked">Has no password that works: a new user before the first one, or one that was locked.</param>
/// <param name="IsYou">The user of this program.</param>
/// <param name="Picture">The picture's file, if there is one that can be read.</param>
/// <param name="PictureTime">When that file was written: a new picture has the same path.</param>
public sealed record UserAccount(uint Uid, string Login, string Name, bool IsAdministrator, bool IsLocked, bool IsYou,
    string? Picture, DateTime PictureTime)
{
    /// <summary>The object on the bus.</summary>
    internal string Path { get; init; } = "";
}

/// <summary>The users of this computer, at one moment.</summary>
/// <param name="IsAvailable">The accounts service answers.</param>
/// <param name="Users">You first, then the others by name.</param>
public sealed record AccountState(bool IsAvailable, IReadOnlyList<UserAccount> Users)
{
    /// <summary>Nothing known.</summary>
    public static AccountState None { get; } = new(false, []);

    /// <summary>The user of this program.</summary>
    public UserAccount? You => Users.FirstOrDefault(u => u.IsYou);

    /// <summary>
    /// Whether this user is the last administrator who can sign in. Without
    /// one, nobody could change the system anymore; root does not count, as
    /// it often has no password.
    /// </summary>
    public bool IsLastAdministrator(UserAccount user) =>
        user.IsAdministrator && !Users.Any(u => u.Uid != user.Uid && u is { IsAdministrator: true, IsLocked: false });

    /// <inheritdoc/>
    public bool Equals(AccountState? other) => other is not null && IsAvailable == other.IsAvailable && Users.SequenceEqual(other.Users);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(IsAvailable, Users.Count);
}

/// <summary>How changing a user ended.</summary>
public enum AccountResult
{
    /// <summary>Done.</summary>
    Done,
    /// <summary>The password was not given, or this user may not.</summary>
    NotAllowed,
    /// <summary>Refused: it would leave no administrator who can sign in.</summary>
    LastAdministrator,
    /// <summary>Refused: you cannot delete the user you are.</summary>
    Yourself,
    /// <summary>Refused: the user is signed in.</summary>
    SignedIn,
    /// <summary>The login name is taken.</summary>
    Exists,
    /// <summary>The user is there, but could not be given the password.</summary>
    WithoutPassword,
    /// <summary>Anything else; the log says more.</summary>
    Failed,
}
