// Atlas runs one embedded server per test class, so classes must not run in parallel.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
// Runelore (the casting engine) is staged before the Guild: the csproj unzips lib/runelore_2.0.0.zip next to the tests.
[assembly: Atlas.XUnit.AtlasMods("runelore")]
