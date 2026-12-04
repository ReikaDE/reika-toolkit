// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Globalization;

namespace Reika.Localization;

/// <summary>
/// The language every catalog formats in, and switching it while the
/// program runs. Change it on the UI thread: <see cref="LanguageChanged"/>
/// is raised there, and text bound with <see cref="Observe"/> or
/// <c>{l:Tr}</c> follows at once.
/// </summary>
public static class Localization
{
    /// <summary>The language every message comes from first.</summary>
    public const string SourceLanguage = "en-US";

    /// <summary>
    /// The pseudo-locale: the source text with accents, padding, and
    /// brackets, to find text that is not translatable and text that does
    /// not fit.
    /// </summary>
    public const string PseudoLanguage = "qps-ploc";

    static string _language = SystemLanguage();

    /// <summary>The language asked for, as a BCP 47 tag (<c>ja-JP</c>).</summary>
    public static string Language => _language;

    /// <summary>
    /// The culture of <see cref="Language"/> (case rules, formats); the
    /// invariant culture for the pseudo-locale and unknown tags.
    /// </summary>
    public static CultureInfo Culture
    {
        get
        {
            try
            {
                return _language == PseudoLanguage ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(_language);
            }
            catch (CultureNotFoundException)
            {
                return CultureInfo.InvariantCulture;
            }
        }
    }

    /// <summary>Raised after <see cref="Language"/> changes, on the thread that changed it.</summary>
    public static event EventHandler? LanguageChanged;

    /// <summary>
    /// Raised when a message is missing or cannot be formatted. The text
    /// shown is then the message's identifier; tests turn this into failures.
    /// </summary>
    public static event EventHandler<LocalizationProblem>? Problem;

    /// <summary>Switches the language; text bound to messages follows.</summary>
    public static void SetLanguage(string language)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(language);
        language = Normalize(language);
        if (language == _language)
            return;
        _language = language;
        LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Text that is formatted now and again after every language change, for
    /// bindings: <c>text.Bind(TextBlock.TextProperty, Localization.Observe(() => Strings.Greeting(name)))</c>.
    /// </summary>
    public static IObservable<string> Observe(Func<string> text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new LocalizedText(text);
    }

    /// <summary>
    /// The user's language from the environment, as POSIX programs read it:
    /// the first of <c>LANGUAGE</c>, <c>LC_ALL</c>, <c>LC_MESSAGES</c>, and
    /// <c>LANG</c> that is set (<c>ja_JP.UTF-8</c> becomes <c>ja-JP</c>);
    /// the source language for <c>C</c> and <c>POSIX</c>.
    /// </summary>
    public static string SystemLanguage()
    {
        foreach (var name in new[] { "LANGUAGE", "LC_ALL", "LC_MESSAGES", "LANG" })
        {
            var value = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrEmpty(value))
                continue;
            // LANGUAGE is a list: "ja:en".
            var first = value.Split(':')[0];
            var tag = first.Split('.')[0].Split('@')[0];
            if (tag is "C" or "POSIX" || tag.Length == 0)
                return SourceLanguage;
            return Normalize(tag);
        }
        return SourceLanguage;
    }

    /// <summary><c>ja_JP</c> and <c>ja-jp</c> become <c>ja-JP</c>.</summary>
    internal static string Normalize(string tag)
    {
        tag = tag.Replace('_', '-');
        // .NET would write it qps-Ploc (a script); it is a tag of its own here.
        if (tag.Equals(PseudoLanguage, StringComparison.OrdinalIgnoreCase))
            return PseudoLanguage;
        try
        {
            return CultureInfo.GetCultureInfo(tag).Name is { Length: > 0 } name ? name : tag;
        }
        catch (CultureNotFoundException)
        {
            return tag;
        }
    }

    internal static void Report(LocalizationProblem problem) => Problem?.Invoke(null, problem);

    sealed class LocalizedText(Func<string> text) : IObservable<string>
    {
        public IDisposable Subscribe(IObserver<string> observer)
        {
            void OnChanged(object? sender, EventArgs e) => observer.OnNext(text());
            LanguageChanged += OnChanged;
            observer.OnNext(text());
            return new Unsubscribe(() => LanguageChanged -= OnChanged);
        }
    }

    sealed class Unsubscribe(Action action) : IDisposable
    {
        Action? _action = action;

        public void Dispose() => Interlocked.Exchange(ref _action, null)?.Invoke();
    }
}

/// <summary>A message that is missing or could not be formatted.</summary>
/// <param name="Id">The message (with <c>.attribute</c> when it is one).</param>
/// <param name="Language">The language asked for.</param>
/// <param name="Description">What went wrong.</param>
public sealed record LocalizationProblem(string Id, string Language, string Description);
