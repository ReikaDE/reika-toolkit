// SPDX-FileCopyrightText: 2026 ReikaDE contributors
// SPDX-License-Identifier: MIT

namespace Reika.Services;

/// <summary>How a call made with <see cref="Calls"/> ended.</summary>
enum CallOutcome
{
    Ok,
    TimedOut,
    Failed,
}

/// <summary>The result of a call made with <see cref="Calls"/>: never an exception.</summary>
readonly record struct CallResult<T>(CallOutcome Outcome, T? Value, string? Problem)
{
    public bool Ok => Outcome == CallOutcome.Ok;
}

/// <summary>
/// D-Bus calls with a time limit chosen by whoever waits for them. Every
/// reply is untrusted: an error, an exception while reading the reply, or no
/// reply in time is a result, never an exception that escapes.
/// </summary>
static class Calls
{
    public static async Task<CallResult<T>> Run<T>(Func<Task<T>> call, TimeSpan limit)
    {
        Task<T> task;
        try
        {
            task = call();
        }
        catch (Exception e)
        {
            return new(CallOutcome.Failed, default, Describe(e));
        }
        try
        {
            return new(CallOutcome.Ok, await task.WaitAsync(limit), null);
        }
        catch (TimeoutException) when (!task.IsCompleted)
        {
            // A late failure must not reach the unobserved-exception handler.
            _ = task.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return new(CallOutcome.TimedOut, default, $"no answer in {limit.TotalMilliseconds:F0} ms");
        }
        catch (Exception e)
        {
            return new(CallOutcome.Failed, default, Describe(e));
        }
    }

    public static Task<CallResult<bool>> Run(Func<Task> call, TimeSpan limit) =>
        Run(async () =>
        {
            await call().ConfigureAwait(false);
            return true;
        }, limit);

    static string Describe(Exception e) => $"{e.GetType().Name}: {e.Message}";
}
