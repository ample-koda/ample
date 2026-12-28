using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The free phases of a synth and a sampler (<see cref="FreePhase"/>) run on the clock of the song: a clip that begins in bar 4 meets the LFO where the song has it, not at its start. The
/// numbers are worked out by hand against sin(2 pi rate t): at 120 BPM a bar is 2 s, so bar 4 starts at 6 s; the LFO of 0.1 Hz has run 0.6 of a cycle there, and drives <c>amp.level</c> by
/// 25 % of 48 dB = 12 dB times its value.
/// </summary>
[Trait("Category", "Engine")]
public sealed class FreePhaseTests
{
    private const string Legacy = "ample-legacy-v0.3.2";

    // a synth 2.0 that is a sine, whose level the free LFO moves: the level of the note tells where the LFO is
    private static string Song(int at, string header = "tempo 120", string rate = "0.1 Hz", string lfo = "retrigger free", string extra = "", int ample = 4) =>
        $"composition \"x\" {{ ample {ample}  takes 16  {header}  master-seed 7 }}\n"
        + $"midi-clip tune at {at} for 2 {{\n  notes 1:0:4:45:100\n}}\nsynth lead {{\n{extra}  osc 1 {{ wave sine }}\n  lfo 1 {{ shape sine  rate {rate}  {lfo} }}\n"
        + "  mod 1 { from lfo1  to amp.level  amount 25 % }\n  from tune.notes -> notes\n}\nmaster master {\n  tail off\n  from lead.audio -> audio\n}\n";

    private static async Task<(EngineRig Rig, BuildReport Built)> BuildAsync(string song, BuildOptions? options = null, EngineRig? use = null)
    {
        EngineRig rig = use ?? await EngineRig.CreateAsync();
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        Assert.Empty(doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message));
        BuildReport built = await rig.Engine.BuildAsync(doc, options);
        foreach (BlockResult bad in built.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        return (rig, built);
    }

    private static async Task<short[]> LeadAsync(string song)
    {
        (EngineRig rig, BuildReport built) = await BuildAsync(song);
        using (rig) return P.Take(rig, built, "lead")[0];
    }

    // the largest sample in the 20 ms around half a second into the take (44100 Hz): the note is a 110 Hz sine, so a window holds two periods
    private static double Level(short[] take) => Enumerable.Range(22050 - 441, 882).Max(i => Math.Abs((double)take[i]));

    private static double Db(double lfo) => Math.Pow(10, 12 * lfo / 20);

    private static double Sin(double cycles) => Math.Sin(2 * Math.PI * cycles);

    [Fact]
    public async Task A_clip_in_bar_4_meets_the_free_lfo_where_the_song_has_it()
    {
        // 0.5 s into the note the song is at 6.5 s: 0.65 cycles, sin = -0.8090, 12 dB x that = -9.708 dB. From the block: 0.05 cycles, sin = 0.3090, +3.708 dB. The ratio is 0.2133
        double now = Level(await LeadAsync(Song(4))), old = Level(await LeadAsync(Song(4, extra: $"  free-phase {Legacy}\n")));
        double wanted = Db(Sin(0.65)) / Db(Sin(0.05));
        Assert.Equal(0.2133, wanted, 3);
        Assert.InRange(now / old, wanted * 0.98, wanted * 1.02);
        // in bar 1 both are the same: the song and the block start together
        Assert.Equal(await LeadAsync(Song(1)), await LeadAsync(Song(1, extra: $"  free-phase {Legacy}\n")));
        // and the word keeps the sound of the clip in bar 1 wherever the clip is
        Assert.Equal(await LeadAsync(Song(1)), await LeadAsync(Song(4, extra: $"  free-phase {Legacy}\n")));
    }

    [Fact]
    public async Task With_a_later_tempo_the_lfo_is_where_the_clock_of_the_song_has_it_not_where_bars_times_a_length_says()
    {
        // 120 BPM in bar 1 (2 s), 60 BPM from bar 2 (4 s a bar): bar 4 starts at 2 + 4 + 4 = 10 s.
        // 0.07 Hz: 0.5 s into the note it is at 10.5 s = 0.735 cycles, sin = -0.9956; from the block 0.035, sin = 0.2181
        // (three bars of the first length, 6.5 s, would be 0.455 cycles, sin = 0.2790: another number)
        string header = "tempo 120  tempo 60 at 2";
        double now = Level(await LeadAsync(Song(4, header, "0.07 Hz"))), old = Level(await LeadAsync(Song(4, header, "0.07 Hz", extra: $"  free-phase {Legacy}\n")));
        double wanted = Db(Sin(0.735)) / Db(Sin(0.035)), bars = Db(Sin(0.455)) / Db(Sin(0.035));
        Assert.Equal(0.187, wanted, 3);
        Assert.InRange(now / old, wanted * 0.98, wanted * 1.02);
        Assert.True(Math.Abs(now / old - bars) > 0.01, "bars times a length would give another level");
    }

