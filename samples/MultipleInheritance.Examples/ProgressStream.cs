using System;
using System.IO;
using System.Threading.Tasks;

namespace MultipleInheritance.Examples;

// A file that reports how much of it is written. The code that writes only needs a Stream, and the code that shows the
// progress only needs a Progress<long>. Neither has to know the other.

internal static class ProgressStreamExample
{
    public static async Task Run()
    {
        const int Size = 300_000;
        string path = Path.GetTempFileName();
        var finished = new TaskCompletionSource();

        await using (var file = new ProgressStream(path))
        {
            Show(file, Size, finished);
            await Download(Size, file);
        }

        await finished.Task;
        File.Delete(path);
    }

    /// <summary>Progress&lt;T&gt; raises its event on the thread of the user interface or, as here, on one of the thread pool.</summary>
    private static void Show(Progress<long> progress, long size, TaskCompletionSource finished) =>
        progress.ProgressChanged += (_, written) =>
        {
            Console.WriteLine($"{100 * written / size} %");
            if (written == size)
            {
                finished.SetResult();
            }
        };

    /// <summary>Stands for any code that writes to a stream, such as <c>HttpContent.CopyToAsync</c>.</summary>
    private static async Task Download(int size, Stream target)
    {
        for (int part = 0; part < 3; part++)
        {
            await target.WriteAsync(new byte[size / 3]);
            await Task.Delay(50);       // the network
        }
    }
}

public partial class ProgressStream : FileStream, Progress<long>
{
    public ProgressStream(string path) : base(path, FileMode.Create)
    {
    }

    /// <summary>In a class that derives from FileStream, all the other ways to write end up here.</summary>
    public override void Write(byte[] buffer, int offset, int count)
    {
        base.Write(buffer, offset, count);      // from FileStream
        OnReport(Position);                     // from Progress<long>, where it's protected
    }
}
