using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace MultipleInheritance.Examples;

// Ready-made parts that any type can add: change notifications, a history and a recycle bin. Each has state of its own,
// which an interface can't have. Without multiple inheritance, every document would repeat their code or wrap them.

internal static class InvoiceExample
{
    public static Task Run()
    {
        var invoice = new Invoice { Title = "Invoice 17" };
        Watch(invoice);
        invoice.Total = 120;

        MoveToBin([invoice, new Note { Title = "Shopping list" }]);     // the invoice isn't paid, so it refuses

        invoice.Total = 0;
        MoveToBin([invoice]);

        Invoice restored = Restore(invoice);                            // comes back as an invoice, not just a Deletable
        restored.Total = 80;
        Console.WriteLine($"History: {string.Join(", ", invoice.Changes)}");
        return Task.CompletedTask;
    }

    /// <summary>Like data binding in a user interface: it only knows the interface, which comes from Observable.</summary>
    private static void Watch(INotifyPropertyChanged source) =>
        source.PropertyChanged += (_, e) => Console.WriteLine($"{e.PropertyName} changed");

    /// <summary>Works for everything that can be deleted, whatever else it is.</summary>
    private static void MoveToBin(IEnumerable<Deletable> items)
    {
        foreach (Deletable item in items)
        {
            string title = item is Document document ? document.Title : "Something";
            Console.WriteLine(item.Delete() ? $"{title} is in the bin" : $"{title} can't be deleted");
        }
    }

    /// <summary>Takes anything that can be deleted, and returns it as what it is.</summary>
    private static T Restore<T>(T item)
        where T : Deletable
    {
        item.Restore();
        return item;
    }
}

public class Document
{
    public string Title { get; set; } = "";
}

public class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? property = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
        return true;
    }
}

public class Tracked
{
    private readonly List<string> _changes = [];

    public IReadOnlyList<string> Changes => _changes;

    protected void Log(string change) => _changes.Add(change);
}

public class Deletable
{
    public bool IsDeleted { get; private set; }

    public virtual bool Delete() => IsDeleted = true;

    public void Restore() => IsDeleted = false;
}

/// <summary>Uses all the parts, their protected members too, and overrides one.</summary>
public partial class Invoice : Document, Observable, Tracked, Deletable
{
    private decimal _total;

    public decimal Total
    {
        get => _total;
        set
        {
            if (Set(ref _total, value))         // from Observable
            {
                Log($"total {value}");          // from Tracked
            }
        }
    }

    public override bool Delete()               // from Deletable
    {
        if (Total > 0)
        {
            return false;
        }

        Log("deleted");
        return base.Delete();
    }
}

/// <summary>Needs only one of the parts, and no code.</summary>
public partial class Note : Document, Deletable;
