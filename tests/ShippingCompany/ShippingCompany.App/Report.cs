using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;

namespace ShippingCompany.App;

public sealed class Report(TextWriter output)
{
    public void Section(string title, Action<Report> write)
    {
        output.WriteLine($"# {title}");
        write(this);
    }

    public async Task SectionAsync(string title, Func<Report, Task> write)
    {
        await output.WriteLineAsync($"# {title}");
        await write(this);
    }

    /// <summary>One line: what was computed, and the result.</summary>
    public void Add(Text text, [CallerArgumentExpression(nameof(text))] string expression = "") =>
        output.WriteLine($"{(expression.StartsWith('$') ? "" : expression + ": ")}{text.ToString()}");

    public void Add<T>(T value, [CallerArgumentExpression(nameof(value))] string expression = "") =>
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{(expression.StartsWith('$') ? "" : expression + ": ")}{value}"));

    /// <summary>Builds the text of <c>$"…"</c>.</summary>
    [InterpolatedStringHandler]
    public readonly struct Text(int literalLength, int formattedCount)
    {
        private readonly StringBuilder _text = new(literalLength + formattedCount * 8);

        public void AppendLiteral(string text) => _text.Append(text);

        public void AppendFormatted<T>(T value, string? format = null) => _text.Append(Format(value, format));

        public void AppendFormatted<T>(T value, int alignment, string? format = null) =>
            _text.Append(alignment < 0 ? Format(value, format).PadRight(-alignment) : Format(value, format).PadLeft(alignment));

        public override string ToString() => _text.ToString();

        private static string Format<T>(T value, string? format) =>
            value is IFormattable formattable ? formattable.ToString(format, CultureInfo.InvariantCulture) : value?.ToString() ?? "null";
    }
}
