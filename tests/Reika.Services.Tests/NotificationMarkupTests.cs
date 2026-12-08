// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Reika.Services.Notifications;

namespace Reika.Services.Tests;

/// <summary>The body's markup, including what programs get wrong.</summary>
public sealed class NotificationMarkupTests
{
    [Fact]
    public void StylesBecomeRuns()
    {
        Assert.Equal(
        [
            new MarkupRun("Ada", Bold: true),
            new MarkupRun(" wrote "),
            new MarkupRun("today", Italic: true),
            new MarkupRun(": "),
            new MarkupRun("link", Underline: true),
        ], NotificationMarkup.Parse("<b>Ada</b> wrote <i>today</i>: <a href=\"https://example.com\">link</a>"));
    }

    [Fact]
    public void NestedAndUnclosedStylesAreKept()
    {
        Assert.Equal(
        [
            new MarkupRun("a", Bold: true),
            new MarkupRun("b", Bold: true, Italic: true),
            new MarkupRun("c", Bold: true),
        ], NotificationMarkup.Parse("<b>a<i>b</i>c"));
        // A close without an open changes nothing.
        Assert.Equal([new MarkupRun("x")], NotificationMarkup.Parse("</b>x"));
    }

    [Theory]
    [InlineData("a &amp; b &lt;c&gt; &quot;d&quot; &apos;e&apos;", "a & b <c> \"d\" 'e'")]
    [InlineData("&#65;&#x42;&#X43;", "ABC")]
    [InlineData("Tom & Jerry", "Tom & Jerry")]
    [InlineData("&unknown; &#xd800; &#1;", "&unknown; &#xd800; &#1;")]
    [InlineData("1 < 2 and 3 > 2", "1 < 2 and 3 > 2")]
    [InlineData("<3 you", "<3 you")]
    [InlineData("a <tag-like thing", "a <tag-like thing")]
    [InlineData("line<br>next<br/>last", "line\nnext\nlast")]
    [InlineData("<p>one</p><p>two</p>", "one\ntwo")]
    [InlineData("<img src=\"x.png\" alt=\"[photo]\"/> sent", "[photo] sent")]
    [InlineData("<span foreground=\"red\">kept text</span>", "kept text")]
    public void TextIsReadAsItIsMeant(string body, string text) =>
        Assert.Equal(text, NotificationMarkup.ToPlainText(body));

    [Fact]
    public void ALongBodyIsCut() =>
        Assert.Equal(NotificationMarkup.MaxLength, NotificationMarkup.ToPlainText(new string('x', 10_000)).Length);

    [Fact]
    public void AnEmptyBodyHasNoRuns() => Assert.Empty(NotificationMarkup.Parse(""));
}
