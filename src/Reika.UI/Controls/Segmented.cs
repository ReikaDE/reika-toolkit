// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia.Controls;

namespace Reika.UI.Controls;

/// <summary>
/// One choice among two to five short options, all visible (panel position,
/// grouping mode). More than five, or long ones: a <c>ComboBox</c>
/// (the design's <c>Select</c>).
/// </summary>
public class Segmented : ListBox
{
    /// <summary>Creates the control: one option is always chosen.</summary>
    public Segmented() => SelectionMode = SelectionMode.Single | SelectionMode.AlwaysSelected;

    /// <inheritdoc/>
    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey) => new SegmentedItem();

    /// <inheritdoc/>
    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey) =>
        NeedsContainer<SegmentedItem>(item, out recycleKey);
}

/// <summary>An option of a <see cref="Segmented"/>.</summary>
public class SegmentedItem : ListBoxItem
{
}
