using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace MultipleInheritance.Examples;

// Work that whoever holds it can await and cancel. .NET has a class for each half: TaskCompletionSource<T> for the result,
// and CancellationTokenSource for cancelling, with its timeouts, linked tokens and callbacks.

internal static class JobExample
{
    public static async Task Run()
    {
        using Job<int> quick = Job<int>.Start(async token =>
        {
            await Task.Delay(10, token);
            return 42;
        });
        Console.WriteLine($"The quick job returned {await quick.Task}");

        List<Job<int>> slow = [Wait(minutes: 5), Wait(minutes: 10)];
        StopAll(slow);                          // a list of jobs is a list of CancellationTokenSources too
        foreach (Job<int> job in slow)
        {
            try
            {
                await job.Task;
            }
            catch (OperationCanceledException)
            {
                Console.WriteLine("A slow job was cancelled");
            }

            job.Dispose();
        }
    }

    private static Job<int> Wait(int minutes) => Job<int>.Start(async token =>
    {
        await Task.Delay(TimeSpan.FromMinutes(minutes), token);
        return minutes;
    });

    /// <summary>Stops everything when an app closes. It has never heard of jobs.</summary>
    private static void StopAll(IEnumerable<CancellationTokenSource> sources)
    {
        foreach (CancellationTokenSource source in sources)
        {
            source.Cancel();
        }
    }
}

public partial class Job<T> : TaskCompletionSource<T>, CancellationTokenSource
{
    public static Job<T> Start(Func<CancellationToken, Task<T>> work)
    {
        var job = new Job<T>();
        _ = job.Complete(work);
        return job;
    }

    private async Task Complete(Func<CancellationToken, Task<T>> work)
    {
        try
        {
            SetResult(await work(Token));       // from TaskCompletionSource<T>, and Token from CancellationTokenSource
        }
        catch (OperationCanceledException) when (IsCancellationRequested)
        {
            SetCanceled(Token);
        }
        catch (Exception e)
        {
            SetException(e);
        }
    }
}
