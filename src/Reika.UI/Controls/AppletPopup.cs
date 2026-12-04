// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Reika.UI.Controls;

/// <summary>
/// The frame of every tray applet: a chamfered card with a header (icon,
/// title, actions, close), a scrolling body, and an optional footer.
/// Escape and the close button raise <see cref="CloseRequested"/>.
/// </summary>
[TemplatePart("PART_Close", typeof(Button))]
public class AppletPopup : HeaderedContentControl
{
    /// <summary>The header's glyph (<see cref="IconGlyphs"/>).</summary>
    public static readonly StyledProperty<string?> IconProperty =
        AvaloniaProperty.Register<AppletPopup, string?>(nameof(Icon));

    /// <summary>Small buttons in the header, before the close button.</summary>
    public static readonly StyledProperty<object?> ActionsProperty =
        AvaloniaProperty.Register<AppletPopup, object?>(nameof(Actions));

    /// <summary>The footer; none when null.</summary>
    public static readonly StyledProperty<object?> FooterProperty =
        AvaloniaProperty.Register<AppletPopup, object?>(nameof(Footer));

    /// <summary>Whether the close button is shown (true).</summary>
    public static readonly StyledProperty<bool> CanCloseProperty =
        AvaloniaProperty.Register<AppletPopup, bool>(nameof(CanClose), true);

    /// <summary>Raised by Escape and the close button.</summary>
    public static readonly RoutedEvent<RoutedEventArgs> CloseRequestedEvent =
        RoutedEvent.Register<AppletPopup, RoutedEventArgs>(nameof(CloseRequested), RoutingStrategies.Bubble);

    Button? _close;

    /// <inheritdoc cref="IconProperty"/>
    public string? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }

    /// <inheritdoc cref="ActionsProperty"/>
    public object? Actions { get => GetValue(ActionsProperty); set => SetValue(ActionsProperty, value); }

    /// <inheritdoc cref="FooterProperty"/>
    public object? Footer { get => GetValue(FooterProperty); set => SetValue(FooterProperty, value); }

    /// <inheritdoc cref="CanCloseProperty"/>
    public bool CanClose { get => GetValue(CanCloseProperty); set => SetValue(CanCloseProperty, value); }

    /// <inheritdoc cref="CloseRequestedEvent"/>
    public event EventHandler<RoutedEventArgs>? CloseRequested
    {
        add => AddHandler(CloseRequestedEvent, value);
        remove => RemoveHandler(CloseRequestedEvent, value);
    }

    /// <inheritdoc/>
    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (_close is not null)
            _close.Click -= OnClose;
        _close = e.NameScope.Find<Button>("PART_Close");
        if (_close is not null)
            _close.Click += OnClose;
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape && CanClose)
        {
            e.Handled = true;
            RaiseEvent(new RoutedEventArgs(CloseRequestedEvent));
        }
    }

    void OnClose(object? sender, RoutedEventArgs e) => RaiseEvent(new RoutedEventArgs(CloseRequestedEvent));
}
