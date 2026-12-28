using System.Threading.Tasks;
using Xunit;

namespace MultipleInheritance.Tests.Programs;

/// <summary>
/// Events that report changes come from the object, not from the base in it. WPF, for example, looks up the bindings of a
/// <c>PropertyChanged</c> by its sender.
/// </summary>
public sealed class EventTests : ProgramTests
{
    [Fact]
    public Task TheObjectIsTheSender() => Runs("""
        using System.ComponentModel;

        public class Observable : INotifyPropertyChanged
        {
            public event PropertyChangedEventHandler? PropertyChanged;
            public int Handlers => PropertyChanged?.GetInvocationList().Length ?? 0;
            public void Raise() => PropertyChanged?.Invoke(this, new("Text"));
        }

        public partial class Model : Car, Observable { }
        public class DerivedModel : Model { }
        public partial class GenericModel<T> : Car, Observable { }
        public partial class Outer : Plane, Model { }

        static class P
        {
            static void Main()
            {
                Check(new Model(), m => m.Raise());
                Check(new DerivedModel(), m => m.Raise());
                Check(new GenericModel<int>(), m => m.Raise());
                Check(new Outer(), m => m.Raise());

                // One handler in the base for all of them, as long as there are any.
                var model = new Model();
                int calls = 0;
                PropertyChangedEventHandler handler = (_, _) => calls++;
                model.PropertyChanged += handler;
                ((INotifyPropertyChanged)model).PropertyChanged += handler;
                model.PropertyChanged += null;
                model.Raise();
                Chk.Eq((2, 1), (calls, model.Handlers));
                model.PropertyChanged -= handler;
                model.Raise();
                Chk.Eq((3, 1), (calls, model.Handlers));
                model.PropertyChanged -= handler;
                model.PropertyChanged -= handler;
                model.Raise();
                Chk.Eq((3, 0), (calls, model.Handlers));

                // Who listens to the base itself gets the base.
                Observable part = model;
                object? sender = null;
                PropertyChangedEventHandler own = (s, _) => sender = s;
                part.PropertyChanged += own;
                model.Raise();
                Chk.Ok(ReferenceEquals(sender, part));
                model.PropertyChanged -= own;
                Chk.Eq(0, model.Handlers);
            }

            static void Check<T>(T model, Action<T> raise) where T : INotifyPropertyChanged
            {
                object? sender = null;
                PropertyChangedEventHandler handler = (s, e) => sender = e.PropertyName == "Text" ? s : null;
                model.PropertyChanged += handler;
                raise(model);
                Chk.Ok(ReferenceEquals(sender, model), typeof(T).Name);
                sender = null;
                model.PropertyChanged -= handler;
                raise(model);
                Chk.Ok(sender is null, typeof(T).Name);
            }
        }
        """);

    [Fact]
    public Task OverriddenAndExplicitEvents() => Runs("""
        using System.ComponentModel;

        public class Observable : INotifyPropertyChanged
        {
            public virtual event PropertyChangedEventHandler? PropertyChanged;
            public void Raise() => PropertyChanged?.Invoke(this, new("Text"));
        }

        public class Quiet : INotifyPropertyChanged
        {
            private PropertyChangedEventHandler? _changed;
            event PropertyChangedEventHandler? INotifyPropertyChanged.PropertyChanged { add => _changed += value; remove => _changed -= value; }
            public void Raise() => _changed?.Invoke(this, new("Text"));
        }

        public partial class Overriding : Car, Observable
        {
            public int Added;
            public override event PropertyChangedEventHandler? PropertyChanged { add { Added++; base.PropertyChanged += value; } remove { Added--; base.PropertyChanged -= value; } }
        }

        public partial class Model : Car, Observable { }

        public class DerivedOverriding : Model
        {
            public int Added;
            public override event PropertyChangedEventHandler? PropertyChanged { add { Added++; base.PropertyChanged += value; } remove { Added--; base.PropertyChanged -= value; } }
        }

        public partial class QuietModel : Car, Quiet { }

        static class P
        {
            static void Main()
            {
                Check(new Overriding(), m => m.Raise(), m => m.Added);
                Check(new DerivedOverriding(), m => m.Raise(), m => m.Added);
                Check(new QuietModel(), m => m.Raise(), null);
            }

            static void Check<T>(T model, Action<T> raise, Func<T, int>? added) where T : INotifyPropertyChanged
            {
                object? sender = null;
                PropertyChangedEventHandler handler = (s, _) => sender = s;
                model.PropertyChanged += handler;
                raise(model);
                Chk.Ok(ReferenceEquals(sender, model), typeof(T).Name);
                Chk.Eq(1, added?.Invoke(model) ?? 1);
                sender = null;
                model.PropertyChanged -= handler;
                raise(model);
                Chk.Ok(sender is null, typeof(T).Name);
                Chk.Eq(0, added?.Invoke(model) ?? 0);
            }
        }
        """);

    /// <summary>As with real inheritance: a copy starts with the same handlers, and has a list of its own.</summary>
    [Fact]
    public Task ACopyOfARecordHasTheHandlersOfTheOriginal() => Runs("""
        using System.ComponentModel;

        public class Observable : INotifyPropertyChanged
        {
            public event PropertyChangedEventHandler? PropertyChanged;
            public void Raise() => PropertyChanged?.Invoke(this, new("Text"));
        }

        public partial record Model(int Id) : object, Observable;

        static class P
        {
            static void Main()
            {
                var senders = new List<object?>();
                PropertyChangedEventHandler handler = (s, _) => senders.Add(s);
                var original = new Model(1);
                original.PropertyChanged += handler;
                Model copy = original with { Id = 2 };

                copy.Raise();
                Chk.Ok(ReferenceEquals(copy, senders.Single()));
                original.PropertyChanged -= handler;
                original.Raise();
                copy.Raise();
                Chk.Eq(2, senders.Count);
                copy.PropertyChanged -= handler;
                copy.Raise();
                Chk.Eq(2, senders.Count);
            }
        }
        """);

    [Fact]
    public Task CollectionsOfDotNet() => Runs("""
        using System.Collections.ObjectModel;
        using System.ComponentModel;

        public partial class Fleet : Car, ObservableCollection<int> { }

        static class P
        {
            static void Main()
            {
                var fleet = new Fleet();
                var log = new List<string>();
                fleet.CollectionChanged += (s, e) => log.Add(e.Action + " " + ReferenceEquals(s, fleet));
                ((INotifyPropertyChanged)fleet).PropertyChanged += (s, e) => log.Add(e.PropertyName + " " + ReferenceEquals(s, fleet));
                fleet.Add(1);
                Chk.Eq("Count True, Item[] True, Add True", string.Join(", ", log));
            }
        }
        """);
}
