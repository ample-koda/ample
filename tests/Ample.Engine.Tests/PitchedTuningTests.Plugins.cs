namespace Ample.Core.Tests;

/// <summary>The tuning reasons for the plugin blocks.</summary>
public sealed partial class PitchedTuningTests
{
    static partial void AddPrivateBlocks(Dictionary<string, string> notMeasured) =>
        notMeasured["plugin-instrument"] = "a plugin of the machine, not a model of AMPLE";
}