    [Fact]
    public async Task A_sampler_counts_from_the_song_too()
    {
        // the same song with a sampler that plays a 110 Hz sine: 0.5 s into the note the level is the same worked-out number as for the synth
        async Task<short[]> Sampler(string extra)
        {
            using EngineRig rig = await EngineRig.CreateAsync();
            short[] tone = [.. Enumerable.Range(0, 44100 * 4).Select(i => (short)Math.Round(Math.Sin(2 * Math.PI * 110 * i / 44100) * 12000))];
            await File.WriteAllBytesAsync(Path.Combine(rig.ProjectRoot, "tone.wav"), Wav.Encode(tone, 44100));
            string song = Song(4).Replace("synth lead {\n", "sampler lead {\n  file tone.wav\n  root 45\n  mode hold\n" + extra, StringComparison.Ordinal)
                .Replace("  osc 1 { wave sine }\n", string.Empty, StringComparison.Ordinal);
            (_, BuildReport built) = await BuildAsync(song, use: rig);
            return P.Take(rig, built, "lead")[0];
        }

        double now = Level(await Sampler(string.Empty)), old = Level(await Sampler($"  free-phase {Legacy}\n"));
        double wanted = Db(Sin(0.65)) / Db(Sin(0.05));
        Assert.InRange(now / old, wanted * 0.98, wanted * 1.02);
    }

    [Fact]
    public async Task A_range_of_the_song_has_the_samples_of_that_part_of_the_whole()
    {
        string song = Song(4);
        (EngineRig whole, BuildReport all) = await BuildAsync(song);
        (EngineRig ranged, BuildReport part) = await BuildAsync(song, new BuildOptions(Range: new BarRange(4, 2)));
        using (whole)
        using (ranged)
        {
            short[] a = Master(whole, all), b = Master(ranged, part);
            Assert.Equal(2 * P.Bar, b.Length);
            Assert.Equal(a[(3 * P.Bar)..(5 * P.Bar)], b);
            Assert.Contains(a[(3 * P.Bar)..(5 * P.Bar)], v => v != 0);
        }
    }

    private static short[] Master(EngineRig rig, BuildReport report) => ChannelAudio.Decode(rig.Master(report)).Buffer.Left;

