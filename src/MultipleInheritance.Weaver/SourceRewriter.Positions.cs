using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace MultipleInheritance.Weaver;

/// <content>Has the rewritten copy lead back to the original: its lines, paths and the texts of arguments.</content>
public static partial class SourceRewriter
{
    private sealed partial class FileRewriter
    {
        /// <summary>
        /// The copy is in another folder: a relative path has to become an absolute one, and <c>#line default</c>, which would
        /// lead to the copy, the position in the original.
        /// </summary>
        private void KeepLinePositions()
        {
            if (root.SyntaxTree.FilePath is not { Length: > 0 } path)
            {
                return;
            }

            foreach (SyntaxTrivia trivia in root.DescendantTrivia().Where(t => t.IsDirective))
            {
                SyntaxToken? file = null;
                switch (trivia.GetStructure())
                {
                    case LineDirectiveTriviaSyntax { IsActive: true } line when line.Line.IsKind(SyntaxKind.DefaultKeyword):
                        int next = line.GetLocation().GetLineSpan().StartLinePosition.Line + 2;
                        _edits.Replace(line.Line.Span, $"{next} \"{path}\"");
                        break;
                    case LineOrSpanDirectiveTriviaSyntax { IsActive: true } line:
                        file = line.File;
                        break;
                    case PragmaChecksumDirectiveTriviaSyntax { IsActive: true } checksum:
                        file = checksum.File;
                        break;
                }

                if (file is { ValueText: { Length: > 0 } relative } token && !Path.IsPathRooted(relative))
                {
                    _edits.Replace(token.Span, $"\"{Path.GetFullPath(relative, Path.GetDirectoryName(Path.GetFullPath(path))!)}\"");
                }
            }
        }

        /// <summary>
        /// <c>Debug.Assert(o is Car or Boat)</c> → <c>Debug.Assert(new TypeTestInput(o) is …, message: "o is Car or Boat")</c>. The compiler
        /// would pass the rewritten code to a parameter with <c>[CallerArgumentExpression]</c>, and an assertion would show it.
        /// </summary>
        private void KeepArgumentTexts()
        {
            int[] positions = [.. _edits.All.Select(e => e.Position).Distinct().Order()];
            IEnumerable<SyntaxNode> calls = positions
                .SelectMany(p => root.FindToken(p).Parent?.AncestorsAndSelf() ?? [])
                .Where(n => ArgumentsOf(n) is not null)
                .Distinct();
            foreach (SyntaxNode call in calls.ToList())
            {
                BaseArgumentListSyntax list = ArgumentsOf(call)!;
                (IMethodSymbol? method, ImmutableArray<IArgumentOperation> arguments) = model.GetOperation(call, ct) switch
                {
                    IInvocationOperation invocation => (invocation.TargetMethod, invocation.Arguments),
                    IObjectCreationOperation creation => (creation.Constructor, creation.Arguments),
                    IPropertyReferenceOperation indexer => (indexer.Property.GetMethod ?? indexer.Property.SetMethod, indexer.Arguments),
                    _ => (null, []),
                };

                List<ArgumentSyntax> texts = arguments
                    .Where(a => a is { ArgumentKind: ArgumentKind.DefaultValue, Value.ConstantValue: { HasValue: true, Value: string } } && IsRewritten(DescribedBy(a.Parameter!, arguments)))
                    .Select(a => SyntaxFactory.ParseArgumentList($"({EscapedName(a.Parameter!)}: {SymbolDisplay.FormatLiteral((string)a.Value.ConstantValue.Value!, quote: true)})").Arguments[0])
                    .ToList();
                if (texts.Count > 0 && CallsTheSame(call, list, list.WithArguments(list.Arguments.AddRange(texts)), method!))
                {
                    string added = (list.Arguments.Count > 0 ? ", " : "") + string.Join(", ", texts);
                    _edits.Insert(list.GetLastToken().SpanStart, added);
                }
            }

            static BaseArgumentListSyntax? ArgumentsOf(SyntaxNode node) => node switch
            {
                InvocationExpressionSyntax invocation => invocation.ArgumentList,
                BaseObjectCreationExpressionSyntax creation => creation.ArgumentList,
                ElementAccessExpressionSyntax access => access.ArgumentList,
                ElementBindingExpressionSyntax binding => binding.ArgumentList,
                ConstructorInitializerSyntax initializer => initializer.ArgumentList,
                PrimaryConstructorBaseTypeSyntax baseType => baseType.ArgumentList,
                _ => null,
            };

            // The argument whose text the parameter gets.
            static SyntaxNode? DescribedBy(IParameterSymbol parameter, ImmutableArray<IArgumentOperation> arguments)
            {
                string? name = parameter.GetAttributes()
                    .FirstOrDefault(a => a.AttributeClass is { Name: "CallerArgumentExpressionAttribute" })?.ConstructorArguments.FirstOrDefault().Value as string;
                return arguments.FirstOrDefault(a => a.Parameter?.Name == name)?.Syntax;
            }

            bool IsRewritten(SyntaxNode? argument)
            {
                if (argument is null)
                {
                    return false;
                }

                int next = Array.BinarySearch(positions, argument.SpanStart);
                next = next < 0 ? ~next : next;
                return next < positions.Length && positions[next] < argument.Span.End;
            }

            static string EscapedName(IParameterSymbol parameter) =>
                SyntaxFacts.GetKeywordKind(parameter.Name) == SyntaxKind.None ? parameter.Name : "@" + parameter.Name;
        }

