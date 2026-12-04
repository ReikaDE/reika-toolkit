// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Avalonia.Threading;

namespace Reika.Shell.Surfaces;

/// <summary>
/// One window per output, by name, following hot-plug: a window is made for
/// each output plugged in and closed when its output goes. A window the
/// compositor closes while its output stays is made again. Use on the UI
/// thread.
/// </summary>
/// <typeparam name="T">The window: a <see cref="ShellWindow"/>, or a lock window.</typeparam>
public sealed class PerOutput<T> : IDisposable
    where T : Window
{
    readonly Func<ShellOutput, T> _create;
    readonly Dictionary<string, T> _windows = new(StringComparer.Ordinal);
    bool _disposed;

    /// <summary>Makes a window for each output now (once they are known) and later.</summary>
    /// <param name="create">Makes and returns the window for an output; it is shown here.</param>
    public PerOutput(Func<ShellOutput, T> create)
    {
        ArgumentNullException.ThrowIfNull(create);
        Dispatcher.UIThread.VerifyAccess();
        _create = create;
        ShellOutputs.Changed += OnChanged;
        _ = StartAsync();
    }

    /// <summary>The windows by output name.</summary>
    public IReadOnlyDictionary<string, T> Windows => _windows;

    /// <summary>Raised after a window was made and shown for an output.</summary>
    public event EventHandler<T>? Added;

    /// <summary>Raised after a window was closed, by its output going or by the compositor.</summary>
    public event EventHandler<T>? Removed;

    async Task StartAsync()
    {
        await ShellOutputs.WhenKnownAsync();
        Sync();
    }

    void OnChanged(object? sender, EventArgs e) => Sync();

    void Sync()
    {
        if (_disposed)
            return;
        var outputs = ShellOutputs.Current;
        foreach (var name in _windows.Keys.Where(n => outputs.All(o => o.Name != n)).ToList())
            _windows[name].Close();
        foreach (var output in outputs.Where(o => !_windows.ContainsKey(o.Name)))
        {
            var window = _create(output);
            _windows[output.Name] = window;
            var name = output.Name;
            window.Closed += (_, _) =>
            {
                if (_windows.TryGetValue(name, out var w) && w == window)
                    _windows.Remove(name);
                Removed?.Invoke(this, window);
                // Closed by the compositor while its output is still there: again.
                if (!_disposed && ShellOutputs.Find(name) is not null)
                    Dispatcher.UIThread.Post(Sync);
            };
            window.Show();
            Added?.Invoke(this, window);
        }
    }

    /// <summary>Stops following the outputs and closes every window.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        ShellOutputs.Changed -= OnChanged;
        foreach (var window in _windows.Values.ToList())
            window.Close();
        _windows.Clear();
    }
}
