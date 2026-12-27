using System;
using System.Collections.Generic;
using ShippingCompany.Core;

namespace ShippingCompany.App;

public sealed class Log<T>(List<string> lines) : IObserver<T> where T : INamed
{
    public void OnNext(T value) => lines.Add("new " + value.Name);

    public void OnCompleted() => lines.Add("completed");

    public void OnError(Exception error) => lines.Add(error.Message);
}
