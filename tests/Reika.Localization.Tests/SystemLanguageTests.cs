// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Localization.Tests;

[Collection(LanguageTest.Name)]
public sealed class SystemLanguageTests : IDisposable
{
    static readonly string[] Names = ["LANGUAGE", "LC_ALL", "LC_MESSAGES", "LANG"];
    readonly Dictionary<string, string?> _saved = Names.ToDictionary(n => n, Environment.GetEnvironmentVariable);

    public void Dispose()
    {
        foreach (var (name, value) in _saved)
            Environment.SetEnvironmentVariable(name, value);
    }

    [Theory]
    [InlineData(null, null, null, null, "en-US")]
    [InlineData(null, null, null, "ja_JP.UTF-8", "ja-JP")]
    [InlineData(null, null, "de_DE.UTF-8@euro", "ja_JP.UTF-8", "de-DE")]
    [InlineData(null, "C", null, "ja_JP.UTF-8", "en-US")]
    [InlineData(null, "POSIX", null, null, "en-US")]
    [InlineData("ja:en_US", "C.UTF-8", null, "de_DE.UTF-8", "ja")]
    [InlineData("", null, null, "pt_BR.UTF-8", "pt-BR")]
    public void ReadsThePosixVariables(string? language, string? all, string? messages, string? lang, string expected)
    {
        string?[] values = [language, all, messages, lang];
        for (var i = 0; i < Names.Length; i++)
            Environment.SetEnvironmentVariable(Names[i], values[i]);
        Assert.Equal(expected, Localization.SystemLanguage());
    }
}
