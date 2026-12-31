// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Text.RegularExpressions;

namespace Reika.Services.Accounts;

/// <summary>What names users may have.</summary>
public static partial class AccountNames
{
    /// <summary>
    /// Whether a new user can have this login name: lowercase letters,
    /// digits, <c>-</c>, and <c>_</c>, up to 32, not starting with a digit
    /// or <c>-</c>. Programs disagree about anything else.
    /// </summary>
    public static bool IsLogin(string text) => Login().IsMatch(text);

    /// <summary>
    /// Whether this can be a full name. The password database has it between
    /// colons, and a comma ends it there.
    /// </summary>
    public static bool IsName(string text) =>
        text.Trim().Length is > 0 and <= 128 && !text.Any(c => c is ':' or ',' || char.IsControl(c));

    [GeneratedRegex(@"\A[a-z_][a-z0-9_-]{0,31}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Login();
}
