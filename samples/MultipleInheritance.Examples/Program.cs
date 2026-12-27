using System;
using System.Linq;
using System.Threading.Tasks;
using MultipleInheritance.Examples;

// Each example has a file of its own.
//   dotnet run                           runs all of them
//   dotnet run -- Vehicles Invoice       runs only these

(string Name, Func<Task> Run)[] examples =
[
    ("Vehicles", VehiclesExample.Run),
    ("Invoice", InvoiceExample.Run),
    ("TextConnection", TextConnectionExample.Run),
    ("Job", JobExample.Run),
    ("ProgressStream", ProgressStreamExample.Run),
    ("Exceptions", ExceptionsExample.Run),
    ("AuditedList", AuditedListExample.Run),
    ("Pixel", PixelExample.Run),
];

foreach (string unknown in args.Except(examples.Select(e => e.Name), StringComparer.OrdinalIgnoreCase))
{
    Console.WriteLine($"There's no example '{unknown}'. Choose from: {string.Join(", ", examples.Select(e => e.Name))}");
}

foreach ((string name, Func<Task> run) in examples)
{
    if (args.Length == 0 || args.Contains(name, StringComparer.OrdinalIgnoreCase))
    {
        Console.WriteLine($"== {name} ==");
        await run();
        Console.WriteLine();
    }
}
