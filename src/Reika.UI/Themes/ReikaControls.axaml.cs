// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia.Markup.Xaml;
using Avalonia.Styling;

namespace Reika.UI.Themes;

/// <summary>Reika's control themes, compiled from XAML.</summary>
public sealed partial class ReikaControls : Styles
{
    /// <summary>Loads the control themes.</summary>
    public ReikaControls() => AvaloniaXamlLoader.Load(this);
}
