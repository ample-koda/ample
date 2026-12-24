// Tests that write a process-wide value run alone: a [Collection] only serializes the classes that name it, and every other class
// of the assembly runs at the same time and reads the value (issue #2529). DisableParallelization makes the collection run after the parallel ones.

namespace Ample.Cli.Tests;

/// <summary>The tests that write the passphrase variables of the vault commands.</summary>
[CollectionDefinition("passphrase-environment", DisableParallelization = true)]
public sealed class RunAlone0Definition;

/// <summary>The tests that write AMPLE_HOME, read by every command that finds the user library.</summary>
[CollectionDefinition("AMPLE_HOME env", DisableParallelization = true)]
public sealed class RunAlone1Definition;

/// <summary>The tests that write the current directory of the process.</summary>
[CollectionDefinition("Working directory", DisableParallelization = true)]
public sealed class RunAlone2Definition;

/// <summary>The tests that write TMP and TMPDIR, the temp folder of every build without a project.</summary>
[CollectionDefinition("Temp folder env", DisableParallelization = true)]
public sealed class RunAlone3Definition;
