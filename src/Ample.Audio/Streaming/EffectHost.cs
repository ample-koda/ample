using Ample.Language;

namespace Ample.Audio.Streaming;

/// <summary>
/// Where a live effect twin is made: the project folder and the block. The effects of the engine need neither; a twin of a block that runs a program of the machine
/// (the plugin effect) needs both, and it is given them here, never through a static, because another open project has its own folder and its own policy.
/// </summary>
/// <param name="ProjectRoot">The project folder.</param>
/// <param name="Block">The block, as the song writes it.</param>
public sealed record EffectHost(string ProjectRoot, BlockNode Block);

/// <summary>A live effect that rings on after its input ends (a reverb of a plugin): the chain keeps feeding it silence that long, and a stop clears it.</summary>
public interface ITailedEffect
{
    /// <summary>Gets the frames the effect keeps sounding after its input ended; 0 when none.</summary>
    int TailFrames { get; }
}
