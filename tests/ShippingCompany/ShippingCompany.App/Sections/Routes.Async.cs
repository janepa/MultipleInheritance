using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ShippingCompany.Core;

namespace ShippingCompany.App;

file static class Awaiting
{
    public static TaskAwaiter<string> GetAwaiter(this Vessel vessel) => Task.Delay(1).ContinueWith(_ => vessel.Name).GetAwaiter();

    public static async IAsyncEnumerable<T> Later<T>(this IEnumerable<T> all, [EnumeratorCancellation] CancellationToken token = default) where T : Vessel
    {
        foreach (T vessel in all)
        {
            await Task.Delay(1, token);
            vessel.Log("later");
            yield return vessel;
        }
    }
}

public static partial class Routes
{
    public static async Task RunAsync(Report report)
    {
        List<Boat> boats = Boats();
        RoyalFlagship ship = Fleet.NewFlagship();
        report.Add($"{await ship} {await (Vessel)boats[1]} {await LoadAsync(ship, 5)} {await LoadAsync<Vessel>(boats[2], 1)}");

        await foreach (Vessel vessel in boats.Later())
        {
            vessel.Crew++;
        }

        IAsyncEnumerable<Vessel> stream = new List<RoyalFlagship> { ship }.Later();
        await foreach (Vessel vessel in stream.ConfigureAwait(false))
        {
            report.Add($"{vessel.History[^1]} {vessel is RoyalFlagship}");
        }

        report.Add($"{string.Join(" ", boats.Select(b => b.Crew))}");

        Task<Barge>[] builds = [BuildAsync("t1"), BuildAsync("t2")];
        Barge[] built = await Task.WhenAll(builds);
        Task<Boat> any = Task.Run<Boat>(() => new Barge { Name = "task" });
        report.Add($"{built.Length} {built[1].Name} {(await any).Kind} {(await ValueTask.FromResult(ship)).Crew}");

        Channel<Vessel> channel = Channel.CreateBounded<Vessel>(2);
        Task writing = WriteAsync(channel.Writer, boats);
        var read = new List<string>();
        await foreach (Vessel vessel in channel.Reader.ReadAllAsync())
        {
            read.Add(vessel.Name[..1]);
        }

        await writing;
        report.Add($"{string.Concat(read)}");

        using var cancellation = new CancellationTokenSource();
        try
        {
            await foreach (Boat boat in boats.Later().WithCancellation(cancellation.Token))
            {
                report.Add($"before {boat.Name}");
                await cancellation.CancelAsync();
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            report.Add($"cancelled");
        }

        var source = new TaskCompletionSource<Vessel>(TaskCreationOptions.RunContinuationsAsynchronously);
        source.SetResult(ship);
        report.Add($"{(await source.Task).Name} {await FailAsync(ship)}");
        Func<Vessel, Task<int>> crewAsync = async vessel =>
        {
            await Task.Yield();
            return vessel.Crew;
        };
        report.Add($"{await crewAsync(ship)} {await Local(ship)}");

        async ValueTask<string> Local<T>(T vessel) where T : Boat
        {
            ReadOnlySpan<char> name = vessel.Name;
            int length = name.Length;
            await Task.Yield();
            return $"{vessel.Name}{length}{boats.Count}";
        }

        static async Task<string> LoadAsync<T>(T vessel, int tons) where T : Vessel
        {
            await Task.Yield();
            for (int i = 0; i < tons; i++)
            {
                vessel.Draft += 0.5;
                await Task.Yield();
            }

            return $"{vessel.Name}@{vessel.Draft:0.0}".ToLowerInvariant();
        }

        static async Task<Barge> BuildAsync(string name)
        {
            await Task.Delay(1);
            return Barge.Build(name);
        }

        static async Task WriteAsync<T>(ChannelWriter<T> writer, IEnumerable<T> all)
        {
            foreach (T item in all)
            {
                await writer.WriteAsync(item);
            }

            writer.Complete();
        }

        static async Task<string> FailAsync(Vessel vessel)
        {
            try
            {
                await Task.Yield();
                throw new RegistryException(vessel.Name, vessel.Crew);
            }
            catch (RegistryException e) when (e.Items > 0)
            {
                return await Task.FromResult(e.Message + e.Items);
            }
            finally
            {
                await vessel;
            }
        }
    }
}
