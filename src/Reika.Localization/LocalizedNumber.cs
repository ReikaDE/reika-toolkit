// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Globalization;
using Linguini.Shared.Types.Bundle;

namespace Reika.Localization;

/// <summary>
/// A number written with the language's grouping and decimal mark
/// (<c>1,234.5</c>, <c>1.234,5</c>). Linguini 0.11 writes numbers with the
/// invariant culture. Its resolver copies each argument through
/// <see cref="IFluentType.Copy"/> and then writes it through
/// <see cref="IFluentType.AsString"/>; both are re-implemented here, since
/// <see cref="FluentNumber"/>'s are not virtual. The equality contract stays
/// <see cref="FluentNumber"/>'s, so <c>[0]</c> and plural variants still match.
/// </summary>
internal sealed record LocalizedNumber : FluentNumber, IFluentType
{
    readonly CultureInfo _culture;

    public LocalizedNumber(double value, CultureInfo culture)
        : base((FluentNumber)value) => _culture = culture;

    protected override Type EqualityContract => typeof(FluentNumber);

    string IFluentType.AsString() => Value.ToString("#,0.##########", _culture);

    IFluentType IFluentType.Copy() => this with { };
}
