using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

// #2563: a bass of a sample set without slides strikes once per beat of the song's meter from ample 3; ample 1 and 2 keep four strikes in every meter
public sealed class BassMeterTests
{
    [Theory]
    [InlineData(3, 4.0, 4)]
    [InlineData(3, 3.0, 3)]
    [InlineData(3, 5.0, 5)]
    [InlineData(3, 3.5, 4)]   // 7/8: the fourth strike is at 3/3.5 of the bar, inside it
    [InlineData(3, 1.5, 2)]   // 3/8
    [InlineData(2, 3.0, 4)]
    [InlineData(2, 5.0, 4)]
    [InlineData(1, 3.0, 4)]
    public void A_bass_strikes_once_per_beat_of_the_meter_from_ample_3(int version, double beats, int strikes)
    {
        RenderRequest r = Request(version, beats);
        Assert.Equal(strikes, SampledInstruments.BassStrikes(r, 1));
        int beat = (int)(r.SamplesPerBar / r.BeatsPerBar);
        if (version >= 3) Assert.True((strikes - 1) * beat < r.SamplesPerBar, "every strike of ample 3 falls inside its own bar");
    }

    [Fact]
    public void An_ample_3_bass_in_3_4_no_longer_strikes_on_the_next_bar()
    {
        RenderRequest r = Request(AmpleVersions.Current, 3.0);
        int beat = (int)(r.SamplesPerBar / r.BeatsPerBar);
        Assert.True(SampledInstruments.BassStrikes(r, 1) * beat <= r.SamplesPerBar);
        RenderRequest old = Request(2, 3.0);
        Assert.True(SampledInstruments.BassStrikes(old, 1) * beat > old.SamplesPerBar, "ample 2 keeps its fourth strike on the next bar (its sound)");
    }

    private static RenderRequest Request(int version, double beats)
    {
        int bar = (int)(44100 * beats / 2);   // 120 bpm: half a second per quarter
        return new RenderRequest(Sf2VoiceTests.Block("bass", "set growlybass"), EngineRig.Spec.Templates["bass"], 44100, bar, 1, 2, new HashSet<int> { 1, 2 },
            new Dictionary<string, byte[]>(StringComparer.Ordinal), 7, Path.GetTempPath())
        {
            AmpleVersion = version,
            BeatsPerBar = beats,
        };
    }
}
