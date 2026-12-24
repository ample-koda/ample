using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>A synth source of a drums lane is rendered at the tempo of the song and stops with the build.</summary>
public sealed class DrumSynthSoundsTests
{
    private const int Rate = 16000;

    private sealed class Spy : IBlockRenderer
    {
        public int SamplesPerBar { get; private set; }
        public int BarCount { get; private set; }
        public CancellationToken Token { get; private set; }
        public string BlockType => "synth";
        public string Id => "spy";
        public string Version => "1";

        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken)
        {
            SamplesPerBar = request.SamplesPerBar;
            BarCount = request.BarCount;
            Token = cancellationToken;
            cancellationToken.ThrowIfCancellationRequested();
            return new([new RenderOutput("audio", Wav.Encode(new short[request.SamplesPerBar * request.BarCount], request.SampleRate, cancellationToken))]);
        }
    }

    private static (Func<string, int, int, short[]?> Sound, Spy Spy) Make(int spb, CancellationToken token)
    {
        AmpleDocument doc = EngineRig.Parse("composition \"s\" { ample 1  tempo 90  master-seed 1 }\n\nsynth bell {\n  wave sine\n}\n");
        Spy spy = new();
        return (DrumSynthSounds.For(doc, EngineRig.Spec, new Dictionary<string, IBlockRenderer> { ["synth"] = spy }, Rate, Path.GetTempPath(), null, spb, doc.Project?.BeatsPerBar ?? 4.0, token), spy);
    }

    [Fact]
    public void The_synth_is_rendered_with_the_samples_per_bar_of_the_song()
    {
        int spb = Ample.Audio.Engine.FixedAudio.SamplesPerBar(Rate, 90_000);
        (Func<string, int, int, short[]?> sound, Spy spy) = Make(spb, CancellationToken.None);
        short[]? made = sound("bell", 60, 3000);
        Assert.NotNull(made);
        Assert.Equal(spb, spy.SamplesPerBar);
        Assert.True((long)spy.BarCount * spb >= 3000 + Rate / 2);
        Assert.Equal(3000 + Rate / 2, made!.Length);
    }

    [Fact]
    public void A_cancelled_build_stops_the_render_of_a_synth_sound()
    {
        using CancellationTokenSource cts = new();
        (Func<string, int, int, short[]?> sound, _) = Make(10_000, cts.Token);
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => sound("bell", 60, 3000));
    }
}
