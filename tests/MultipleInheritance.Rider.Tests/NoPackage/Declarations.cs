namespace Tests;

// The project doesn't use the package: standard C# rules.
public partial class TwoClasses : Horse, Bird { } //! error
public partial class WithStruct : Horse, Point { } //! error
