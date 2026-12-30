using System.Text;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Language;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>A plugin instrument whose notes bend plays live: what is heard is the take of the build, which bends the sound of the plugin after it (<see cref="PitchBend.Apply"/>).</summary>
public sealed class PluginLiveBendTests
{
    private const int Rate = 44100, Bar = 44100, Bars = 3, Length = Bar * Bars;
    private static readonly SpecData Spec = Paths.Spec;

    private static RenderRequest Request(string notes) => new(
        new BlockNode { Type = "plugin-instrument", Name = "lead" }, Spec.Templates["plugin-instrument"], Rate, Bar, 1, Bars, new HashSet<int> { 1, 2, 3 },
        new Dictionary<string, byte[]> { ["notes"] = Encoding.UTF8.GetBytes(notes) }, 1, ".");

    // two bends at once: the wheel of the clip and the glide of a note
    private const string Bent = """
        {"ppq":480,"bend":"auto(1:0, 2:100, 3:-50)","bend_range":3,"notes":[{"bar":1,"beat":0,"beats":4,"pitch":60,"velocity":90},{"bar":2,"beat":0,"beats":4,"pitch":64,"velocity":90,"bend":200}]}
        """;

    // what the plugin gives at a frame of the take
    private static float Sound(long frame, int channel) =>
        frame is < 0 or >= Length ? 0 : (float)(0.4 * Math.Sin(2 * Math.PI * (channel == 0 ? 330 : 440) * frame / Rate) * (0.6 + (0.4 * Math.Sin(frame / 9000.0))));

    private static short[] Whole(int channel) => [.. Enumerable.Range(0, Length).Select(i => (short)Math.Round(Sound(i, channel) * 32767))];

    private static StereoBuffer Built(string notes)
    {
        RenderRequest request = Request(notes);
        RenderOutput plain = new("audio", StereoWav.Encode(new StereoBuffer(Whole(0), Whole(1)), Rate));
        return StereoWav.Decode(PitchBend.Apply([plain], request, CancellationToken.None)[0].Data).Buffer;
    }

    private sealed class Tone(int latency) : IPluginBlocks
    {
        private long at = -latency;

        public int Latency => latency;

        public Task<float[]> ProcessAsync(int frames, JsonArray events, CancellationToken cancellationToken)
        {
            float[] sound = new float[frames * 2];
            for (int i = 0; i < frames; i++, at++) (sound[i * 2], sound[(i * 2) + 1]) = (Sound(at, 0), Sound(at, 1));
            return Task.FromResult(sound);
        }

        public void Restart() => at = -latency;

        public void Dispose()
        {
        }
    }

    // plays the twin as a device does, never faster than its pump
    private static int[] Play(PluginLiveInstrument twin, int frames)
    {
        int[] heard = new int[frames * 2];
        for (int done = 0; done < frames; done += 441)
        {
            int n = Math.Min(441, frames - done);
            Assert.True(SpinWait.SpinUntil(() => twin.ProducedFrames >= Math.Min(Length, twin.Position + n), TimeSpan.FromSeconds(20)), "the pump did not get there");
            twin.Render(heard.AsSpan(done * 2, n * 2), n, 2);
        }

        Assert.Equal(0, twin.Underruns);
        return heard;
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(700, 0)]      // a plugin with latency of its own
    [InlineData(130, 480)]    // the adaptive lead with small blocks
    public void A_plugin_with_bent_notes_is_heard_as_the_bent_take_of_the_build(int latency, int device)
    {
        RenderRequest request = Request(Bent);
        PluginBend bend = Assert.IsType<PluginBend>(PluginBend.Of(request, false));
        using PluginLiveInstrument twin = PluginLiveInstrument.Over("fake", _ => new Tone(latency), [], Length, device, bend: bend);
        int[] heard = Play(twin, Length);
        StereoBuffer built = Built(Bent);
        Assert.Equal(built.Left.Select(v => (int)v), heard.Where((_, i) => i % 2 == 0));
        Assert.Equal(built.Right.Select(v => (int)v), heard.Where((_, i) => i % 2 == 1));
        Assert.NotEqual(Whole(0), built.Left);   // it really bends
    }

    [Fact]
    public void After_a_restart_the_bent_sound_starts_at_the_start_again()
    {
        Tone tone = new(0);
        using PluginLiveInstrument twin = PluginLiveInstrument.Over("fake", _ => tone, [], Length, bend: PluginBend.Of(Request(Bent), false));
        int[] first = Play(twin, 20000);
        // the pump rests at the end of its lead, so the tone can be put back beside it
        SpinWait.SpinUntil(() => false, 100);
        tone.Restart();
        twin.Restart();
        Assert.True(SpinWait.SpinUntil(() => twin.ProducedFrames is > 0 and < 16000, TimeSpan.FromSeconds(20)));
        Assert.Equal(first, Play(twin, 20000));
    }

    [Fact]
    public void Notes_without_a_bend_need_no_work() =>
        Assert.Null(PluginBend.Of(Request("""{"ppq":480,"notes":[{"bar":1,"beat":0,"beats":4,"pitch":60,"velocity":90}]}"""), false));
}
