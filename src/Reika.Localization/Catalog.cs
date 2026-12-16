// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using Linguini.Bundle;
using Linguini.Bundle.Builder;
using Linguini.Shared.Types.Bundle;

namespace Reika.Localization;

/// <summary>
/// The messages of one assembly: Fluent files embedded as
/// <c>i18n/LOCALE/NAME.ftl</c> (the repository's
/// <c>Directory.Build.targets</c> embeds every project's <c>i18n</c>
/// folder). A message comes from the first language of the chain that has
/// it: the language asked for, then another catalog of the same language
/// (<c>ja</c> for <c>ja-JP</c>), then <see cref="Localization.SourceLanguage"/>.
/// Values in it (numbers, dates) follow the language the message came from.
/// </summary>
public sealed class Catalog
{
    static readonly ConcurrentDictionary<Assembly, Catalog> Catalogs = new();
    readonly Dictionary<string, Locale> _locales = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, Locale[]> _chains = new(StringComparer.OrdinalIgnoreCase);
    readonly Locale? _pseudo;
    readonly string _name;

    /// <summary>The catalog embedded in an assembly.</summary>
    public static Catalog For(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return Catalogs.GetOrAdd(assembly, a => new Catalog(a.GetName().Name ?? "?", Embedded(a)));
    }

    /// <summary>A catalog from Fluent sources by locale (for tests and tools).</summary>
    public Catalog(string name, IReadOnlyDictionary<string, IReadOnlyList<string>> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        _name = name;
        foreach (var (locale, texts) in sources)
            _locales[locale] = Build(locale, texts, transform: null);
        if (sources.TryGetValue(Localization.SourceLanguage, out var source))
            _pseudo = Build(Localization.SourceLanguage, source, s => Pseudo.IsDatePattern(s) ? s : Pseudo.Accent(s));
    }

    /// <summary>The languages this catalog has, besides the pseudo-locale.</summary>
    public IReadOnlyCollection<string> Languages => _locales.Keys;

    /// <summary>A message in the current language; its identifier when it is missing.</summary>
    public string Format(string id, params ReadOnlySpan<(string Name, object? Value)> args) =>
        Resolve(id, null, args)?.Text ?? Missing(id);

    /// <summary>An attribute of a message (<c>.tooltip</c>).</summary>
    public string Attribute(string id, string attribute, params ReadOnlySpan<(string Name, object? Value)> args) =>
        Resolve(id, attribute, args)?.Text ?? Missing($"{id}.{attribute}");

    /// <summary>
    /// A label with its access key marked for Avalonia (<c>_File</c>),
    /// from the message's <c>.accesskey</c> attribute. Chinese, Japanese,
    /// and Korean put the key after the label in parentheses
    /// (<c>ファイル(_F)</c>), as is usual there. Underscores in the text are
    /// escaped.
    /// </summary>
    public string Label(string id, params ReadOnlySpan<(string Name, object? Value)> args)
    {
        var pseudo = Localization.Language == Localization.PseudoLanguage;
        var found = Resolve(id, null, args, plain: pseudo);
        if (found is null)
            return Missing(id);
        var (text, locale) = found.Value;
        var label = text.Replace("_", "__", StringComparison.Ordinal);
        string? key = null;
        if (locale.Bundle.HasAttrMessage($"{id}.accesskey"))
            key = Resolve(id, "accesskey", args, plain: pseudo)?.Text;
        if (key is { Length: > 0 })
        {
            var letter = key[0];
            var at = label.IndexOf(letter.ToString(), StringComparison.OrdinalIgnoreCase);
            label = locale.Culture.TwoLetterISOLanguageName is "ja" or "zh" or "ko" || at < 0
                ? $"{label}(_{char.ToUpperInvariant(letter)})"
                : label.Insert(at, "_");
        }
        if (!pseudo)
            return label;
        // The key letter stays plain, so the key is still the one typed.
        return Pseudo.Wrap(Pseudo.Accent(label, i => i > 0 && label[i - 1] == '_'));
    }

