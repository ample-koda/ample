namespace Ample.Server.Tests;

/// <summary>AMPLE_HOME is process-wide: the tests that change it and the tests that read the home (packs, library) never run beside any other test.</summary>
[CollectionDefinition("AMPLE_HOME env", DisableParallelization = true)]
public sealed class AmpleHomeEnvRunAlone;
