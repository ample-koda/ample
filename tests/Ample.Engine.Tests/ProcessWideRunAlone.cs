// Tests that write a process-wide value run alone: a [Collection] only serializes the classes that name it, and every other class
// of the assembly runs at the same time and reads the value (issue #2529). DisableParallelization makes the collection run after the parallel ones.

namespace Ample.Core.Tests;

/// <summary>The tests that write the bench ledger variable.</summary>
[CollectionDefinition("Bench ledger (process-wide environment variable)", DisableParallelization = true)]
public sealed class RunAlone0Definition;

/// <summary>The tests that write AMPLE_PACKS and AMPLE_HOME, read by every pack lookup.</summary>
[CollectionDefinition("PackFolders", DisableParallelization = true)]
public sealed class RunAlone1Definition;

/// <summary>The tests that write StreamingInstruments.BlockMix, read by every streaming instrument.</summary>
[CollectionDefinition("Streaming block mix (process-wide static)", DisableParallelization = true)]
public sealed class RunAlone2Definition;

/// <summary>The tests that write AMPLE_BUILD_MEMORY_GB, read by every build when it picks how many blocks render at once.</summary>
[CollectionDefinition("Build memory budget (process-wide environment variable)", DisableParallelization = true)]
public sealed class RunAloneBuildMemoryDefinition;

/// <summary>The tests that write ScratchPool.BudgetBytes or empty the pool, read by every effect and mix that rents scratch: before
/// piece 3b only the classes that named it were serialized, so a full run could empty the pool under the mixer's allocation test.</summary>
[CollectionDefinition("Scratch pool (one static pool)", DisableParallelization = true)]
public sealed class RunAloneScratchPoolDefinition;

/// <summary>The tests that hear the faults of the live threads (LiveFault.Told).</summary>
[CollectionDefinition("Live faults (process-wide)", DisableParallelization = true)]
public sealed class RunAloneLiveFaultsDefinition;
