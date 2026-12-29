// Tests that write a process-wide value run alone: a [Collection] only serializes the classes that name it, and every other class
// of the assembly runs at the same time and reads the value (issue #2529). DisableParallelization makes the collection run after the parallel ones.

namespace Ample.Serendipity.Tests;

/// <summary>The tests that write AMPLE_CODEX and the fake Codex log.</summary>
[CollectionDefinition("Fake Codex (process-wide environment variables)", DisableParallelization = true)]
public sealed class RunAlone0Definition;

/// <summary>The tests that write AMPLE_PLUGIN_PATH.</summary>
[CollectionDefinition("Plugin folder (process-wide AMPLE_PLUGIN_PATH)", DisableParallelization = true)]
public sealed class RunAlone1Definition;

/// <summary>The tests that write AMPLE_EXPERIMENTAL, read by every parse (SyntaxGate).</summary>
[CollectionDefinition("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)", DisableParallelization = true)]
public sealed class RunAlone2Definition;

/// <summary>The tests that write AMPLE_STUDIO_SETTINGS, read by every settings load.</summary>
[CollectionDefinition("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)", DisableParallelization = true)]
public sealed class RunAlone3Definition;

/// <summary>The tests that write the current directory of the process.</summary>
[CollectionDefinition("Working directory", DisableParallelization = true)]
public sealed class RunAlone4Definition;

/// <summary>The tests that start real plugins and write the scan folders and the glue folder.</summary>
[CollectionDefinition("Foreign plugins (process-wide environment variables)", DisableParallelization = true)]
public sealed class RunAloneForeignPluginsDefinition;

/// <summary>The tests that put their own chain in FuseChainHost.Shared, which every meter is read from.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SharedChainAlone
{
    /// <summary>The name of the collection.</summary>
    public const string Name = "Shared chain (process-wide FuseChainHost.Shared)";
}

/// <summary>The tests that set the process-wide twin hooks and labels of plugin effects (StreamingEffects.ExtendedTwin, ExtendedAuxTwin, Extend).</summary>
[CollectionDefinition("Plugin effect hook (process-wide)", DisableParallelization = true)]
public sealed class RunAlonePluginEffectHookDefinition;

/// <summary>The tests that set the process-wide twin hooks and labels of plugin instruments (StreamingInstruments.ExtendedTwin, ExtendedAuxTwin, Extend).</summary>
[CollectionDefinition("Plugin instrument hooks (process-wide)", DisableParallelization = true)]
public sealed class RunAlonePluginInstrumentHookDefinition;
