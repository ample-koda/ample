namespace Ample.Speech.Flite.Tests;

/// <summary>
/// The tests of this project that hold the code to a wall-clock limit run on their own (#2661): xunit runs the other test classes side by side in one
/// process, and on a busy machine a limit that holds alone failed without any change in the code. Generous liveness bounds are not here: they say why on the line.
/// </summary>
[CollectionDefinition("Wall-clock limits (measured alone)", DisableParallelization = true)]
public sealed class WallClockAlone;
