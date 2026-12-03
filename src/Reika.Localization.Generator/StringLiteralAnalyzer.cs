// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Reika.Localization.Generator;

/// <summary>
/// RKL100: no user-visible text as a string literal. A literal with a
/// letter in it, assigned to a property that shows text (<c>Text</c>,
/// <c>Title</c>, <c>Content</c>, …) or passed to <c>ToolTip.SetTip</c>, is
/// reported: it belongs in a Fluent catalog. Literals without letters
/// (<c>"·"</c>, <c>"42"</c>) are not text. Where a literal is right (the
/// brand glyph, say), suppress the warning there and say why.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class StringLiteralAnalyzer : DiagnosticAnalyzer
{
    internal static readonly DiagnosticDescriptor Rule = new DiagnosticDescriptor(
        "RKL100", "User-visible text in code",
        "\"{0}\" is shown to the user; put it in a Fluent catalog (i18n/en-US/*.ftl) and use the generated Strings class",
        "Localization", DiagnosticSeverity.Warning, true);

    static readonly ImmutableHashSet<string> TextProperties = ImmutableHashSet.Create(
        "Text", "Title", "Content", "Header", "PlaceholderText", "Watermark", "Tip", "ToolTip",
        "Description", "Label", "Caption", "Message", "Summary", "Body", "InnerLeftContent", "InnerRightContent");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(OnAssignment, SyntaxKind.SimpleAssignmentExpression);
        context.RegisterSyntaxNodeAction(OnInvocation, SyntaxKind.InvocationExpression);
    }

    static void OnAssignment(SyntaxNodeAnalysisContext context)
    {
        var assignment = (AssignmentExpressionSyntax)context.Node;
        var name = assignment.Left switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText,
            MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
            _ => null,
        };
        if (name is not null && TextProperties.Contains(name))
            Check(context, assignment.Right);
    }

    static void OnInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        if (invocation.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "SetTip" } && invocation.ArgumentList.Arguments.Count == 2)
            Check(context, invocation.ArgumentList.Arguments[1].Expression);
    }

    static void Check(SyntaxNodeAnalysisContext context, ExpressionSyntax value)
    {
        string? text = value switch
        {
            LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression) => literal.Token.ValueText,
            InterpolatedStringExpressionSyntax interpolated => string.Concat(
                interpolated.Contents.OfType<InterpolatedStringTextSyntax>().Select(t => t.TextToken.ValueText)),
            _ => null,
        };
        if (text is not null && text.Any(char.IsLetter))
            context.ReportDiagnostic(Diagnostic.Create(Rule, value.GetLocation(), text.Length > 40 ? text.Substring(0, 40) + "…" : text));
    }
}
