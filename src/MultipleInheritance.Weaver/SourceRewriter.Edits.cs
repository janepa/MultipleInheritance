using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace MultipleInheritance.Weaver;

/// <content>Puts the changes into the text.</content>
public static partial class SourceRewriter
{
    /// <summary>The changes to one source file.</summary>
    private sealed class SourceEdits
    {
        // Of the texts at one position, those around the longest code go first. These two go before all of them.
        private const int First = int.MaxValue;
        private const int LineDirective = First - 1;

        private readonly List<Edit> _edits = [];

        public IReadOnlyList<Edit> All => _edits;

        public void Wrap(SyntaxNode node, string open, string close) => Wrap(node.Span, open, close);

        public void Wrap(TextSpan code, string open, string close)
        {
            _edits.Add(new Edit(code.Start, open, IsOpen: true, code.Length));
            _edits.Add(new Edit(code.End, close, IsOpen: false, code.Length));
        }

        public void Insert(int position, string text) => _edits.Add(new Edit(position, text, IsOpen: true, 0));

        /// <param name="code">Has no other edit in it. Its line breaks must be in the text too.</param>
        public void Replace(TextSpan code, string text) => _edits.Add(new Edit(code.Start, text, IsOpen: true, 0, code.Length));

        /// <summary>Before everything else at the position, such as a label.</summary>
        public void InsertFirst(int position, string text) => _edits.Add(new Edit(position, text, IsOpen: true, First));

        /// <summary>After a label at the position, and before everything else.</summary>
        public void InsertLineDirective(int position, string directive) => _edits.Add(new Edit(position, directive, IsOpen: true, LineDirective));

        public string Apply(string text)
        {
            // Same position: closers before openers; outer openers before inner ones, inner closers first.
            IEnumerable<Edit> ordered = _edits
                .OrderBy(e => e.Position)
                .ThenBy(e => e.IsOpen ? 1 : 0)
                .ThenBy(e => e.IsOpen ? -e.SpanLength : e.SpanLength);

            var builder = new StringBuilder(text.Length + (_edits.Count * 24));
            int last = 0;
            foreach (Edit edit in ordered)
            {
                builder.Append(text, last, edit.Position - last).Append(edit.Text);
                last = edit.Position + edit.Removed;
            }

            return builder.Append(text, last, text.Length - last).ToString();
        }

        /// <param name="SpanLength">The length of the code that the text goes around, or <see cref="First"/> or <see cref="LineDirective"/>.</param>
        /// <param name="Removed">How many characters after the position the text replaces.</param>
        public readonly record struct Edit(int Position, string Text, bool IsOpen, int SpanLength, int Removed = 0)
        {
            public bool IsFirst => SpanLength == First;
        }
    }
}
