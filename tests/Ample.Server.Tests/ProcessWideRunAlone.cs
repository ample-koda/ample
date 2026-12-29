// Tests that write a process-wide value run alone: a [Collection] only serializes the classes that name it, and every other class
// of the assembly runs at the same time and reads the value (issue #2529). DisableParallelization makes the collection run after the parallel ones.

namespace Ample.Server.Tests;

/// <summary>The tests that write the Remix admin key.</summary>
[CollectionDefinition("RemixAdminKey", DisableParallelization = true)]
public sealed class RunAlone0Definition;

/// <summary>The tests that write AMPLE_FFMPEG, read by every encoder and decoder.</summary>
[CollectionDefinition("AMPLE_FFMPEG env", DisableParallelization = true)]
public sealed class RunAlone1Definition;

/// <summary>The tests that write the search API keys.</summary>
[CollectionDefinition("Search key env", DisableParallelization = true)]
public sealed class RunAlone2Definition;

/// <summary>The tests that put a plugin host in place for the whole process.</summary>
[CollectionDefinition("Plugin host", DisableParallelization = true)]
public sealed class RunAlone3Definition;
