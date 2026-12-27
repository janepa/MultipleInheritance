using Xunit.Sdk;
using Xunit.v3;

// The default only runs classes at the same time, so the longest one (ProgramTests) would decide how long it all takes.
// Tests that change something for the whole process are in a collection with DisableParallelization: they run alone.
[assembly: Parallelization(Mode = ParallelMode.All)]
