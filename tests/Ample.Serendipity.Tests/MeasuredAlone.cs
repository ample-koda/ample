namespace Ample.Serendipity.Tests;

/// <summary>
/// The tests that measure the whole process (managed memory, deadline misses) run on their own: xunit runs the other test classes side by side in one process, and what they
/// allocate in that time was counted as growth of the soak (276 MB became 1.19 GB on the test VM, with nothing in the chain holding it).
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MeasuredAlone
{
    /// <summary>The name of the collection.</summary>
    public const string Name = "Measured alone";
}
