// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;

namespace Reika.Services;

/// <summary>
/// Runs posted work one piece at a time on a thread of its own: the context
/// a service uses when its owner gives it none (programs without a UI
/// thread, and tests).
/// </summary>
sealed class SerialContext : SynchronizationContext, IDisposable
{
    readonly BlockingCollection<(SendOrPostCallback Work, object? State)> _queue = new();

    public SerialContext(string name, Action<Exception> failed)
    {
        var thread = new Thread(() =>
        {
            SetSynchronizationContext(this);
            foreach (var (work, state) in _queue.GetConsumingEnumerable())
            {
                try
                {
                    work(state);
                }
                catch (Exception e)
                {
                    failed(e);
                }
            }
            _queue.Dispose();
        })
        { IsBackground = true, Name = name };
        thread.Start();
    }

    public override void Post(SendOrPostCallback d, object? state)
    {
        try
        {
            _queue.Add((d, state));
        }
        catch (InvalidOperationException)
        {
            // Disposed: work posted after the end is dropped.
        }
    }

    public override void Send(SendOrPostCallback d, object? state) =>
        throw new NotSupportedException("A serial context only takes posted work.");

    public override SynchronizationContext CreateCopy() => this;

    public void Dispose() => _queue.CompleteAdding();
}
