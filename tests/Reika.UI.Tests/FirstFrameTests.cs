// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.UI.Tests;

/// <summary>A window's first frame is drawn at its output's scale, not at 1 and then again.</summary>
public sealed class FirstFrameTests
{
    [Fact]
    public async Task TheFirstFrameIsAtTheOutputsScale()
    {
        var program = HeadlessCompositor.Program;
        Assert.SkipWhen(program is null, "No reika-comp: set REIKA_COMP, or build the reika-comp checkout beside this one.");
        var cancel = TestContext.Current.CancellationToken;

        using var comp = await HeadlessCompositor.StartAsync(program!, outputs: ["960x720*1.5"]);
        using var gallery = comp.Start(HeadlessCompositor.Gallery, []);
        var errors = new System.Text.StringBuilder();
        // Not on the thread that reads the output, which WaitForExit waits for.
        var opened = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        gallery.ErrorDataReceived += (_, e) => { lock (errors) errors.AppendLine(e.Data); };
        gallery.OutputDataReceived += (_, e) =>
        {
            if (e.Data?.StartsWith("window: opened", StringComparison.Ordinal) == true)
                opened.TrySetResult(e.Data);
        };
        gallery.BeginErrorReadLine();
        gallery.BeginOutputReadLine();
        try
        {
            var done = await Task.WhenAny(opened.Task, gallery.WaitForExitAsync(cancel), Task.Delay(TimeSpan.FromSeconds(30), cancel));
            Assert.True(done == opened.Task, "The gallery did not open its window: " + errors);
            Assert.Equal("window: opened, scale 1.5", await opened.Task);
        }
        finally
        {
            if (!gallery.HasExited)
                gallery.Kill();
            gallery.WaitForExit();
        }
    }
}