        /// <summary>Whether another overload doesn't become the better one with the longer argument list. If that can't be told, false.</summary>
        private bool CallsTheSame(SyntaxNode call, BaseArgumentListSyntax list, BaseArgumentListSyntax longer, IMethodSymbol method)
        {
            int overloads = call switch
            {
                InvocationExpressionSyntax invocation => model.GetMemberGroup(invocation.Expression, ct).Length,
                BaseObjectCreationExpressionSyntax or ConstructorInitializerSyntax or PrimaryConstructorBaseTypeSyntax => method.ContainingType.InstanceConstructors.Length,
                _ => method.ContainingType.SelfAndBaseTypes.Sum(t => t.GetMembers().Count(m => m is IPropertySymbol { IsIndexer: true })),
            };
            if (overloads == 1)
            {
                return true;
            }

            SyntaxNode? changed = AloneInItsStatement(call.ReplaceNode(list, longer));
            ISymbol? found = changed switch
            {
                ExpressionSyntax expression => model.GetSpeculativeSymbolInfo(call.SpanStart, expression, SpeculativeBindingOption.BindAsExpression).Symbol,
                ConstructorInitializerSyntax initializer => model.GetSpeculativeSymbolInfo(call.SpanStart, initializer).Symbol,
                PrimaryConstructorBaseTypeSyntax baseType => model.GetSpeculativeSymbolInfo(call.SpanStart, baseType).Symbol,
                _ => null,
            };
            return SymbolEqualityComparer.Default.Equals((found as IPropertySymbol)?.GetMethod ?? (found as IPropertySymbol)?.SetMethod ?? found, method);

            // The compiler can't bind 'new(ok)' on its own, nor '.Check(ok)' of 'rules?.Check(ok)':
            // 'new Rule(ok)' and 'default(Rules)!.Check(ok)' have the same overloads.
            SyntaxNode? AloneInItsStatement(SyntaxNode node)
            {
                if (node is ImplicitObjectCreationExpressionSyntax { ArgumentList: var arguments })
                {
                    return SyntaxFactory.ObjectCreationExpression(SyntaxFactory.ParseTypeName(NameOf(method.ContainingType)), arguments, null).NormalizeWhitespace();
                }

                if (Binding(node) is not { } binding)
                {
                    return node;
                }

                ExpressionSyntax before = call.Ancestors().OfType<ConditionalAccessExpressionSyntax>().First(a => a.WhenNotNull.Span.Contains(call.Span)).Expression;
                if (model.GetTypeInfo(before, ct).Type is not { } type)
                {
                    return null;
                }

                ExpressionSyntax receiver = SyntaxFactory.ParseExpression($"default({NameOf(type.WithoutNullable)})!");
                return node.ReplaceNode(binding, binding is MemberBindingExpressionSyntax member
                    ? SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, receiver, member.Name)
                    : SyntaxFactory.ElementAccessExpression(receiver, ((ElementBindingExpressionSyntax)binding).ArgumentList));
            }

            static string NameOf(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

            static ExpressionSyntax? Binding(SyntaxNode node) => node.DescendantNodesAndSelf().OfType<ExpressionSyntax>()
                .FirstOrDefault(n => n is MemberBindingExpressionSyntax or ElementBindingExpressionSyntax && n.SpanStart == node.SpanStart);
        }

        /// <summary>
        /// Edits move the rest of their line to the right. The next statement or member on that line gets a line of its own,
        /// and a directive that says where it was. Not what is inside an expression: a statement that begins before such a
        /// directive and ends after it would get a breakpoint of several lines. A file with directives of its own is left alone.
        /// </summary>
        private void KeepColumns()
        {
            const int MaxColumn = 65536; // of the directive
            if (root.SyntaxTree.FilePath is not { Length: > 0 } path
                || ((CSharpParseOptions)root.SyntaxTree.Options).LanguageVersion < LanguageVersion.CSharp10
                || root.DescendantTrivia().Any(t => t.GetStructure() is LineOrSpanDirectiveTriviaSyntax))
            {
                return;
            }

            // Where the first edit of each line ends. One for the whole line, such as a label, goes before what is at the same position.
            SourceText text = root.SyntaxTree.GetText(ct);
            Dictionary<int, int> edited = _edits.All
                .GroupBy(e => text.Lines.GetLineFromPosition(e.Position).LineNumber)
                .ToDictionary(g => g.Key, g => g.Min(e => e.IsFirst ? e.Position : e.Position + 1));

            var starts = new HashSet<int>();
            foreach (SyntaxNode node in root.DescendantNodes(n => n is not ExpressionSyntax))
            {
                TextLine line = text.Lines.GetLineFromPosition(node.SpanStart);
                if (node is StatementSyntax or MemberDeclarationSyntax or UsingDirectiveSyntax
                    && line.Span.Length < MaxColumn
                    && edited.TryGetValue(line.LineNumber, out int from) && node.SpanStart >= from && starts.Add(node.SpanStart))
                {
                    int number = line.LineNumber + 1;
                    int column = node.SpanStart - line.Start + 1;
                    string directive = $"\n#line ({number}, {column}) - ({number}, {line.Span.Length + 1}) \"{path}\"\n";
                    _edits.InsertLineDirective(node.SpanStart, directive);
                }
            }
        }
    }
}
