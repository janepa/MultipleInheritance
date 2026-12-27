using System;
using System.IO;

namespace Tests;

// What can't be inherited keeps its error.
public partial class SealedBase : Horse, Locked { } //! error
public partial class OnlySealed : Locked { } //! error
public partial class StringBase : string { } //! error
public partial class StaticBase : Horse, Util { } //! error
public partial class RefStructBase : Horse, Window { } //! error
public partial class EnumBase : Horse, Paint { } //! error
public partial interface IBox : Horse { } //! error
public class NotPartial : Horse, Bird { } //! error

// Which of the two should implement it?
public class Gate1 : System.IDisposable { void System.IDisposable.Dispose() { } }
public class Gate2 : System.IDisposable { void System.IDisposable.Dispose() { } }
public partial class Gates : Horse, Gate1, Gate2, System.IDisposable { } //! error

public partial class BadOverrides : Horse, StringWriter
{
    public override void NoSuchMember() { } //! error
    public override void Write(DateTime value) { } //! error
}

public abstract class Shape { public abstract double Area(); public virtual string Label { get; set; } = ""; }
public partial class NoArea : Horse, Shape { } //! MI0019
public partial struct NoAreaEither : Shape { } //! MI0019
public abstract partial class AreaLeftOpen : Horse, Shape { }
public class StillNoArea : AreaLeftOpen { } //! error
public partial class NoKeyword : Horse, Shape
{
    public override double Area() => 1;
    public string Label { get; set; } = ""; //! MI0020
    public new string Unknown => ""; //! CS0109
}
public class Named { public string FullName { get; set; } = ""; }
public class Hawk : Named { }
public class Owl : Named { }
public partial class TwoNames : Hawk, Owl { } //! MI0023
public partial class BothNames : Hawk, Owl { public BothNames() => AsOwl.FullName = "owl"; }
public partial class NoSetter : Horse, Shape
{
    public override double Area() => 1;
    public override string Label => "label"; //! MI0021
}

public class HasTitle { public string Title { get; set; } = ""; }
public class HasTitleMethod { public virtual string Title() => ""; }
public partial class WrongKind : HasTitle, HasTitleMethod
{
    public override string Title() => ""; //! error
}
public class WrongKindPlain : HasTitle
{
    public override string Title() => ""; //! error
}
