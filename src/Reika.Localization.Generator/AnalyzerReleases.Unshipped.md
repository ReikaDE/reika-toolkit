; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
RKL001 | Localization | Warning | StringsGenerator, message missing from a translation
RKL002 | Localization | Warning | StringsGenerator, message the source language does not have
RKL003 | Localization | Warning | StringsGenerator, translation uses other variables
RKL004 | Localization | Error | StringsGenerator, line is not Fluent
RKL005 | Localization | Error | StringsGenerator, message defined twice
RKL100 | Localization | Warning | StringLiteralAnalyzer, user-visible text in code
