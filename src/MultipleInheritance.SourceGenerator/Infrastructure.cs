using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace System.Runtime.CompilerServices
{
    /// <summary>Polyfill so records compile on netstandard2.0.</summary>
    internal static class IsExternalInit
    {
    }
}

namespace MultipleInheritance.SourceGenerator
{
    /// <summary>Immutable array with value equality, so pipeline outputs cache correctly.</summary>
    internal readonly struct EquatableArray<T>(IEnumerable<T> items) : IEquatable<EquatableArray<T>>, IEnumerable<T>
        where T : IEquatable<T>
    {
        private readonly T[]? _items = items.ToArray();

        public static EquatableArray<T> Empty => default;

        public int Count => _items?.Length ?? 0;

        public bool Equals(EquatableArray<T> other) =>
            (_items ?? []).SequenceEqual(other._items ?? []);

        public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

        public override int GetHashCode()
        {
            int hash = 17;
            foreach (T item in _items ?? [])
            {
                hash = unchecked((hash * 31) + (item?.GetHashCode() ?? 0));
            }

            return hash;
        }

        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)(_items ?? [])).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>A <see cref="Location"/> that is safe to keep in an incremental pipeline.</summary>
    internal sealed record LocationInfo(string FilePath, TextSpan Span, LinePositionSpan LineSpan)
    {
        /// <summary>
        /// In the compilation's own file if possible: only then do '#pragma warning disable' and '#line' (which leads from
        /// the build's rewritten copy to the user's file) work.
        /// </summary>
        public Location ToLocation(Compilation compilation) =>
            compilation.SyntaxTrees.FirstOrDefault(t => t.FilePath == FilePath) is { } tree && Span.End <= tree.Length
                ? Location.Create(tree, Span)
                : Location.Create(FilePath, Span, LineSpan);

        public static LocationInfo? From(Location? location) =>
            location?.SourceTree is null
                ? null
                : new LocationInfo(location.SourceTree.FilePath, location.SourceSpan, location.GetLineSpan().Span);
    }

    internal sealed record DiagnosticInfo(DiagnosticDescriptor Descriptor, LocationInfo? Location, EquatableArray<string> Arguments)
    {
        public Diagnostic ToDiagnostic(Compilation compilation) =>
            Diagnostic.Create(Descriptor, Location?.ToLocation(compilation), Arguments.Cast<object>().ToArray());
    }

    internal sealed record GenerationResult(string? HintName, string? Source, EquatableArray<DiagnosticInfo> Diagnostics)
    {
        public static readonly GenerationResult None = new(null, null, EquatableArray<DiagnosticInfo>.Empty);
    }
}
