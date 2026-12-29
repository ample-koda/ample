// Tests that write a process-wide value run alone: a [Collection] only serializes the classes that name it, and every other class
// of the assembly runs at the same time and reads the value (issue #2529). DisableParallelization makes the collection run after the parallel ones.

namespace Ample.Plugins.Tests;

/// <summary>The tests that write a secret the plugin host must not pass on.</summary>
[CollectionDefinition("Plugin secret (process-wide environment variable)", DisableParallelization = true)]
public sealed class RunAlone0Definition;

/// <summary>The tests that switch plugin support of the whole program off and on.</summary>
[CollectionDefinition("ProcessWide", DisableParallelization = true)]
public sealed class RunAloneProcessWideDefinition;

/// <summary>The tests that close the plugins of every project: beside another test they end the plugin that one is playing.</summary>
[CollectionDefinition("Plugin sessions (process-wide registry)", DisableParallelization = true)]
public sealed class RunAlonePluginSessionsDefinition;

/// <summary>The tests that use the hooks of the live instruments.</summary>
[CollectionDefinition("Plugin live instrument hooks (process-wide statics)", DisableParallelization = true)]
public sealed class RunAlonePluginHooksDefinition;

/// <summary>The tests that write the approvals list, the scan folders or the glue folder.</summary>
[CollectionDefinition("Plugin approvals (process-wide environment variable)", DisableParallelization = true)]
public sealed class RunAlonePluginApprovalsDefinition;

/// <summary>The tests that run the glue in this process: it serves one plugin at a time, through statics.</summary>
[CollectionDefinition("Glue (one plugin per process)", DisableParallelization = true)]
public sealed class RunAloneGlueDefinition;
