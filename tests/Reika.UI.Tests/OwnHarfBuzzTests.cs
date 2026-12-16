// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.UI.Tests;

/// <summary>
/// HarfBuzzSharp's calls stay inside it when the system's HarfBuzz is in
/// the global scope, as after the system's FreeType loaded it.
/// </summary>
public sealed class OwnHarfBuzzTests
{
    const string SystemHarfBuzz = "/usr/lib/libharfbuzz.so.0";

    [Fact]
    public void ItIsFoundAndOpenedOnce()
    {
        var path = OwnHarfBuzz.Load();
        Assert.NotNull(path);
        Assert.EndsWith("libHarfBuzzSharp.so", path, StringComparison.Ordinal);
        Assert.Same(path, OwnHarfBuzz.Load());
    }

    [Fact]
    public async Task TheGalleryShapesTextBesideTheSystemsHarfBuzz()
    {
        var program = HeadlessCompositor.Program;
        Assert.SkipWhen(program is null, "No reika-comp: set REIKA_COMP, or build the reika-comp checkout beside this one.");
        Assert.SkipUnless(File.Exists(SystemHarfBuzz), $"No {SystemHarfBuzz}");
        var cancel = TestContext.Current.CancellationToken;

        using var comp = await HeadlessCompositor.StartAsync(program!);
        // Preloaded, it is in the global scope from the start: without
        // RTLD_DEEPBIND, HarfBuzzSharp's own calls would go to it, and the
        // first text corrupts the heap.
        using var gallery = comp.Start(HeadlessCompositor.Gallery, [],
            new Dictionary<string, string> { ["LD_PRELOAD"] = SystemHarfBuzz });
        var errors = new System.Text.StringBuilder();
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        gallery.ErrorDataReceived += (_, e) => { lock (errors) errors.AppendLine(e.Data); };
        gallery.OutputDataReceived += (_, e) =>
        {
            if (e.Data?.StartsWith("window: opened", StringComparison.Ordinal) == true)
                opened.TrySetResult();
        };
        gallery.BeginErrorReadLine();
        gallery.BeginOutputReadLine();
        try
        {
            var done = await Task.WhenAny(opened.Task, gallery.WaitForExitAsync(cancel), Task.Delay(TimeSpan.FromSeconds(30), cancel));
            Assert.True(done == opened.Task, "The gallery did not open its window: " + errors);
            // Its text is laid out and drawn by now; a broken heap shows
            // up within moments.
            await Task.Delay(TimeSpan.FromSeconds(2), cancel);
            Assert.False(gallery.HasExited, "The gallery ended: " + errors);
        }
        finally
        {
            if (!gallery.HasExited)
                gallery.Kill();
            gallery.WaitForExit();
        }
    }
}
