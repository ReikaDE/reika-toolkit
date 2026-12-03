// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Reika.Localization.Generator;

/// <summary>
/// Turns a project's Fluent catalogs (<c>i18n/LOCALE/*.ftl</c>, passed as
/// additional files) into a <c>Strings</c> class with one typed accessor per
/// message of the source language, so a misspelled message does not
/// compile, and checks the translations against the source.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class StringsGenerator : IIncrementalGenerator
{
    internal const string SourceLanguage = "en-US";

    internal static readonly DiagnosticDescriptor Missing = new DiagnosticDescriptor(
        "RKL001", "Message missing from a translation",
        "{0} has no message `{1}`; the {2} text is shown instead", "Localization", DiagnosticSeverity.Warning, true);

    internal static readonly DiagnosticDescriptor Extra = new DiagnosticDescriptor(
        "RKL002", "Message the source language does not have",
        "`{0}` is not a message in {1}", "Localization", DiagnosticSeverity.Warning, true);

    internal static readonly DiagnosticDescriptor Variables = new DiagnosticDescriptor(
        "RKL003", "Translation uses other variables",
        "`{0}` uses {1} here, but {2} in {3}", "Localization", DiagnosticSeverity.Warning, true);

    internal static readonly DiagnosticDescriptor Syntax = new DiagnosticDescriptor(
        "RKL004", "Line is not Fluent",
        "{0}", "Localization", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor Duplicate = new DiagnosticDescriptor(
        "RKL005", "Message defined twice",
        "`{0}` is already defined in {1} (line {2})", "Localization", DiagnosticSeverity.Error, true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var files = context.AdditionalTextsProvider
            .Where(f => f.Path.EndsWith(".ftl", System.StringComparison.Ordinal) && LocaleOf(f.Path) is not null)
            .Select((f, ct) => new FtlFile(f.Path, LocaleOf(f.Path)!, f.GetText(ct)?.ToString() ?? ""))
            .Collect();
        var ns = context.AnalyzerConfigOptionsProvider.Combine(context.CompilationProvider).Select((p, _) =>
            p.Left.GlobalOptions.TryGetValue("build_property.RootNamespace", out var root) && root.Length > 0
                ? root
                : p.Right.AssemblyName ?? "Generated");
        context.RegisterSourceOutput(files.Combine(ns), (spc, input) => Generate(spc, input.Left, input.Right));
    }

    /// <summary><c>…/i18n/ja-JP/shell.ftl</c> → <c>ja-JP</c>.</summary>
    static string? LocaleOf(string path)
    {
        var dir = Path.GetDirectoryName(path);
        var parent = dir is null ? null : Path.GetDirectoryName(dir);
        return parent is not null && Path.GetFileName(parent) == "i18n" ? Path.GetFileName(dir) : null;
    }

    static void Generate(SourceProductionContext spc, ImmutableArray<FtlFile> files, string ns)
    {
        if (files.IsEmpty)
            return;
        var byLocale = new Dictionary<string, Dictionary<string, (FluentMessage Message, FtlFile File)>>();
        foreach (var file in files.OrderBy(f => f.Path, System.StringComparer.Ordinal))
        {
            var (messages, errors) = FluentFile.Parse(file.Text);
            foreach (var e in errors)
                spc.ReportDiagnostic(Diagnostic.Create(Syntax, At(file, e.Line), e.Message));
            if (!byLocale.TryGetValue(file.Locale, out var known))
                byLocale[file.Locale] = known = new Dictionary<string, (FluentMessage, FtlFile)>();
            foreach (var m in messages)
            {
                if (known.TryGetValue(m.Id, out var first))
                    spc.ReportDiagnostic(Diagnostic.Create(Duplicate, At(file, m.Line), m.Id, Path.GetFileName(first.File.Path), first.Message.Line + 1));
                else
                    known[m.Id] = (m, file);
            }
        }
        if (!byLocale.TryGetValue(SourceLanguage, out var source))
            return;

        foreach (var pair in byLocale.Where(p => p.Key != SourceLanguage).OrderBy(p => p.Key, System.StringComparer.Ordinal))
        {
            var translation = pair.Value;
            var firstFile = files.Where(f => f.Locale == pair.Key).OrderBy(f => f.Path, System.StringComparer.Ordinal).First();
            foreach (var id in source.Keys.Where(id => !translation.ContainsKey(id)).OrderBy(id => id, System.StringComparer.Ordinal))
                spc.ReportDiagnostic(Diagnostic.Create(Missing, At(firstFile, 0), pair.Key, id, SourceLanguage));
            foreach (var t in translation.Values.OrderBy(v => v.Message.Line))
            {
                if (!source.TryGetValue(t.Message.Id, out var s))
                {
                    spc.ReportDiagnostic(Diagnostic.Create(Extra, At(t.File, t.Message.Line), t.Message.Id, SourceLanguage));
                    continue;
                }
                var want = new HashSet<string>(s.Message.Variables);
                if (!want.SetEquals(t.Message.Variables))
                    spc.ReportDiagnostic(Diagnostic.Create(Variables, At(t.File, t.Message.Line),
                        t.Message.Id, List(t.Message.Variables), List(s.Message.Variables), SourceLanguage));
            }
        }

        spc.AddSource("Strings.g.cs", SourceText.From(Emit(ns, source.Values.Select(v => v.Message)), Encoding.UTF8));
    }

    static string List(IEnumerable<string> variables)
    {
        var list = variables.Select(v => "$" + v).ToList();
        return list.Count == 0 ? "no variables" : string.Join(", ", list);
    }

    internal static string Emit(string ns, IEnumerable<FluentMessage> messages)
    {
        var b = new StringBuilder();
        b.AppendLine("// <auto-generated/> by Reika.Localization.Generator from i18n/" + SourceLanguage + "/*.ftl");
        b.AppendLine("#nullable enable");
        b.AppendLine($"namespace {ns};");
        b.AppendLine();
        b.AppendLine("/// <summary>The messages of this assembly's catalog, in the current language.</summary>");
        b.AppendLine("internal static partial class Strings");
        b.AppendLine("{");
        b.AppendLine("    static readonly global::Reika.Localization.Catalog __catalog = global::Reika.Localization.Catalog.For(typeof(Strings).Assembly);");
        b.AppendLine();
        b.AppendLine("    /// <summary>This assembly's catalog.</summary>");
        b.AppendLine("    public static global::Reika.Localization.Catalog Catalog => __catalog;");
        var sorted = messages.OrderBy(m => m.Id, System.StringComparer.Ordinal).ToList();
        foreach (var m in sorted)
        {
            var name = Pascal(m.Id);
            b.AppendLine();
            b.AppendLine($"    /// <summary>Message <c>{m.Id}</c>.</summary>");
            Accessor(b, name, "Format", m);
            if (m.Attributes.Contains("accesskey"))
            {
                b.AppendLine($"    /// <summary>Message <c>{m.Id}</c> as a label with its access key.</summary>");
                Accessor(b, name + "Label", "Label", m);
            }
        }
        b.AppendLine();
        b.AppendLine("    /// <summary>Message identifiers, for code that needs them as strings.</summary>");
        b.AppendLine("    public static class Keys");
        b.AppendLine("    {");
        foreach (var m in sorted)
            b.AppendLine($"        public const string {Pascal(m.Id)} = \"{m.Id}\";");
        b.AppendLine("    }");
        b.AppendLine("}");
        return b.ToString();
    }

    static void Accessor(StringBuilder b, string name, string method, FluentMessage m)
    {
        if (m.Variables.Count == 0)
        {
            b.AppendLine($"    public static string {name} => __catalog.{method}(\"{m.Id}\");");
            return;
        }
        var parameters = string.Join(", ", m.Variables.Select(v => "object? " + Camel(v)));
        var args = string.Join(", ", m.Variables.Select(v => $"(\"{v}\", {Camel(v)})"));
        b.AppendLine($"    public static string {name}({parameters}) => __catalog.{method}(\"{m.Id}\", {args});");
    }

    internal static string Pascal(string id) =>
        string.Concat(id.Split(new[] { '-', '_' }, System.StringSplitOptions.RemoveEmptyEntries)
            .Select(p => char.ToUpperInvariant(p[0]) + p.Substring(1)));

    static string Camel(string variable)
    {
        var p = Pascal(variable);
        var name = char.ToLowerInvariant(p[0]) + p.Substring(1);
        return Microsoft.CodeAnalysis.CSharp.SyntaxFacts.GetKeywordKind(name) == Microsoft.CodeAnalysis.CSharp.SyntaxKind.None ? name : "@" + name;
    }

    static Location At(FtlFile file, int line)
    {
        var lines = SourceText.From(file.Text).Lines;
        var span = line < lines.Count ? lines[line].Span : new TextSpan(0, 0);
        var position = new LinePositionSpan(new LinePosition(line, 0), new LinePosition(line, span.Length));
        return Location.Create(file.Path, span, position);
    }

    sealed class FtlFile : System.IEquatable<FtlFile>
    {
        public FtlFile(string path, string locale, string text)
        {
            Path = path;
            Locale = locale;
            Text = text;
        }

        public string Path { get; }
        public string Locale { get; }
        public string Text { get; }

        public bool Equals(FtlFile? other) => other is not null && Path == other.Path && Locale == other.Locale && Text == other.Text;
        public override bool Equals(object? obj) => Equals(obj as FtlFile);
        public override int GetHashCode() => Path.GetHashCode() ^ Text.GetHashCode();
    }
}
