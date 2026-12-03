// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Reika.Localization.Tests;

/// <summary>Text from <c>{l:Tr}</c>, compiled from XAML, from this assembly's catalog.</summary>
public sealed partial class LanguageView : UserControl
{
    public LanguageView() => AvaloniaXamlLoader.Load(this);
}
