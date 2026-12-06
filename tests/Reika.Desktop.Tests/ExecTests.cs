// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Desktop.Tests;

public class ExecTests
{
    [Theory]
    [InlineData("vim", new[] { "vim" })]
    [InlineData("  a   b  ", new[] { "a", "b" })]
    [InlineData("\"/opt/My App/app\" --x", new[] { "/opt/My App/app", "--x" })]
    [InlineData(@"sh -c ""echo \""hi\"" \$HOME \`x\` \\""", new[] { "sh", "-c", "echo \"hi\" $HOME `x` \\" })]
    [InlineData("a \"\"", new[] { "a", "" })]
    [InlineData("a 100%%", new[] { "a", "100%" })]
    public void Splits_and_unquotes(string exec, string[] args)
        => Assert.Equal(args, Exec.Arguments(exec));

    [Fact]
    public void Fills_field_codes()
    {
        string[] files = ["/a b.txt", "/c.txt"];
        Assert.Equal(["e", "/a b.txt"], Exec.Arguments("e %f", files));
        Assert.Equal(["e", "/a b.txt", "/c.txt"], Exec.Arguments("e %F", files));
        Assert.Equal(["e", "/a b.txt", "/c.txt", "--x"], Exec.Arguments("e %U --x", files));
        Assert.Equal(["e"], Exec.Arguments("e %u %d %D %n %N %v %m"));
        Assert.Equal(["e", "--icon", "ic", "--name=Ed", "/x.desktop"],
            Exec.Arguments("e %i --name=%c %k", null, "ic", "Ed", "/x.desktop"));
        Assert.Equal(["e"], Exec.Arguments("e %i"));
        Assert.Equal(["e", "--file=/a b.txt"], Exec.Arguments("e --file=%f", files));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\"open")]
    [InlineData("%F")]
    public void Refuses_what_runs_nothing(string exec)
        => Assert.Null(Exec.Arguments(exec));

    [Fact]
    public void Names_the_program()
    {
        Assert.Equal("firefox", Exec.Program("/usr/lib/firefox/firefox %u"));
        Assert.Equal("my app", Exec.Program("\"/opt/my app\" -x"));
    }
}
