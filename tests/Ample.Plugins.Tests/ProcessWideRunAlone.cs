// Tests that write a process-wide value run alone: a [Collection] only serializes the classes that name it, and every other class
// of the assembly runs at the same time and reads the value (issue #2529). DisableParallelization makes the collection run after the parallel ones.

namespace Ample.Plugins.Tests;

/// <summary>The tests that write a secret the plugin host must not pass on.</summary>
[CollectionDefinition("Plugin secret (process-wide environment variable)", DisableParallelization = true)]
public sealed class RunAlone0Definition;
