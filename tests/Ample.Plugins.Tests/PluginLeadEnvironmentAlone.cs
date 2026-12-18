namespace Ample.Plugins.Tests;

/// <summary>The environment variable of the old opt-in belongs to the whole process: the class that sets it runs after the parallel ones.</summary>
[CollectionDefinition("Plugin lead environment (process-wide AMPLE_PLUGIN_LEAD)", DisableParallelization = true)]
public sealed class PluginLeadEnvironmentAlone;
