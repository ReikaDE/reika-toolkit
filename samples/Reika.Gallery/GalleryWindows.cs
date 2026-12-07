// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Reika.Desktop;
using Reika.Shell.Surfaces;

namespace Reika.Gallery;

/// <summary>
/// <c>--windows</c>: prints every program's windows, the desktops, the
/// primary screen, and launcher requests as they change, each window with
/// its desktop entry. <c>--windows-act</c> then drives its own window
/// through the list: desktop 2 and back, minimize, restore, and moving
/// it to desktop 3 and back.
/// </summary>
static class GalleryWindows
{
    static Applications? _apps;
    static int _step;

    public static async Task StartAsync(bool act)
    {
        _apps = Applications.Load(XdgEnvironment.FromProcess());
        ShellWindows.WindowsChanged += (_, _) =>
        {
            Console.WriteLine($"windows: {string.Join("; ", ShellWindows.Windows.Select(Describe))}");
            if (act)
                Act();
        };
        ShellWindows.DesktopsChanged += (_, _) =>
        {
            Console.WriteLine($"desktops: {string.Join(", ", ShellWindows.Desktops.Select(d => $"{d.Number} {d.Name}{(d.Active ? "*" : "")}"))}");
            if (act)
                Act();
        };
        ShellWindows.PrimaryOutputChanged += (_, _) => Console.WriteLine($"primary: {ShellWindows.PrimaryOutput}");
        ShellWindows.LauncherRequested += (_, output) => Console.WriteLine($"launcher: {output}");
        ShellWindows.Lost += (_, _) => Console.WriteLine("windows: lost");
        await ShellWindows.WhenKnownAsync();
        Console.WriteLine($"windows: known, list {ShellWindows.HasWindowList}, shell {ShellWindows.HasShell}, desktops {ShellWindows.HasDesktops}");
    }

    static string Describe(ShellToplevel w)
    {
        var entry = _apps?.ForAppId(w.AppId)?.Id ?? "-";
        return $"{w.Id} \"{w.Title}\" {w.AppId} entry {entry} desktop {w.Desktop} states {w.States} attention {w.Attention} on {string.Join(",", w.Outputs)}";
    }

    /// <summary>One step at a time, each when the last one shows.</summary>
    static void Act()
    {
        if (ShellWindows.Windows is not [var own, ..] || ShellWindows.Desktops.Count < 2)
            return;
        var active = ShellWindows.Desktops.FirstOrDefault(d => d.Active)?.Number;
        switch (_step)
        {
            case 0 when active == 1 && own.IsActive:
                _step++;
                ShellWindows.ActivateDesktop(ShellWindows.Desktops[1]);
                break;
            case 1 when active == 2:
                _step++;
                Console.WriteLine("act: on desktop 2");
                ShellWindows.ActivateDesktop(ShellWindows.Desktops[0]);
                break;
            case 2 when active == 1 && own.IsActive:
                _step++;
                ShellWindows.Toggle(own);
                break;
            case 3 when own.IsMinimized:
                _step++;
                Console.WriteLine("act: minimized");
                ShellWindows.Toggle(own);
                break;
            case 4 when !own.IsMinimized && own.IsActive:
                _step++;
                Console.WriteLine("act: restored");
                if (ShellWindows.CanMoveToDesktop && ShellWindows.Desktops.Count >= 3)
                    ShellWindows.MoveToDesktop(own, 3);
                break;
            case 5 when own.Desktop == 3:
                _step++;
                Console.WriteLine("act: moved to desktop 3");
                ShellWindows.MoveToDesktop(own, 1);
                break;
            case 6 when own.Desktop == 1:
                _step++;
                Console.WriteLine("act: moved back");
                break;
        }
    }
}
