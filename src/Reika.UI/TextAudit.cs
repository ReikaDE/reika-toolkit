// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Reika.UI;

/// <summary>
/// With <c>REIKA_TEXT_AUDIT</c> set, writes every text that the program
/// shows, once per surface and state, to its standard output:
/// <c>text: STATE SURFACE: TEXT</c>.
/// </summary>
/// <remarks>
/// <para>States: <c>ok</c>; <c>plain</c> (Latin letters outside the
/// pseudo-locale's brackets: in the pseudo-locale, text that was not
/// translated); <c>data</c> (in a control marked with
/// <see cref="IsDataProperty"/>: names of devices, themes, programs, and
/// the like, which are not the program's text); <c>cut</c> (the text does
/// not fit: shortened, wider or taller than its control, or beyond an
/// ancestor that clips it).</para>
/// <para>Tests run the programs in the pseudo-locale with it, and fail on
/// <c>plain</c> or <c>cut</c>; in Japanese, its lines are the list of what
/// a reader checks per surface.</para>
/// </remarks>
public static partial class TextAudit
{
    /// <summary>The variable that turns it on.</summary>
    public const string Variable = "REIKA_TEXT_AUDIT";

    /// <summary>
    /// Marks a control whose text is data, not the program's own; inherited,
    /// also by its popups (a combo box's list).
    /// </summary>
    public static readonly AttachedProperty<bool> IsDataProperty =
        AvaloniaProperty.RegisterAttached<StyledElement, bool>("IsData", typeof(TextAudit), inherits: true);

    /// <summary>Whether the control's text is data.</summary>
    /// <param name="element">The control.</param>
    public static bool GetIsData(StyledElement element) => element.GetValue(IsDataProperty);

    /// <summary>Marks the control's text as data, or not.</summary>
    /// <param name="element">The control.</param>
    /// <param name="value">Whether it is data.</param>
    public static void SetIsData(StyledElement element, bool value) => element.SetValue(IsDataProperty, value);

    /// <summary>Marks the control's text as data; returns the control.</summary>
    /// <typeparam name="T">The control's type.</typeparam>
    /// <param name="element">The control.</param>
    public static T AsData<T>(this T element) where T : StyledElement
    {
        SetIsData(element, true);
        return element;
    }

    static readonly List<WeakReference<TopLevel>> Tops = [];
    static readonly HashSet<string> Written = [];
    static bool _started;

    /// <summary>Starts it if <see cref="Variable"/> is set; on the UI thread, after Avalonia's setup.</summary>
    public static void StartIfAsked()
    {
        if (_started || Environment.GetEnvironmentVariable(Variable) is not { Length: > 0 })
            return;
        _started = true;
        Control.LoadedEvent.AddClassHandler<TopLevel>((top, _) => Tops.Add(new WeakReference<TopLevel>(top)), RoutingStrategies.Direct);
        DispatcherTimer.Run(() =>
        {
            Scan();
            return true;
        }, TimeSpan.FromMilliseconds(400), DispatcherPriority.Background);
    }

    static void Scan()
    {
        Tops.RemoveAll(r => !r.TryGetTarget(out _));
        foreach (var reference in Tops.ToArray())
        {
            if (!reference.TryGetTarget(out var top) || !top.IsVisible)
                continue;
            var surface = Name(top);
            foreach (var text in top.GetVisualDescendants().OfType<TextBlock>())
            {
                if (!text.IsEffectivelyVisible || text.Bounds.Width <= 0 || Content(text) is not { } content)
                    continue;
                var line = $"text: {State(text, content, top)} {surface}: {content.ReplaceLineEndings("⏎")}";
                if (Written.Add(line))
                    Console.WriteLine(line);
            }
        }
    }

    /// <summary>A window's title, else its type; a popup's owner, else its type.</summary>
    internal static string Name(TopLevel top) => top switch
    {
        Window { Title: { Length: > 0 } title } => title,
        PopupRoot popup => popup.ParentTopLevel is { } parent && parent != popup ? $"{Name(parent)} popup" : "popup",
        _ => top.GetType().Name,
    };

    static string? Content(TextBlock text)
    {
        var content = text.Text ?? text.Inlines?.Text;
        return string.IsNullOrWhiteSpace(content) ? null : content;
    }

    static string State(TextBlock text, string content, TopLevel top)
    {
        if (Cut(text, top))
            return "cut";
        if (GetIsData(text))
            return "data";
        return Plain(content) ? "plain" : "ok";
    }

    /// <summary>Latin letters outside the pseudo-locale's brackets.</summary>
    internal static bool Plain(string text)
    {
        var rest = Bracketed().Replace(text, "");
        return rest.Any(char.IsAsciiLetter);
    }

    static bool Cut(TextBlock text, TopLevel top)
    {
        const double slack = 0.5;
        var layout = text.TextLayout;
        if (layout.TextLines.Any(l => l.HasCollapsed))
            return true;
        var inner = text.Bounds.Size.Deflate(text.Padding);
        if (layout.WidthIncludingTrailingWhitespace > inner.Width + slack && layout.Width > inner.Width + slack)
            return true;
        if (layout.Height > inner.Height + slack)
            return true;
        // Ancestors that clip it, up to a scrolling one (whose content is
        // meant to go out of view).
        if (text.TransformToVisual(top) is not { } toTop)
            return false;
        var bounds = new Rect(text.Bounds.Size).TransformToAABB(toTop);
        foreach (var ancestor in text.GetVisualAncestors().OfType<Visual>())
        {
            if (ancestor is ScrollContentPresenter || ancestor == top)
                break;
            if (!ancestor.ClipToBounds || ancestor.TransformToVisual(top) is not { } a)
                continue;
            var clip = new Rect(ancestor.Bounds.Size).TransformToAABB(a).Inflate(slack);
            if (!clip.Contains(bounds))
                return true;
        }
        return false;
    }

    // "[…·]", as Reika.Localization's pseudo-locale writes it.
    [GeneratedRegex(@"\[[^\[\]]*·\]")]
    private static partial Regex Bracketed();
}
