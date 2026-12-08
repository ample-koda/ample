using System.Security.Cryptography;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// Server and browser twin give the same samples for an ample 2 chain with gain after a quiet block: a quiet mono take, +18 dB of volume, a mixer with a
/// second (stereo) input panned right at -3 dB, and the master (float limiter at -1 dB, one dithered rounding). The same case and hash are in
/// web/lib/test/float-take.test.mjs.
/// </summary>
public sealed class FloatTakeChainTests
{
    internal const string ChainHash = "9dd958be61a6b60457d2372b696990af2abbd9286277adb1ce6b1ac71edf0669";
    private const int Rate = 44100, Frames = 9000;

    private static async Task<byte[]> RenderAsync(string type, BlockNode block, Dictionary<string, byte[]> inputs, string role)
    {
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, Frames, 1, 1, new HashSet<int> { 1 }, inputs, 0, Path.GetTempPath()) { AmpleVersion = 2, FloatTakes = true };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role == role).Data;
    }

    [Fact]
    public async Task Volume_after_a_quiet_take_then_mixer_and_master_give_the_samples_of_the_browser_twin()
    {
        byte[] quiet = FloatTake.Encode(FloatTakeTests.SharedInput(Frames, 0.004, 7919), null, Rate);
        byte[] other = FloatTake.Encode(FloatTakeTests.SharedInput(Frames, 0.3, 104729), FloatTakeTests.SharedInput(Frames, 0.25, 31), Rate);
        BlockNode volume = new() { Type = "volume", Name = "up" };
        volume.Parameters.Add(new Parameter("gain", "18 dB", 0));
        byte[] raised = await RenderAsync("volume", volume, new() { ["in"] = quiet }, "audio");
        Assert.True(FloatTake.Is(raised));
        BlockNode mixer = new() { Type = "mixer", Name = "mix" };
        mixer.Parameters.Add(new Parameter("gains", "0 -3", 0));
        mixer.Parameters.Add(new Parameter("pan", "c r", 0));
        byte[] mix = await RenderAsync("mixer", mixer, new() { ["in1"] = raised, ["in2"] = other }, "mix");
        Assert.True(FloatTake.Is(mix));
        byte[] master = FloatMaster.Render(mix, -100, 0, 0);
        Assert.Equal(ChainHash, Convert.ToHexStringLower(SHA256.HashData(master.AsSpan(44))));
    }
}
