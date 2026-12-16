using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// Real float in talkbox and vocoder (plan/float-ample4): a -90 dBFS carrier is not rounded to 16-bit steps, an ample 3 song gives the 16-bit take.
/// The vocoder keeps its own soft limit below full scale (it is its sound), so there is no peak test for it.
/// </summary>
public sealed class FloatVoiceEffectsTests
{
    private const int Rate = 16000, Frames = 16000;

    private static float[] Sine(double hz, double amp) => [.. Enumerable.Range(0, Frames).Select(i => (float)(amp * Math.Sin(2 * Math.PI * hz * i / Rate)))];

    private static async Task<byte[]> RenderAsync(string type, string carrierPort, FloatMode mode, float[] voice, float[] carrier)
    {
        BlockNode block = new() { Type = type, Name = "b" };
        Func<float[], byte[]> make = x => mode == FloatMode.None ? Wav.Encode([.. x.Select(v => (short)Math.Round(v * 32768))], Rate) : FloatTake.Encode(x, null, Rate);
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, Frames, 1, 1, new HashSet<int> { 1 },
            new Dictionary<string, byte[]> { ["modulator"] = make(voice), [carrierPort] = make(carrier) }, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role is "out" or "audio").Data;
    }

    [Theory]
    [InlineData("talkbox", "in")]
    [InlineData("vocoder", "carrier")]
    public async Task A_quiet_carrier_is_not_rounded_to_16_bit_steps(string type, string port)
    {
        byte[] four = await RenderAsync(type, port, FloatMode.All, Sine(300, 0.3), Sine(110, 3.16e-5));
        Assert.True(FloatTake.Is(four));
        Assert.Contains(FloatTake.Decode(four).Left, v => v != 0f && Math.Abs(v * 32768f - MathF.Round(v * 32768f)) > 1e-3f);
    }

    [Theory]
    [InlineData("talkbox", "in")]
    [InlineData("vocoder", "carrier")]
    public async Task An_ample_3_song_gives_the_16_bit_take(string type, string port)
    {
        byte[] old = await RenderAsync(type, port, FloatMode.None, Sine(300, 0.3), Sine(110, 0.2));
        Assert.False(FloatTake.Is(old));
    }
}
