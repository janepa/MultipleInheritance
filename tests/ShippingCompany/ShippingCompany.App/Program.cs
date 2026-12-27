using System;
using System.IO;

// Prints the report, or writes it to a file.
await using TextWriter output = args is [var file] ? new StreamWriter(file) : Console.Out;
await ShippingCompany.App.Office.WriteAsync(output);
