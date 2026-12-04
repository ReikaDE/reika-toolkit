// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Reika.UI.Controls;

/// <summary>The tone of a <see cref="DialogCard"/>: its top edge and icon.</summary>
public enum DialogTone
{
    /// <summary><c>cyan</c>: a question or information.</summary>
    Info,
    /// <summary><c>amber</c>: something needs attention.</summary>
    Attention,
    /// <summary><c>danger</c>: something will be lost.</summary>
    Danger,
}

/// <summary>
/// A small chamfered card that asks one question with two or three answers.
/// The safe answer comes first in <see cref="Actions"/>, the primary (or
/// danger) answer last; a third, non-committal one goes at the far left.
/// Escape raises <see cref="CloseRequested"/>, which should mean the safe
/// answer.
/// </summary>
[PseudoClasses(":info", ":attention", ":danger")]
public class DialogCard : HeaderedContentControl
{
    /// <summary>The tone.</summary>
    public static readonly StyledProperty<DialogTone> ToneProperty =
        AvaloniaProperty.Register<DialogCard, DialogTone>(nameof(Tone));

    /// <summary>The glyph beside the title; by the tone when null (<c>info</c> or <c>warning</c>).</summary>
    public static readonly StyledProperty<string?> IconProperty =
        AvaloniaProperty.Register<DialogCard, string?>(nameof(Icon));

    /// <summary>The answers, at the right.</summary>
    public static readonly StyledProperty<object?> ActionsProperty =
        AvaloniaProperty.Register<DialogCard, object?>(nameof(Actions));

    /// <summary>A non-committal answer at the far left (a ghost button).</summary>
    public static readonly StyledProperty<object?> ExtraActionProperty =
        AvaloniaProperty.Register<DialogCard, object?>(nameof(ExtraAction));

    /// <summary>The glyph shown: <see cref="Icon"/>, or the tone's.</summary>
    public static readonly DirectProperty<DialogCard, string> ShownIconProperty =
        AvaloniaProperty.RegisterDirect<DialogCard, string>(nameof(ShownIcon), d => d.ShownIcon);

    /// <summary>Raised by Escape.</summary>
    public static readonly RoutedEvent<RoutedEventArgs> CloseRequestedEvent =
        RoutedEvent.Register<DialogCard, RoutedEventArgs>(nameof(CloseRequested), RoutingStrategies.Bubble);

    string _shownIcon = "info";

    /// <summary>Creates a card with the info tone.</summary>
    public DialogCard() => UpdateTone();

    /// <inheritdoc cref="ToneProperty"/>
    public DialogTone Tone { get => GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

    /// <inheritdoc cref="IconProperty"/>
    public string? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }

    /// <inheritdoc cref="ActionsProperty"/>
    public object? Actions { get => GetValue(ActionsProperty); set => SetValue(ActionsProperty, value); }

    /// <inheritdoc cref="ExtraActionProperty"/>
    public object? ExtraAction { get => GetValue(ExtraActionProperty); set => SetValue(ExtraActionProperty, value); }

    /// <inheritdoc cref="ShownIconProperty"/>
    public string ShownIcon { get => _shownIcon; private set => SetAndRaise(ShownIconProperty, ref _shownIcon, value); }

    /// <inheritdoc cref="CloseRequestedEvent"/>
    public event EventHandler<RoutedEventArgs>? CloseRequested
    {
        add => AddHandler(CloseRequestedEvent, value);
        remove => RemoveHandler(CloseRequestedEvent, value);
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ToneProperty || change.Property == IconProperty)
            UpdateTone();
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape)
        {
            e.Handled = true;
            RaiseEvent(new RoutedEventArgs(CloseRequestedEvent));
        }
    }

    void UpdateTone()
    {
        PseudoClasses.Set(":info", Tone == DialogTone.Info);
        PseudoClasses.Set(":attention", Tone == DialogTone.Attention);
        PseudoClasses.Set(":danger", Tone == DialogTone.Danger);
        ShownIcon = Icon ?? (Tone == DialogTone.Info ? "info" : "warning");
    }
}
