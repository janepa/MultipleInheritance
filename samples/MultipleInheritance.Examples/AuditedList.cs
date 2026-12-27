using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace MultipleInheritance.Examples;

// Three classes of .NET in one, as in the README: a list that writes a log of everything that's added to it. It overrides
// a method of two different base classes.

internal static class AuditedListExample
{
    public static Task Run()
    {
        var list = new AuditedList();
        list.Start();                              // it's a Stopwatch,
        list.Add("first");                         // a collection,
        IProgress<string> progress = list;         // an IProgress<string>,
        progress.Report("second");
        TextWriter writer = list;                  // and a TextWriter
        writer.WriteLine("checkpoint");
        Console.Write(list.GetStringBuilder());    // the log: "0 ms: added first", and so on
        return Task.CompletedTask;
    }
}

public partial class AuditedList : ObservableCollection<string>, StringWriter, Stopwatch, IProgress<string>
{
    protected override void InsertItem(int index, string item)       // from ObservableCollection
    {
        base.InsertItem(index, item);
        WriteLine($"added {item}");
    }

    public override void WriteLine(string? value)                    // from StringWriter
        => base.WriteLine($"{ElapsedMilliseconds} ms: {value}");     // from Stopwatch

    public void Report(string value) => Add(value);                  // from IProgress<string>
}
