using System;
using System.Collections.Generic;

namespace ShippingCompany.Core;

public abstract class Asset : INamed, IDisposable
{
    public const int MaxNameLength = 20;

    public static readonly string[] Classes = ["A", "B", "C"];

    private readonly List<string> _log = [];

    public virtual string Name
    {
        get;
        set => field = value is { Length: > 0 and <= MaxNameLength } ? value : throw new ArgumentException($"Bad name '{value}'", nameof(value));
    } = "asset";

    public abstract decimal Value { get; }

    public bool IsDisposed { get; private set; }

    public IReadOnlyList<string> History => _log;

    public event EventHandler<LogEventArgs>? Logged;

    public virtual string Describe() => Name;

    public void Log(string text)
    {
        _log.Add(text);
        OnLogged(new LogEventArgs(text));
    }

    protected virtual void OnLogged(LogEventArgs e) => Logged?.Invoke(this, e);

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        Log("asset closed");
        IsDisposed = true;
    }
}

public sealed class LogEventArgs(string text) : EventArgs
{
    public string Text { get; } = text;
}
