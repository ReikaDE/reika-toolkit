// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Markup.Xaml;

namespace Reika.Localization;

/// <summary>
/// A message in XAML that follows language changes:
/// <c>&lt;TextBlock Text="{l:Tr gallery-title}"/&gt;</c>, with
/// <c>xmlns:l="using:Reika.Localization"</c>. The message comes from the
/// catalog of the assembly the XAML is in. Messages with variables are bound
/// from code, through the generated <c>Strings</c> class.
/// </summary>
public sealed class TrExtension : MarkupExtension
{
    /// <summary>For XAML.</summary>
    public TrExtension()
    {
    }

    /// <summary>For XAML: <c>{l:Tr message-id}</c>.</summary>
    public TrExtension(string id) => Id = id;

    /// <summary>The message.</summary>
    public string Id { get; set; } = "";

    /// <summary>An attribute of the message instead of its value.</summary>
    public string? Attribute { get; set; }

    /// <summary>
    /// In capitals, for the design's <c>label</c> style (category headers),
    /// with the language's rules for case.
    /// </summary>
    public bool Upper { get; set; }

    /// <summary>The value as a label with its access key (<see cref="Catalog.Label"/>).</summary>
    public bool Label { get; set; }

    /// <inheritdoc/>
    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var root = (serviceProvider.GetService(typeof(IRootObjectProvider)) as IRootObjectProvider)?.RootObject
            ?? throw new InvalidOperationException("{l:Tr} needs the XAML's root object to find its catalog.");
        var catalog = Catalog.For(root.GetType().Assembly);
        var id = Id;
        var attribute = Attribute;
        var label = Label;
        var upper = Upper;
        return Localization.Observe(() =>
        {
            var text = label ? catalog.Label(id) : attribute is null ? catalog.Format(id) : catalog.Attribute(id, attribute);
            return upper ? text.ToUpper(Localization.Culture) : text;
        }).ToBinding();
    }
}
