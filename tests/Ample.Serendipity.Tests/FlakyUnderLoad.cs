namespace Ample.Serendipity.Tests;

/// <summary>
/// Quarantine of the tests that failed under load in the run for #2482 and passed alone (#2570): they run on their own until the cause is found.
/// They are not skipped. <see cref="QuarantineTests"/> fails from <see cref="Until"/> on, so the quarantine cannot stay without a decision.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class FlakyUnderLoad
{
    /// <summary>The name of the collection.</summary>
    public const string Name = "Flaky under load (#2570, quarantined until 2026-12-28)";

    /// <summary>The day the quarantine ends: #2570 is closed by then, or the date is moved with a reason.</summary>
    public static readonly DateOnly Until = new(2026, 12, 28);
}

/// <summary>
/// The tests that set or read <c>AMPLE_EXPERIMENTAL</c>, a process-wide variable, run on their own (review rule 6). Before #2528 the collection had no
/// definition, so its classes ran side by side with every other class.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ExperimentalSyntaxAlone
{
    /// <summary>The name of the collection, as the classes write it.</summary>
    public const string Name = "Experimental syntax (process-wide AMPLE_EXPERIMENTAL)";
}
