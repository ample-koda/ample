using System.Text;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The output limit of the delay-llama (ample 3, owner 2026-12-13): limit clean keeps a loud peak's waveform, the knee of ample 2 bends it; the block plays the
/// reading of its song's version unless it writes limit; AMP5942 for an ample 2 llama the knee bends by more than 1 dB.
/// </summary>
public sealed class DelayLlamaLimitTests : IDisposable
{
    private const int Rate = 22050;
    private const int Bar = Rate * 2;   // 120 BPM
    private const int Length = Rate * 2;
    private readonly string folder = Directory.CreateTempSubdirectory("ample-llama-limit-").FullName;

    // a loud high note: before the end of the voice it peaks at about +10 dBFS (measured), so the knee bends every period of it
    private static readonly DelayLlama.Note[] Loud = [new DelayLlama.Note(0, Rate * 3 / 2, 96, 127)];

    public void Dispose() => Directory.Delete(folder, true);

    // the voice with the leveler off is linear in gain until its end: the same render 40 dB down and scaled back up is the voice before the end
    private static double[] Voice(double gainDb, bool knee, DelayLlama.Note[] notes) =>
        DelayLlama.Render(notes, new DelayLlama.Settings(Voice: 0.5, Mouth: 1, GainDb: gainDb, Leveler: 0) { Knee = knee }, Rate, Length, 1).Left;

    // what is not a gain of the reference in windows of 5 ms (the bent part of a waveform), in dB below the signal
    private static double Residue(double[] reference, double[] output)
    {
        int window = Rate / 200;
        double error = 0, signal = 0;
        for (int at = 0; at < reference.Length; at += window)
        {
            int end = Math.Min(reference.Length, at + window);
            double xy = 0, xx = 0;
            for (int i = at; i < end; i++)
            {
                xy += reference[i] * output[i];
                xx += reference[i] * reference[i];
            }

            double k = xx > 0 ? xy / xx : 0;
            for (int i = at; i < end; i++)
            {
                double d = output[i] - (k * reference[i]);
                error += d * d;
                signal += output[i] * output[i];
            }
        }

        return 10 * Math.Log10(error / signal);
    }

    [Fact]
    public void A_loud_high_note_keeps_its_waveform_with_the_clean_limit_and_is_bent_by_the_knee()
    {
        double[] reference = [.. Voice(-40, true, Loud).Select(v => v * 100)];   // 0 dB: 40 dB up again
        Assert.True(reference.Max(Math.Abs) > 2, "the note reaches past full scale before the end of the voice");
        double[] clean = Voice(0, false, Loud), knee = Voice(0, true, Loud);
        double cleanResidue = Residue(reference, clean), kneeResidue = Residue(reference, knee);
        // measured: knee -12.9 dB, clean -36.6 dB (the clean limit only turns the voice down; what is left is the step of its gain on a new peak)
        Assert.True(kneeResidue > -20, $"knee {kneeResidue:0.0} dB");
        Assert.True(cleanResidue < -30, $"clean {cleanResidue:0.0} dB");
        Assert.True(clean.Max(Math.Abs) <= DelayLlama.OutputStage.Ceiling + 1e-12, $"peak {clean.Max(Math.Abs)}");
    }

    [Fact]
    public void A_voice_below_the_knee_is_the_same_in_both_readings()
    {
        DelayLlama.Note[] quiet = [new DelayLlama.Note(0, Rate, 60, 90)];
        double[] clean = Voice(-12, false, quiet), knee = Voice(-12, true, quiet);
        Assert.True(knee.Max(Math.Abs) < DelayLlama.OutputStage.KneeStart);
        Assert.Equal(knee, clean);
    }