    [Fact]
    public async Task Moving_a_clip_is_a_new_take_only_where_a_free_phase_counts_from_the_song()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string Status(BuildReport report) => report.Blocks.Single(b => b.Block == "lead").Status;
        Assert.Equal("rendered", Status((await BuildAsync(Song(4), use: rig)).Built));
        Assert.Equal("cached", Status((await BuildAsync(Song(4), use: rig)).Built));
        Assert.Equal("rendered", Status((await BuildAsync(Song(5), use: rig)).Built));   // the song has the LFO elsewhere
        // an LFO that starts at every note, and the old reading, sound the same wherever the clip is: the take is kept
        string note = Song(4, lfo: "retrigger note"), kept = Song(4, extra: $"  free-phase {Legacy}\n");
        Assert.Equal("rendered", Status((await BuildAsync(note, use: rig)).Built));
        Assert.Equal("cached", Status((await BuildAsync(note.Replace("tune at 4", "tune at 6", StringComparison.Ordinal), use: rig)).Built));
        Assert.Equal("rendered", Status((await BuildAsync(kept, use: rig)).Built));
        Assert.Equal("cached", Status((await BuildAsync(kept.Replace("tune at 4", "tune at 6", StringComparison.Ordinal), use: rig)).Built));
        // a song of ample 3 reads the old count through the migration step, and keeps its takes when a clip moves
        string three = Song(4, ample: 3);
        Assert.Equal("cached", Status((await BuildAsync(three, use: rig)).Built));   // the take of the song that says the word: the same plan
        Assert.Equal("cached", Status((await BuildAsync(three.Replace("tune at 4", "tune at 6", StringComparison.Ordinal), use: rig)).Built));
    }

    [Fact]
    public async Task A_song_of_ample_3_keeps_its_sound_with_the_step_and_without_the_word()
    {
        string old = Song(4, ample: 3);
        string migrated = AmpleMigration.Plan(old, EngineRig.Spec).Text;
        Assert.Contains($"  free-phase {Legacy}\n", migrated, StringComparison.Ordinal);
        Assert.Equal(await LeadAsync(old), await LeadAsync(migrated));
        Assert.Equal(await LeadAsync(Song(1, ample: 3)), await LeadAsync(old));   // the block counted from its own first bar
        // where the clip begins in bar 1 nothing differs, so the step writes no word
        Assert.DoesNotContain("free-phase", AmpleMigration.Plan(Song(1, ample: 3), EngineRig.Spec).Text, StringComparison.Ordinal);
        // and a synth without a free phase gets none wherever it begins
        Assert.DoesNotContain("free-phase", AmpleMigration.Plan(Song(4, lfo: "retrigger note", ample: 3), EngineRig.Spec).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_bar_a_block_starts_at_is_one_rule_for_the_build_and_the_migration()
    {
        AmpleDocument doc = Parser.Parse(Song(4), EngineRig.Spec);
        foreach (BlockNode block in doc.Blocks) Assert.Equal(BlockOrigin.Of(block, doc.Blocks, []), BlockTiming.Origin(block, doc, []));
        Assert.Equal(4, BlockOrigin.Of(doc.Blocks.Single(b => b.Name == "lead"), doc.Blocks, []));
        Assert.Equal(4, FreePhase.OriginIn(doc.Blocks.Single(b => b.Name == "lead"), doc.Blocks));
        AmpleDocument first = Parser.Parse(Song(1), EngineRig.Spec);
        Assert.Null(FreePhase.OriginIn(first.Blocks.Single(b => b.Name == "lead"), first.Blocks));
        AmpleDocument kept = Parser.Parse(Song(4, extra: $"  free-phase {Legacy}\n"), EngineRig.Spec);
        Assert.Null(FreePhase.OriginIn(kept.Blocks.Single(b => b.Name == "lead"), kept.Blocks));
        AmpleDocument oscillator = Parser.Parse(Song(4, lfo: "retrigger note").Replace("wave sine", "wave sine  phase-mode free", StringComparison.Ordinal), EngineRig.Spec);
        Assert.Equal(4, FreePhase.OriginIn(oscillator.Blocks.Single(b => b.Name == "lead"), oscillator.Blocks));   // a free oscillator counts too
    }

    // the take of the renderer and the live twin: the request says where the take lies on the clock of the song
    private const int Rate = 16000;
    private const int Bar = 2 * Rate;
    private static readonly byte[] Notes = Encoding.UTF8.GetBytes("{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":4,\"pitch\":45,\"velocity\":100}]}");

    private static BlockNode Lead(string extra)
    {
        AmpleDocument doc = Parser.Parse(Song(1, extra: extra), EngineRig.Spec);
        return doc.Blocks.Single(b => b.Name == "lead");
    }

    [Fact]
    public void The_renderer_and_the_live_twin_count_from_the_origin_of_the_request()
    {
        BlockNode now = Lead(string.Empty), old = Lead($"  free-phase {Legacy}\n");
        short[] Take(BlockNode block, long origin)
        {
            RenderRequest request = new(block, EngineRig.Spec.Templates["synth"], Rate, Bar, 1, 2, new HashSet<int> { 1, 2 },
                new Dictionary<string, byte[]> { ["notes"] = Notes }, 9, Path.GetTempPath())
            {
                BeatsPerBar = 4,
                AmpleVersion = 4,
                SongOrigin = origin,
            };
            return StereoWav.Decode(new SynthRenderer().RenderAsync(request, CancellationToken.None).AsTask().GetAwaiter().GetResult().Single().Data).Buffer.Left;
        }

        short[] Twin(BlockNode block, long start)
        {
            IStreamingInstrument one = StreamingInstruments.Create(block, EngineRig.Spec.Templates["synth"], Notes,
                new StreamTiming(1, Bar, Rate, Rate, 4, 4, false, false) { ClockStart = start }, 2, 9, Path.GetTempPath())
                ?? throw new InvalidOperationException("no twin");
            return SynthTwoTwinTests.Play(one, 2L * Bar, () => 1000).Left;
        }

        short[] built = Take(now, 3L * Bar), same = Take(now, 0), kept = Take(old, 3L * Bar);
        Assert.NotEqual(built, same);
        Assert.Equal(same, kept);   // the old word ignores where the clip lies
        Assert.True(Math.Abs(Peak(built) - Peak(same)) > 1);
        // the twin plays the take, in any buffer: both with the origin and with the word
        Assert.Equal(built.Length, Twin(now, 3L * Bar).Length);
        Assert.Equal(built, Twin(now, 3L * Bar));
        Assert.Equal(same, Twin(old, 3L * Bar));
    }

    private static double Peak(short[] take) => Enumerable.Range(Rate / 2 - 160, 320).Max(i => Math.Abs((double)take[i]));
}
