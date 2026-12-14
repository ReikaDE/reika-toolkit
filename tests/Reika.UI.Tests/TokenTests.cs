// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia.Media;
using Reika.UI.Controls;
using Reika.UI.Theme;

namespace Reika.UI.Tests;

public sealed class TokenTests
{
    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(12)]
    [InlineData(28)]
    public void BlurGivesTheThemesSigma(double sigma)
    {
        // Skia turns Avalonia's blur radius into sigma as 0.288675 r + 0.5.
        var radius = Shadows.BlurFor(sigma);
        Assert.Equal(sigma, (0.288675 * radius) + 0.5, 6);
    }

    [Fact]
    public void NoSigmaIsNoBlur()
    {
        Assert.Equal(0, Shadows.BlurFor(0));
        Assert.Equal(0, Shadows.BlurFor(0.3));
    }

    [Fact]
    public void ShadowLayersKeepTheirOrderAndOffsets()
    {
        var layers = new[]
        {
            new ShadowLayer(0, 1, 0, 0, Colors.Black),
            new ShadowLayer(0, 8, 12, -2, Color.FromArgb(0x80, 0, 0, 0)),
        };
        var shadows = Shadows.ToBoxShadows(layers);
        Assert.Equal(2, shadows.Count);
        Assert.Equal(1, shadows[0].OffsetY);
        Assert.Equal(0, shadows[0].Blur);
        Assert.Equal(-2, shadows[1].Spread);
        Assert.Equal(Shadows.BlurFor(12), shadows[1].Blur);
        Assert.True(Shadows.ToBoxShadows(layers, inset: true)[0].IsInset);

        var drop = Shadows.ToDropShadow(layers)!;
        Assert.Equal(Shadows.BlurFor(12), drop.BlurRadius);
        Assert.Equal(0x80 / 255.0, drop.Opacity, 3);
        Assert.Equal(255, drop.Color.A);
    }

    [Theory]
    [InlineData("en-US", "Chakra Petch", "Noto Sans JP")]
    [InlineData("ja-JP", "Chakra Petch", "Noto Sans JP")]
    [InlineData("de-DE", "Chakra Petch", "Noto Sans JP")]
    [InlineData("zh-CN", "Chakra Petch", "Noto Sans CJK SC")]
    [InlineData("zh-TW", "Chakra Petch", "Noto Sans CJK TC")]
    [InlineData("zh-HK", "Chakra Petch", "Noto Sans CJK HK")]
    [InlineData("ko-KR", "Chakra Petch", "Noto Sans CJK KR")]
    public void HanTextGetsTheLanguagesForms(string language, string first, string second)
    {
        var stack = FontStacks.For(ThemeData.BuiltIn, "ui", language);
        Assert.Equal(first, stack[0]);
        Assert.Equal(second, stack[1]);
        Assert.Equal(stack.Count, stack.Distinct().Count());
    }

    /// <summary>The user's choice of forms applies only to a UI outside Chinese, Japanese, and Korean.</summary>
    [Theory]
    [InlineData("en-US", "zh-CN", "Noto Sans CJK SC")]
    [InlineData("de-DE", "zh-TW", "Noto Sans CJK TC")]
    [InlineData("en-US", "ko", "Noto Sans CJK KR")]
    [InlineData("en-US", "ja", "Noto Sans JP")]
    [InlineData("ja-JP", "zh-CN", "Noto Sans JP")]
    [InlineData("ko-KR", "zh-CN", "Noto Sans CJK KR")]
    public void HanFormsCanBeChosen(string language, string han, string second)
    {
        var stack = FontStacks.For(ThemeData.BuiltIn, "ui", language, han);
        Assert.Equal("Chakra Petch", stack[0]);
        Assert.Equal(second, stack[1]);
        Assert.Equal(stack.Count, stack.Distinct().Count());
    }

    [Fact]
    public void GenericFamiliesBecomeTheDefault()
    {
        var family = FontStacks.ToFontFamily(["Chakra Petch", "system-ui", "sans-serif"]);
        Assert.Equal(["Chakra Petch", "$Default"], family.FamilyNames.Select(n => n));
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(1, 1.5, 2 / 1.5)]
    [InlineData(1, 1.25, 1 / 1.25)]
    [InlineData(2, 1.5, 3 / 1.5)]
    [InlineData(0.5, 1, 1)]
    [InlineData(0, 1.5, 0)]
    public void LinesAreWholeDevicePixels(double logical, double scale, double expected)
    {
        var line = Pixels.Line(logical, scale);
        Assert.Equal(expected, line, 9);
        Assert.Equal(Math.Round(line * scale), line * scale, 9);
    }
}
