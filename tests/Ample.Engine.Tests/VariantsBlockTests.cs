using Ample.Audio.Engine;
using Ample.Audio.Streaming;

namespace Ample.Core.Tests;

/// <summary>
/// A6: the <c>variants</c> block has no renderer in Build (it is skipped with AMP5251); variants are made by the control service (the CLI and the variants window) as separate takes
/// of another block. So there is nothing for a live twin to be exact against. These tests pin that fact: when a renderer is added, they fail and A6 has to be decided again.
/// </summary>
public sealed class VariantsBlockTests
{
    [Fact]
    public void Build_has_no_renderer_for_a_variants_block_so_a_live_twin_has_nothing_to_equal()
    {
        Assert.DoesNotContain(BuiltInRenderers.All, r => r.BlockType == "variants");
        Assert.Contains("variants", EngineRig.Spec.Templates.Keys);
    }

    [Fact]
    public void A_variants_block_has_no_live_twin()
    {
        Assert.Null(StreamingEffects.Create("variants", _ => string.Empty, 44100, 2));
        Assert.DoesNotContain("variants", StreamingEffects.Types);
    }
}