    [Fact]
    public void The_clean_limit_holds_its_gain_and_lets_go_slowly()
    {
        DelayLlama.OutputStage stage = new(false, Rate);
        Assert.Equal((0.5, -0.5), stage.Next(0.5, -0.5));   // below the ceiling nothing changes
        (double l, _) = stage.Next(2, 0);
        Assert.Equal(DelayLlama.OutputStage.Ceiling, l, 12);
        // held: 50 ms later a quiet sample is still turned down by the same gain
        for (int i = 0; i < (Rate / 20) - 2; i++) stage.Next(0.1, 0.1);
        Assert.Equal(0.1 * DelayLlama.OutputStage.Ceiling / 2, stage.Next(0.1, 0.1).Left, 12);
        // then back up over 400 ms (a full second later it is almost back)
        double last = 0;
        for (int i = 0; i < Rate; i++) last = stage.Next(0.1, 0.1).Left;
        Assert.InRange(last, 0.098, 0.1);
    }

    private async Task<IReadOnlyList<RenderOutput>> BlockAsync(int ampleVersion, string? limit)
    {
        BlockNode block = new() { Type = "delay-llama", Name = "llama" };
        block.Parameters.Add(new Parameter("leveler", "0", 0));
        block.Parameters.Add(new Parameter("gain", "0 dB", 0));
        block.Parameters.Add(new Parameter("mouth", "100", 0));
        if (limit is not null) block.Parameters.Add(new Parameter("limit", limit, 0));
        string notes = """{"notes":[{"bar":1,"beat":0,"beats":6,"pitch":96,"velocity":127}]}""";
        Dictionary<string, byte[]> inputs = new() { ["notes"] = Encoding.UTF8.GetBytes(notes) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["delay-llama"], Rate, Bar, 1, 2, new HashSet<int> { 1, 2 }, inputs, 7, folder)
        {
            AmpleVersion = ampleVersion,
        };
        return await BuiltInRenderers.All.Single(r => r.BlockType == "delay-llama").RenderAsync(request, CancellationToken.None);
    }

    private static short Peak(IReadOnlyList<RenderOutput> outputs) => ChannelAudio.Decode(outputs[0].Data).Buffer.Left.Max(v => (short)Math.Abs((int)v));

    private static string Warnings(IReadOnlyList<RenderOutput> outputs) =>
        outputs.FirstOrDefault(o => o.Role == "warnings") is { } w ? Encoding.UTF8.GetString(w.Data) : string.Empty;

    [Fact]
    public async Task The_block_plays_the_reading_of_its_song_and_a_written_limit_wins()
    {
        IReadOnlyList<RenderOutput> two = await BlockAsync(2, null), three = await BlockAsync(3, null);
        IReadOnlyList<RenderOutput> twoClean = await BlockAsync(2, "clean"), threeOld = await BlockAsync(3, LlamaLimit.Legacy);
        Assert.Equal(three[0].Data, twoClean[0].Data);
        Assert.Equal(two[0].Data, threeOld[0].Data);
        Assert.NotEqual(two[0].Data, three[0].Data);
        // the knee lets a peak reach about full scale, the clean limit stops at -0.5 dBFS
        Assert.True(Peak(three) <= (short)Math.Ceiling(DelayLlama.OutputStage.Ceiling * 32767), Peak(three).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.True(Peak(two) > Peak(three));
    }

    [Fact]
    public async Task An_ample_2_llama_the_knee_bends_gets_AMP5942_and_a_clean_or_ample_3_one_does_not()
    {
        string warning = Warnings(await BlockAsync(2, null));
        Assert.StartsWith("AMP5942: delay-llama \"llama\"", warning, StringComparison.Ordinal);
        Assert.Contains("limit clean", warning, StringComparison.Ordinal);
        Assert.Equal(string.Empty, Warnings(await BlockAsync(2, "clean")));
        Assert.Equal(string.Empty, Warnings(await BlockAsync(3, null)));
        Assert.Equal(string.Empty, Warnings(await BlockAsync(3, LlamaLimit.Legacy)));   // asked for in an ample 3 song
    }
}
