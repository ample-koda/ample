namespace Ample.Engine.Tests;

/// <summary>
/// The resource gauge is process-wide and BuildResourceTests takes about 90 s of CPU and disk, so the tests that measure time or resources run alone:
/// no other test class runs beside this collection.
/// </summary>
[CollectionDefinition("Build resource measurements (process-wide gauge)", DisableParallelization = true)]
public sealed class BuildResourceRunAlone;