    (string Text, Locale Locale)? Resolve(string id, string? attribute, ReadOnlySpan<(string Name, object? Value)> args, bool plain = false)
    {
        var language = Localization.Language;
        foreach (var locale in Chain(plain && language == Localization.PseudoLanguage ? Localization.SourceLanguage : language))
        {
            var has = attribute is null ? locale.Bundle.HasMessage(id) : locale.Bundle.HasAttrMessage($"{id}.{attribute}");
            if (!has)
                continue;
            var values = new Dictionary<string, IFluentType>(args.Length);
            foreach (var (name, value) in args)
                values[name] = ToFluent(value, locale.Culture);
            if (!locale.Bundle.TryGetMessage(id, attribute, values, out var errors, out var text) || text is null)
            {
                Report(id, attribute, errors);
                return null;
            }
            if (errors is { Count: > 0 })
                Report(id, attribute, errors);
            return (locale == _pseudo ? Pseudo.Wrap(text) : text, locale);
        }
        return null;
    }

    Locale[] Chain(string language) => _chains.GetOrAdd(language, l =>
    {
        if (l == Localization.PseudoLanguage)
            return _pseudo is null ? [] : [_pseudo];
        var chain = new List<Locale>();
        if (_locales.TryGetValue(l, out var exact))
            chain.Add(exact);
        var two = l.Split('-')[0];
        foreach (var (tag, locale) in _locales.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (tag.Split('-')[0].Equals(two, StringComparison.OrdinalIgnoreCase) && !chain.Contains(locale))
                chain.Add(locale);
        }
        if (_locales.TryGetValue(Localization.SourceLanguage, out var source) && !chain.Contains(source))
            chain.Add(source);
        return [.. chain];
    });

    string Missing(string id)
    {
        Localization.Report(new LocalizationProblem(id, Localization.Language, $"no message `{id}` in {_name}"));
        return id;
    }

    void Report(string id, string? attribute, IList<Linguini.Bundle.Errors.FluentError>? errors)
    {
        var full = attribute is null ? id : $"{id}.{attribute}";
        var what = errors is { Count: > 0 } ? string.Join("; ", errors.Select(e => e.ToString())) : "could not be formatted";
        Localization.Report(new LocalizationProblem(full, Localization.Language, $"{full} in {_name}: {what}"));
    }

    static IFluentType ToFluent(object? value, CultureInfo culture) => value switch
    {
        null => new FluentString(""),
        IFluentType fluent => fluent,
        string s => new FluentString(s),
        sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal =>
            new LocalizedNumber(Convert.ToDouble(value, CultureInfo.InvariantCulture), culture),
        DateTime d => new FluentString(d.ToString("D", culture)),
        DateTimeOffset d => new FluentString(d.ToString("D", culture)),
        DateOnly d => new FluentString(d.ToString("D", culture)),
        IFormattable f => new FluentString(f.ToString(null, culture)),
        _ => new FluentString(value.ToString() ?? ""),
    };

    Locale Build(string locale, IReadOnlyList<string> texts, Func<string, string>? transform)
    {
        var culture = CultureInfo.GetCultureInfo(locale);
        var step = LinguiniBuilder.Builder(false).CultureInfo(culture).AddResources(texts).SetUseIsolating(false);
        if (transform is not null)
            step = step.SetTransformFunc(transform);
        var (bundle, errors) = step.Build();
        foreach (var e in errors ?? [])
            Localization.Report(new LocalizationProblem("", locale, $"{_name} {locale}: {e}"));
        return new Locale(bundle!, culture);
    }

    static Dictionary<string, IReadOnlyList<string>> Embedded(Assembly assembly)
    {
        var sources = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in assembly.GetManifestResourceNames().Order(StringComparer.Ordinal))
        {
            // i18n/ja-JP/gallery.ftl
            var parts = name.Split('/');
            if (parts.Length != 3 || parts[0] != "i18n" || !parts[2].EndsWith(".ftl", StringComparison.Ordinal))
                continue;
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            if (!sources.TryGetValue(parts[1], out var list))
                sources[parts[1]] = list = [];
            list.Add(reader.ReadToEnd());
        }
        return sources.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)p.Value, StringComparer.OrdinalIgnoreCase);
    }

    sealed record Locale(FluentBundle Bundle, CultureInfo Culture);
}
