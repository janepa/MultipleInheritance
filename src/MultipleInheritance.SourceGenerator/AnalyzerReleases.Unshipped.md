; Unshipped analyzer release
; https://github.com/dotnet/roslyn/blob/main/src/RoslynAnalyzers/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
MI0001 | MultipleInheritance | Error | Type must be partial
MI0002 | MultipleInheritance | Warning | Ambiguous inherited member
MI0003 | MultipleInheritance | Error | Invalid base type
MI0004 | MultipleInheritance | Warning | Duplicate base type
MI0005 | MultipleInheritance | Warning | Base is not initialized
MI0006 | MultipleInheritance | Error | Unsupported type
MI0007 | MultipleInheritance | Warning | Union types are not available
MI0008 | MultipleInheritance | Error | Base-to-derived conversion needs a cast
MI0011 | MultipleInheritance | Info | No parameterless constructor
MI0012 | MultipleInheritance | Error | Cannot override a member of an embedded base
MI0013 | MultipleInheritance | Error | Abstract member of an embedded base is not overridden
MI0014 | MultipleInheritance | Warning | Call changes a copy of a base's field
MI0015 | MultipleInheritance | Warning | Base that is passed in doesn't call the override
MI0016 | MultipleInheritance | Warning | Embedded base is not disposed
MI0017 | MultipleInheritance | Warning | Ambiguous inherited interface
MI0018 | MultipleInheritance | Info | Interface is not inherited
MI0019 | MultipleInheritance | Warning | Abstract members of an embedded base are not overridden
MI0020 | MultipleInheritance | Warning | Member hides a virtual member of an embedded base
MI0021 | MultipleInheritance | Warning | Override leaves out an accessor
MI0022 | MultipleInheritance | Error | Rider has to be restarted
MI0023 | MultipleInheritance | Warning | Two bases have the same base class
