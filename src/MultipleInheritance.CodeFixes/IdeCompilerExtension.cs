using System;
using System.Composition;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeRefactorings;

namespace MultipleInheritance.CodeFixes;

/// <summary>
/// Extends the compiler in the IDE's own process. The compiler extension is applied when a host loads the project's
/// generators, but Visual Studio runs generators and analyzers in a separate process: the compiler in its own process,
/// which hover, go to definition and completion use, would bind <c>base.Write</c> of an embedded base without it. The
/// IDE loads the components of this assembly in that process, and each one applies the extension.
/// </summary>
internal static class IdeCompilerExtension
{
    /// <returns>Whether the compiler in this process is extended.</returns>
    public static bool Apply()
    {
        try
        {
            return ApplyCore();
        }
        catch (Exception)
        {
            // The project opted out (its analyzers don't include the compiler extension), or it could not be loaded.
            return false;
        }
    }

    /// <summary>Whether <paramref name="compilation"/> is compiled with the extended rules (in this process, and it didn't opt out).</summary>
    public static bool IsActive(Compilation compilation)
    {
        try
        {
            return Apply() && IsEnabledCore(compilation);
        }
        catch (Exception)
        {
            return false;
        }
    }

    // Separate methods, so that the compiler extension's assembly is only resolved when they run, inside the try.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool ApplyCore()
    {
        CompilerExtension.CompilerExtension.Apply();
        return CompilerExtension.CompilerExtension.IsApplied;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsEnabledCore(Compilation compilation) => CompilerExtension.CompilerExtension.IsEnabled(compilation);
}

/// <summary>
/// Offers no refactorings. It applies the compiler extension (<see cref="IdeCompilerExtension"/>) as soon as the IDE
/// checks for refactorings at the caret, which it does when a file is opened, before any hover. On each check after
/// that (the IDE checks again after edits), it has the generator run again if the bases or overrides changed
/// (<see cref="GeneratorRefresh"/>).
/// </summary>
[ExportCodeRefactoringProvider(LanguageNames.CSharp, Name = nameof(CompilerExtensionActivator)), Shared]
public sealed class CompilerExtensionActivator : CodeRefactoringProvider
{
    public CompilerExtensionActivator() => IdeCompilerExtension.Apply();

    public override async Task ComputeRefactoringsAsync(CodeRefactoringContext context)
    {
        try
        {
            await GeneratorRefresh.RequestIfStaleAsync(context.Document, context.CancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Never fail: the IDE would turn the provider off. The generator runs on save, as before.
        }
    }
}
