using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>Speech words mode tuning: from ample 2 note 69 is 440 Hz (tuning concert); ample 1 songs and tuning voice map reference_midi to reference_hz or pitch_hz as before.</summary>
[Trait("Category", "Speech")]
public sealed class SpeechTuningTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-speech-tuning-").FullName;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(folder, true);
        }
        catch (IOException)
        {
            // A locked file on Windows must not fail the run.
        }
    }

    private async Task<(BuildEngine Engine, Takebank Bank)> RigAsync()
    {
        string root = Path.Combine(folder, "p" + Guid.NewGuid().ToString("N")[..8]);
        PhysicalFileSystem fs = new();
        using OpenProject p = await ProjectStore.CreateAsync(fs, new SystemClock(), new GuidV7Generator(), root, "proj");
        Takebank bank = Takebank.Open(fs, new SystemClock(), root);
        return (new BuildEngine(bank, EngineRig.Spec, p.Manifest.Id, root), bank);
    }

    private static string Song(int ample, string speechLines, int note = 69) =>
        $"composition \"s\" {{ ample {ample}  tempo 120  master-seed 1 }}\n"
        + $"midi-clip c at 1 for 1 {{\n  notes 1:0:2:{note}:100\n}}\n"
        + "speech v at 1 for 1 {\n  mode words\n  text \"mama\"\n  from c.notes -> notes\n" + speechLines + "}\n"
        + "master out {\n  from v.audio -> audio\n}\n";

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        AmpleDocument doc = Parser.Parse(text, EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return doc;
    }

    private static async Task<(short[] Samples, int Rate)> TakeAsync(BuildEngine engine, Takebank bank, string song)
    {
        BuildReport report = await engine.BuildAsync(Parse(song), new BuildOptions());
        BlockResult r = report.Blocks.Single(b => b.Block == "v");
        Assert.True(r.Status is "rendered" or "cached", r.Status + ": " + r.Message);
        await using Stream data = bank.OpenData(bank.GetTake(r.TakeId!).Data.First(d => d.Role is "audio" or "out").DataId);
        using MemoryStream ms = new();
        await data.CopyToAsync(ms);
        (short[] samples, int rate) = Wav.Decode(ms.ToArray());
        return (samples, rate);
    }

    // the pitch of the steady part: the best autocorrelation lag in a quarter of an octave around the expected pitch, refined by a parabola through its neighbours
    private static double Hz(short[] x, int rate, double fromSeconds, double seconds, double nearHz)
    {
        int from = (int)(fromSeconds * rate), count = (int)(seconds * rate);
        double[] seg = [.. x.Skip(from).Take(count).Select(v => (double)v)];
        int minLag = (int)(rate / (nearHz * 1.25)), maxLag = (int)(rate / (nearHz * 0.8));
        double Ac(int lag) { double s = 0; for (int i = 0; i + lag < seg.Length; i++) s += seg[i] * seg[i + lag]; return s / (seg.Length - lag); }
        int best = minLag;
        double bestValue = double.MinValue;
        for (int lag = minLag; lag <= maxLag; lag++)
        {
            double v = Ac(lag);
            if (v > bestValue) { bestValue = v; best = lag; }
        }

        double a = Ac(best - 1), b = Ac(best), c = Ac(best + 1);
        double shift = (a - c) / (2 * (a - (2 * b) + c));
        return rate / (best + shift);
    }

    [Theory]
    [InlineData("engine flite\n  voice kal16\n")]
    [InlineData("engine flite\n  voice slt\n")]
    [InlineData("engine flite\n  voice rms\n")]
    [InlineData("engine flite\n  voice awb\n")]
    public async Task Note_69_is_440_Hz_within_5_cents_in_ample_2_for_the_flite_voices(string engineLines)
    {
        (BuildEngine engine, Takebank bank) = await RigAsync();
        (short[] samples, int rate) = await TakeAsync(engine, bank, Song(2, "  " + engineLines));
        double hz = Hz(samples, rate, 0.05, 0.25, 440);
        double cents = 1200 * Math.Log2(hz / 440);
        Assert.InRange(cents, -5, 5);
    }

    // humanico and retro: the pitch handed to the synthesiser is 440 Hz (the same sound, to the last bits of 2^(9/12), as reference 440 Hz at note 69 under tuning voice); the Humanico voice
    // itself lands 7 cents sharp (its own synthesis, the same under any tuning), and the retro planner moves the pitch inside a word, so those are not measured to 5 cents
    [Theory]
    [InlineData("engine humanico\n")]
    [InlineData("engine retro\n")]
    public async Task Note_69_asks_the_humanico_and_retro_synthesisers_for_440_Hz(string engineLines)
    {
        (BuildEngine engine, Takebank bank) = await RigAsync();
        short[] concert = (await TakeAsync(engine, bank, Song(2, "  " + engineLines))).Samples;
        short[] asked = (await TakeAsync(engine, bank, Song(2, "  " + engineLines + "  tuning voice\n  reference_midi 69\n  reference_hz 440\n"))).Samples;
        Assert.Equal(asked.Length, concert.Length);
        double diff = asked.Zip(concert, (x, y) => Math.Abs(x - (double)y)).Sum(), size = asked.Sum(x => Math.Abs((double)x));
        Assert.True(diff < 0.15 * size, "the same sound up to the last bits of 261.63 * 2^(9/12) against 440: " + diff / size);
        if (engineLines.Contains("humanico", StringComparison.Ordinal)) Assert.InRange(1200 * Math.Log2(Hz(concert, 44100, 0.05, 0.25, 440) / 440), -10, 10);
    }

    [Fact]
    public async Task Concert_follows_equal_temperament_for_other_notes_and_a_written_reference_hz_wins()
    {
        (BuildEngine engine, Takebank bank) = await RigAsync();
        (short[] a, int rate) = await TakeAsync(engine, bank, Song(2, "  engine humanico\n", 60));
        Assert.InRange(1200 * Math.Log2(Hz(a, rate, 0.05, 0.25, 261.6256) / 261.6256), -10, 10);
        (short[] b, _) = await TakeAsync(engine, bank, Song(2, "  engine humanico\n  reference_hz 200\n", 60));
        Assert.InRange(1200 * Math.Log2(Hz(b, rate, 0.05, 0.25, 200) / 200), -10, 10);
    }

    [Theory]
    [InlineData("engine flite\n  voice kal16\n", "95")]
    [InlineData("engine humanico\n", "105")]
    [InlineData("engine retro\n", "105")]
    [Trait("Speed", "Slow")]
    public async Task An_ample_1_song_keeps_its_sound_and_tuning_voice_is_the_old_mapping(string engineLines, string oldReference)
    {
        (BuildEngine engine, Takebank bank) = await RigAsync();
        short[] ample1 = (await TakeAsync(engine, bank, Song(1, "  " + engineLines))).Samples;
        short[] explicitOld = (await TakeAsync(engine, bank, Song(1, "  " + engineLines + "  reference_hz " + oldReference + "\n"))).Samples;
        short[] voice = (await TakeAsync(engine, bank, Song(2, "  " + engineLines + "  tuning voice\n"))).Samples;
        Assert.Equal(explicitOld, ample1);   // the old default reference is pitch_hz (95 Hz for flite kal16, else 105)
        Assert.Equal(explicitOld, voice);
        short[] concert = (await TakeAsync(engine, bank, Song(2, "  " + engineLines))).Samples;
        Assert.NotEqual(ample1, concert);
    }

    [Fact]
    public void The_migration_of_an_ample_1_words_song_writes_tuning_voice_and_leaves_text_mode_alone()
    {
        AmpleDocument words = Parse(Song(1, "  engine humanico\n"));
        BlockNode migrated = AmpleVersions.ForBuild(words).Blocks.Single(b => b.Name == "v");
        Assert.Equal("voice", migrated.Parameters.Single(p => p.Name == "tuning").Value);
        AmpleDocument text = Parse("composition \"s\" { ample 1  tempo 120  master-seed 1 }\nspeech v at 1 for 1 {\n  text \"hello\"\n}\nmaster out {\n  from v.audio -> audio\n}\n");
        Assert.DoesNotContain(AmpleVersions.ForBuild(text).Blocks.Single(b => b.Name == "v").Parameters, p => p.Name == "tuning");
    }
}
