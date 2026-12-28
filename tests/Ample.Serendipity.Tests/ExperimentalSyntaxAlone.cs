namespace Ample.Serendipity.Tests;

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
