using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace MultipleInheritance.Examples;

// Reads and writes lines of text over one network connection. In .NET that takes a StreamReader and a StreamWriter. In
// C++ it's a single 'iostream', which inherits from 'istream' and 'ostream'.

internal static class TextConnectionExample
{
    public static async Task Run()
    {
        using var listener = new TcpListener(IPAddress.Loopback, port: 0);
        listener.Start();
        Task server = Answer(listener);

        using (var client = new TcpClient())
        {
            await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
            using var connection = new TextConnection(client.GetStream());

            await connection.WriteLineAsync("time");            // from StreamWriter
            Console.WriteLine(await connection.ReadLineAsync()); // from StreamReader

            WriteTable(connection);                             // it's a TextWriter for one method,
            Console.WriteLine(CountWords(connection));          // and a TextReader for another
        }

        await server;
    }

    private static async Task Answer(TcpListener listener)
    {
        using TcpClient client = await listener.AcceptTcpClientAsync();
        using var connection = new TextConnection(client.GetStream());
        while (await connection.ReadLineAsync() is { } line)
        {
            await connection.WriteLineAsync($"You asked for: {line}");
        }
    }

    private static void WriteTable(TextWriter writer) => writer.WriteLine("prices of apples and pears");

    private static string CountWords(TextReader reader) => $"{reader.ReadLine()!.Split(' ').Length} words";
}

/// <summary>
/// Both bases need the stream. The reader is the real base class, so it gets the last argument. The writer is embedded:
/// it's created here and passed first.
/// </summary>
public partial class TextConnection : StreamReader, StreamWriter
{
    public TextConnection(Stream stream) : this(new StreamWriter(stream) { AutoFlush = true }, stream)
    {
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            AsStreamWriter.Dispose();
        }

        base.Dispose(disposing);
    }
}
