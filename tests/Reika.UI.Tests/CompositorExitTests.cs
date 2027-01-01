// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.UI.Tests;

/// <summary>The toolkit's first rule: a program ends with status 0 when the compositor goes away.</summary>
public sealed class CompositorExitTests
{
    [Fact]
    public async Task TheGalleryExitsWithZeroWhenTheCompositorDies()
    {
        var program = HeadlessCompositor.Program;
        Assert.SkipWhen(program is null, "No reika-comp: set REIKA_COMP, or build the reika-comp checkout beside this one.");
        var cancel = TestContext.Current.CancellationToken;

        using var comp = await HeadlessCompositor.StartAsync(program!);
        using var gallery = comp.Start(HeadlessCompositor.Gallery, []);
        var errors = new System.Text.StringBuilder();
        var ready = new TaskCompletionSource();
        gallery.ErrorDataReceived += (_, e) => { lock (errors) errors.AppendLine(e.Data); };
        gallery.OutputDataReceived += (_, e) =>
        {
            if (e.Data == "gallery: ready")
                ready.TrySetResult();
        };
        gallery.BeginErrorReadLine();
        gallery.BeginOutputReadLine();
        try
        {
            var started = await Task.WhenAny(ready.Task, gallery.WaitForExitAsync(cancel), Task.Delay(TimeSpan.FromSeconds(30), cancel));
            Assert.True(started == ready.Task, "The gallery did not start: " + errors);

            comp.Kill();

            var exited = gallery.WaitForExitAsync(cancel);
            Assert.True(await Task.WhenAny(exited, Task.Delay(TimeSpan.FromSeconds(10), cancel)) == exited,
                "The gallery is still running 10 s after the compositor died.");
            Assert.True(gallery.ExitCode == 0, $"Exit status {gallery.ExitCode}: {errors}");
        }
        finally
        {
            if (!gallery.HasExited)
                gallery.Kill();
        }
    }

    /// <summary>The exit handlers would take things away from threads that still draw.</summary>
    [Fact]
    public async Task AProgramEndsWithItsStatusAndWithoutExitHandlers()
    {
        var program = HeadlessCompositor.Program;
        Assert.SkipWhen(program is null, "No reika-comp: set REIKA_COMP, or build the reika-comp checkout beside this one.");
        var cancel = TestContext.Current.CancellationToken;

        using var comp = await HeadlessCompositor.StartAsync(program!);
        using var gallery = comp.Start(HeadlessCompositor.Gallery, ["--end", "3"]);
        var errors = gallery.StandardError.ReadToEndAsync(cancel);
        var said = gallery.StandardOutput.ReadToEndAsync(cancel);
        try
        {
            var exited = gallery.WaitForExitAsync(cancel);
            Assert.True(await Task.WhenAny(exited, Task.Delay(TimeSpan.FromSeconds(40), cancel)) == exited, "The gallery is still running.");
            Assert.True(gallery.ExitCode == 3, $"Exit status {gallery.ExitCode}: {await errors}");
            Assert.Contains("gallery: ready", await said);
            Assert.DoesNotContain("exit handlers", await said);
        }
        finally
        {
            if (!gallery.HasExited)
                gallery.Kill();
        }
    }
}
