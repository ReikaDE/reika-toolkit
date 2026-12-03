// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Localization.Tests;

/// <summary>
/// Collects problems, and puts the language back after each test. The
/// language is process-wide, so these tests take turns (one collection).
/// </summary>
[Collection(Name)]
public abstract class LanguageTest : IDisposable
{
    public const string Name = "language";
    readonly string _language = Localization.Language;

    protected LanguageTest() => Localization.Problem += OnProblem;

    protected List<LocalizationProblem> Problems { get; } = [];

    void OnProblem(object? sender, LocalizationProblem problem) => Problems.Add(problem);

    public void Dispose()
    {
        Localization.Problem -= OnProblem;
        Localization.SetLanguage(_language);
        GC.SuppressFinalize(this);
    }
}
