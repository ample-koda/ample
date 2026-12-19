using System.Buffers.Binary;
using System.Text.Json;
using Ample.Engine.Engine;

namespace Ample.Core.Tests;

[Trait("Category", "Engine")]
public sealed class TakeCensusTests
{
    private const string Song = "composition \"census\" { ample 1  tempo 120  master-seed 7 }\n"
        + "midi-clip notes at 1 for 4 {\n  chords Am F C G\n}\n"
        + "piano p at 1 for 4 {\n  from notes.notes -> notes\n}\n"
        + "reverb r1 {\n  from p.audio -> audio\n}\n"
        + "chorus r2 {\n  from r1.audio -> audio\n}\n"
        + "width r3 {\n  from r2.audio -> audio\n}\n"
        + "drums d at 5 for 4 {\n  pattern beat-A\n}\n"
        + "mixer mix {\n  from r3.audio -> audio1\n  from d.audio -> audio2\n}\n"
        + "master master bake {\n  from mix.audio -> audio\n}\n";

    private static byte[] Wav(int rate, int channels, bool floats, params (int Frames, float Value)[] runs)
    {
        int width = floats ? 4 : 2;
        int frames = runs.Sum(r => r.Frames);
        byte[] wav = new byte[44 + frames * channels * width];
        "RIFF"u8.CopyTo(wav);
        "WAVEfmt "u8.CopyTo(wav.AsSpan(8));
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20), (short)(floats ? 3 : 1));
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22), (short)channels);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24), rate);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34), (short)(width * 8));
        int at = 44;
        foreach ((int n, float v) in runs)
        {
            for (int f = 0; f < n; f++)
            {
                for (int c = 0; c < channels; c++)
                {
                    if (floats) BinaryPrimitives.WriteSingleLittleEndian(wav.AsSpan(at), v);
                    else BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(at), (short)v);
                    at += width;
                }
            }
        }

        return wav;
    }

    [Fact]
    public void Zero_runs_count_only_runs_of_a_second_or_more_in_every_channel()
    {
        // rate 100: a run of 100 frames counts, a run of 99 does not; -0.0 is a zero
        (long frames, long zero) = TakeCensus.ZeroRuns(Wav(100, 2, true, (250, 0f), (10, 0.5f), (99, 0f), (10, 0.5f), (100, -0f), (1, 0.25f)));
        Assert.Equal(470, frames);
        Assert.Equal(350, zero);
        (long f16, long z16) = TakeCensus.ZeroRuns(Wav(100, 1, false, (100, 0f), (5, 7f), (100, 0f)));
        Assert.Equal(205, f16);
        Assert.Equal(200, z16);
        Assert.Equal((0L, 0L), TakeCensus.ZeroRuns("not a wav"u8));
    }

    [Fact]
    public async Task A_built_chain_into_a_mixer_is_classified_by_its_consumers()
    {
        using EngineRig r = await EngineRig.CreateAsync();
        Ample.Language.AmpleDocument doc = EngineRig.Parse(Song);
        BuildReport report = await r.Engine.BuildAsync(doc);

        TakeCensusReport census = TakeCensus.Of(r.Bank, doc, report);

        Dictionary<string, TakeClass> byBlock = census.Takes.ToDictionary(t => t.Block, t => t.Class);
        Assert.Equal(TakeClass.ChainInterior, byBlock["p"]);
        Assert.Equal(TakeClass.ChainInterior, byBlock["r1"]);
        Assert.Equal(TakeClass.ChainInterior, byBlock["r2"]);
        Assert.Equal(TakeClass.MixerInput, byBlock["r3"]);
        Assert.Equal(TakeClass.MixerInput, byBlock["d"]);
        Assert.Equal(TakeClass.Other, byBlock["mix"]);
        Assert.Equal(TakeClass.Master, byBlock["master"]);
        Assert.Equal(3, census.Totals.Single(t => t.Class == TakeClass.ChainInterior).Takes);
        // the drums placed at bar 5 are a shorter take than the whole-song chain
        Assert.True(census.Takes.Single(t => t.Block == "d").Bytes < census.Takes.Single(t => t.Block == "r3").Bytes);
        Assert.All(census.Takes.Where(t => t.Class == TakeClass.ChainInterior), t => Assert.Equal(1, t.Consumers));
        using JsonDocument json = JsonDocument.Parse(census.ToJson());
        Assert.Equal(census.Takes.Count, json.RootElement.GetProperty("takes").GetArrayLength());
    }

    [Fact]
    public async Task A_block_without_a_live_twin_is_needed_by_the_live_tree()
    {
        using EngineRig r = await EngineRig.CreateAsync();
        Ample.Language.AmpleDocument doc = EngineRig.Parse(Song);
        BuildReport report = await r.Engine.BuildAsync(doc);

        TakeCensusReport census = TakeCensus.Of(r.Bank, doc, report, b => b.Name == "r1" ? "no twin" : null);

        Assert.Equal(TakeClass.FuseNeeded, census.Takes.Single(t => t.Block == "r1").Class);
        Assert.Equal(TakeClass.ChainInterior, census.Takes.Single(t => t.Block == "r2").Class);
    }
}
