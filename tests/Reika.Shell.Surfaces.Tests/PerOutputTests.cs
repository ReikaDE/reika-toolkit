// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;

namespace Reika.Shell.Surfaces.Tests;

/// <summary>Avalonia without a display.</summary>
public sealed class HeadlessApp : Application
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<HeadlessApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}

/// <summary>Tests that use <see cref="ShellOutputs"/>, which is static: one after another.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ShellOutputsCollection
{
    public const string Name = "ShellOutputs";
}

/// <summary>
/// <see cref="PerOutput{T}"/> with outputs set as the watcher would set them,
/// and plain windows. <see cref="ShellOutputs"/> is static, so these run one
/// after another.
/// </summary>
[Collection(ShellOutputsCollection.Name)]
public sealed class PerOutputTests
{
    static readonly Lazy<HeadlessUnitTestSession> Session = new(() => HeadlessUnitTestSession.StartNew(typeof(HeadlessApp)));

    static Task Run(Action action) => Session.Value.Dispatch(() =>
    {
        ShellOutputs.Reset();
        try
        {
            action();
        }
        finally
        {
            ShellOutputs.Reset();
        }
    }, TestContext.Current.CancellationToken);

    static ShellOutput Output(string name) => new(name, "", "", "", 1920, 1080);

    static void Set(params string[] names) => ShellOutputs.Set([.. names.Select(Output)]);

    static string Keys<T>(PerOutput<T> windows) where T : Window =>
        string.Join(" ", windows.Windows.Keys.Order(StringComparer.Ordinal));

    [Fact]
    public Task AWindowForEachOutput() => Run(() =>
    {
        Set("DP-1", "HDMI-A-1");
        using var windows = new PerOutput<Window>(o => new Window { Title = o.Name });
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("DP-1 HDMI-A-1", Keys(windows));
        Assert.All(windows.Windows, w => Assert.Equal(w.Key, w.Value.Title));
        Assert.All(windows.Windows.Values, w => Assert.True(w.IsVisible));
    });

    [Fact]
    public Task FollowsPluggingInAndOut() => Run(() =>
    {
        Set("DP-1", "HDMI-A-1");
        using var windows = new PerOutput<Window>(_ => new Window());
        var added = new List<string>();
        var removed = new List<string>();
        windows.Added += (_, w) => added.Add(NameOf(windows, w));
        windows.Removed += (_, w) => removed.Add(w.Title!);
        Dispatcher.UIThread.RunJobs();
        foreach (var (name, w) in windows.Windows)
            w.Title = name;
        var hdmi = windows.Windows["HDMI-A-1"];

        Set("DP-1", "HDMI-A-1", "DP-2");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("DP-1 DP-2 HDMI-A-1", Keys(windows));
        Assert.Equal(["DP-2"], added);

        Set("DP-1", "DP-2");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("DP-1 DP-2", Keys(windows));
        Assert.Equal(["HDMI-A-1"], removed);
        Assert.False(hdmi.IsVisible);
    });

    static string NameOf(PerOutput<Window> windows, Window window) =>
        windows.Windows.Single(w => w.Value == window).Key;

    [Fact]
    public Task AWindowClosedWhileItsOutputStaysIsMadeAgain() => Run(() =>
    {
        Set("DP-1");
        var made = 0;
        using var windows = new PerOutput<Window>(_ =>
        {
            made++;
            return new Window();
        });
        Dispatcher.UIThread.RunJobs();
        var first = windows.Windows["DP-1"];

        // As when the compositor closes it.
        first.Close();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(2, made);
        Assert.NotSame(first, windows.Windows["DP-1"]);
    });

    [Fact]
    public Task AWindowClosedWithItsOutputIsNotMadeAgain() => Run(() =>
    {
        Set("DP-1", "DP-2");
        var made = 0;
        using var windows = new PerOutput<Window>(_ =>
        {
            made++;
            return new Window();
        });
        Dispatcher.UIThread.RunJobs();

        Set("DP-1");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(2, made);
        Assert.Equal("DP-1", Keys(windows));
    });

    [Fact]
    public Task DisposingClosesEveryWindowAndStopsFollowing() => Run(() =>
    {
        Set("DP-1", "DP-2");
        var windows = new PerOutput<Window>(_ => new Window());
        Dispatcher.UIThread.RunJobs();
        var shown = windows.Windows.Values.ToList();

        windows.Dispose();
        Set("DP-1", "DP-2", "DP-3");
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(windows.Windows);
        Assert.All(shown, w => Assert.False(w.IsVisible));
    });

    [Fact]
    public Task NoOutputsNoWindows() => Run(() =>
    {
        Set();
        using var windows = new PerOutput<Window>(_ => new Window());
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(windows.Windows);

        Set("eDP-1");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("eDP-1", Keys(windows));
    });
}
