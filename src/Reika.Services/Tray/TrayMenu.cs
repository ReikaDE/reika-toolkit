// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Reika.Services.Tray.Proxies;
using Tmds.DBus.Protocol;

namespace Reika.Services.Tray;

/// <summary>What became of asking for a menu.</summary>
public enum TrayMenuState
{
    /// <summary>Its entries are here.</summary>
    Ready,

    /// <summary>The program did not answer in time.</summary>
    NotResponding,

    /// <summary>The program's answer could not be read.</summary>
    Broken,

    /// <summary>The item has no menu the tray shows, and was asked to show its own.</summary>
    ShownByItem,
}

/// <summary>What a menu entry is.</summary>
public enum TrayMenuEntryKind
{
    /// <summary>Something to click, or a submenu.</summary>
    Item,

    /// <summary>A line between entries.</summary>
    Separator,
}

/// <summary>How a menu entry toggles.</summary>
public enum TrayMenuToggle
{
    /// <summary>It does not.</summary>
    None,

    /// <summary>A check box.</summary>
    Check,

    /// <summary>One of a group of radio entries.</summary>
    Radio,
}

/// <summary>One entry of a tray menu.</summary>
/// <param name="Id">The program's id for it.</param>
/// <param name="Kind">An item or a separator.</param>
/// <param name="Label">
/// Its text, with <c>_</c> before the access key and <c>__</c> for an
/// underscore, as Avalonia's menus read it.
/// </param>
/// <param name="Enabled">Whether it can be clicked.</param>
/// <param name="Visible">Whether it is shown.</param>
/// <param name="Toggle">How it toggles.</param>
/// <param name="Checked">Whether it is on.</param>
/// <param name="IconName">A freedesktop icon name; may be empty.</param>
/// <param name="Children">A submenu's entries.</param>
public sealed record TrayMenuEntry(
    int Id,
    TrayMenuEntryKind Kind,
    string Label,
    bool Enabled,
    bool Visible,
    TrayMenuToggle Toggle,
    bool Checked,
    string IconName,
    IReadOnlyList<TrayMenuEntry> Children);

/// <summary>An item's menu (a <c>com.canonical.dbusmenu</c>), as it was when asked for.</summary>
public sealed class TrayMenu
{
    const int DeepestSubmenu = 16;

    readonly TrayItem? _item;
    readonly dbusmenu? _proxy;

    internal TrayMenu(TrayItem item, dbusmenu proxy, IReadOnlyList<TrayMenuEntry> entries)
    {
        _item = item;
        _proxy = proxy;
        Entries = entries;
        State = TrayMenuState.Ready;
    }

    TrayMenu(TrayMenuState state, string? problem)
    {
        State = state;
        Problem = problem;
        Entries = [];
    }

    internal static TrayMenu Without(TrayMenuState state, string? problem) => new(state, problem);

    /// <summary>Whether the entries are here.</summary>
    public TrayMenuState State { get; }

    /// <summary>Why there are no entries, in English, for logs.</summary>
    public string? Problem { get; }

    /// <summary>The entries, top to bottom.</summary>
    public IReadOnlyList<TrayMenuEntry> Entries { get; }

    /// <summary>Tells the program an entry was clicked. False if it did not take it.</summary>
    public Task<bool> ClickAsync(TrayMenuEntry entry) =>
        _item is null || _proxy is null ? Task.FromResult(false) : _item.MenuEventAsync(_proxy, entry.Id, "clicked");

    /// <summary>The entries of a GetLayout reply; throws on anything malformed.</summary>
    internal static TrayMenuEntry[] Read(VariantValue[] children, int depth = 0)
    {
        if (depth > DeepestSubmenu)
            throw new InvalidDataException($"submenus deeper than {DeepestSubmenu}");
        return children.Select(c => Entry(c, depth)).ToArray();
    }

    static TrayMenuEntry Entry(VariantValue node, int depth)
    {
        node = Unwrap(node);
        var id = node.GetItem(0).GetInt32();
        var properties = node.GetItem(1).GetDictionary<string, VariantValue>();
        var children = node.GetItem(2).GetArray<VariantValue>();

        string Text(string key) => properties.TryGetValue(key, out var v) && Unwrap(v) is { Type: VariantValueType.String } s ? s.GetString() : "";
        bool Flag(string key, bool otherwise) => properties.TryGetValue(key, out var v) && Unwrap(v) is { Type: VariantValueType.Bool } b ? b.GetBool() : otherwise;
        int Number(string key) => properties.TryGetValue(key, out var v) && Unwrap(v) is { Type: VariantValueType.Int32 } i ? i.GetInt32() : 0;

        var kind = Text("type") == "separator" ? TrayMenuEntryKind.Separator : TrayMenuEntryKind.Item;
        var toggle = Text("toggle-type") switch
        {
            "checkmark" => TrayMenuToggle.Check,
            "radio" => TrayMenuToggle.Radio,
            _ => TrayMenuToggle.None,
        };
        return new TrayMenuEntry(id, kind, Text("label"), Flag("enabled", true), Flag("visible", true), toggle,
            toggle != TrayMenuToggle.None && Number("toggle-state") == 1, Text("icon-name"),
            kind == TrayMenuEntryKind.Separator ? [] : Read(children, depth + 1));
    }

    static VariantValue Unwrap(VariantValue value) =>
        value.Type == VariantValueType.Variant ? value.GetVariantValue() : value;
}
