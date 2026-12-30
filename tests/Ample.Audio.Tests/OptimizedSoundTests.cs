using System.Diagnostics;
using System.Reflection;

namespace Ample.Audio.Tests;

/// <summary>The sound code is optimised in every configuration: a song that plays live in a Debug build has to keep up with the sound card too.</summary>
public sealed class OptimizedSoundTests
{
    [Fact]
    public void The_sound_code_is_optimised_in_debug_too()
    {
        DebuggableAttribute? said = typeof(Streaming.StreamingEffects).Assembly.GetCustomAttribute<DebuggableAttribute>();
        Assert.False(said?.IsJITOptimizerDisabled ?? false, "Ample.Audio was built without the optimiser");
    }
}
