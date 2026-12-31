using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// An effect with at/for that reads an arranged sound (here a mixer that runs over the whole song) is a placed effect from ample 3: it reads the bars of its
/// placement, runs on them as a take of its own bars and is placed by what reads it (issue 2480, EffectWindow); ample 1 and 2 play it over the whole input as before.
/// The oracle is the same effect on the instrument itself (<c>xi</c>), the placed effect of 2026-12-09: it must give the same take, for every effect type.
/// </summary>
[Trait("Category", "Engine")]
public sealed class EffectWindowTests
{
    // a different chord in each of 12 bars; the lead is quiet enough for the mixer (its soft clip starts near -1 dBFS), so the band is the lead sample for sample
    private static string Song(int ample, string crop = "", int at = 5, string type = "volume", string meter = "", string places = "")
    {
        string where = places.Length > 0 ? places : $"at {at} for 2";
        return $"composition \"fx\" {{ ample {ample}{(ample >= 3 ? "  takes 16" : "")}  tempo 120{meter}  master-seed 7 }}\n"
            + "midi-clip chords at 1 for 12 {\n  chords Am F C G Dm Em Bb E A D Am C\n}\n"
            + "synth lead {\n  gain -12 dB\n  from chords.notes -> notes\n}\n"
            + "mixer band {\n  inputs 1\n  from lead.audio -> audio1\n}\n"
            + $"{type} fx {where} {{\n{crop}  from band.audio -> audio\n}}\n"
            + $"{type} xi {where} {{\n  from lead.audio -> audio\n}}\n"
            + "master master {\n  tail off\n  from fx.audio -> audio\n}\n";
    }

    private static async Task<(EngineRig Rig, BuildReport Built, AmpleDocument Doc)> BuildAsync(string song, BuildOptions? options = null)
    {
        EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        return (rig, await rig.Engine.BuildAsync(doc, options), doc);
    }

    private static short[][] Slice(short[][] x, long a, long b) => [x[0][(int)a..(int)b], x[1][(int)a..(int)b]];

    private static int Sounding(short[][] take, long a, long b) => Enumerable.Range((int)a, (int)(b - a)).Count(i => take[0][i] != 0 || take[1][i] != 0);

    [Fact]
    public async Task Ample_3_makes_the_effect_a_placed_effect_on_its_own_bars()
    {
        (EngineRig rig, BuildReport built, _) = await BuildAsync(Song(3));
        using (rig)
        {
            short[][] band = P.Take(rig, built, "band"), fx = P.Take(rig, built, "fx"), master = P.Take(rig, built, "master");
            long from = 4L * P.Bar, to = 6L * P.Bar;
            Assert.True(Sounding(band, from, to) > 0 && Sounding(band, 0, from) > 0 && Sounding(band, to, band[0].Length) > 0, "the band sounds everywhere: the fixture tests nothing");
            Assert.Equal(0, P.Differ(band, P.Take(rig, built, "lead"), 0, band[0].Length));   // the mixer changes nothing here
            Assert.Equal(2L * P.Bar, fx[0].Length);   // its own two bars
            Assert.Equal(0, P.Differ(fx, Slice(band, from, to), 0, 2L * P.Bar));   // volume at its default: exactly the band in its own bars
            // what reads it places it: the master has the bars at 8 to 12 s and silence elsewhere (it was the whole band, 0 to 16 s)
            Assert.Equal(0, P.Differ(Slice(master, from, to), band, from, to));
            int[] seconds = [.. Enumerable.Range(0, master[0].Length / 44100).Where(s => Sounding(master, (long)s * 44100, (long)(s + 1) * 44100) > 0)];
            Assert.Equal([8, 9, 10, 11], seconds);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Ample_1_and_2_play_the_whole_input_as_before(int ample)
    {
        (EngineRig rig, BuildReport built, _) = await BuildAsync(Song(ample));
        using (rig)
        {
            short[][] band = P.Take(rig, built, "band"), fx = P.Take(rig, built, "fx");
            Assert.Equal(0, P.Differ(fx, band, 0, band[0].Length));
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_crop_word_decides_over_the_version_and_the_default_equals_no_word()
    {
        (EngineRig r3, BuildReport own3, _) = await BuildAsync(Song(3));
        (EngineRig r3w, BuildReport written3, _) = await BuildAsync(Song(3, "  crop own\n"));
        (EngineRig r3l, BuildReport legacy3, _) = await BuildAsync(Song(3, "  crop " + EffectWindow.Legacy + "\n"));
        (EngineRig r2w, BuildReport written2, _) = await BuildAsync(Song(2, "  crop own\n"));
        using (r3) using (r3w) using (r3l) using (r2w)
        {
            short[][] fx = P.Take(r3, own3, "fx"), band = P.Take(r3, own3, "band");
            Assert.Equal(2L * P.Bar, fx[0].Length);   // the default is the window, so the comparisons below are not between two whole takes
            Assert.Equal(0, P.Differ(P.Take(r3w, written3, "fx"), fx, 0, fx[0].Length));   // writing the default equals leaving it out
            Assert.Equal(0, P.Differ(P.Take(r3l, legacy3, "fx"), P.Take(r3l, legacy3, "band"), 0, band[0].Length));   // the old word: the whole input
            Assert.Equal(0, P.Differ(P.Take(r2w, written2, "fx"), fx, 0, fx[0].Length));   // the new word in an ample 2 song: the window
        }
    }

    /// <summary>The control of such an effect is no sound that is cut to its bars (the build stopped on it): it counts from the first bar of the effect, as on the instrument itself.</summary>
    [Fact]
    public async Task A_control_on_the_effect_counts_from_its_first_bar()
    {
        string song = Song(3).Replace(".audio -> audio\n}\nvolume xi", ".audio -> audio\n  from moves.level -> gain\n}\nvolume xi", StringComparison.Ordinal)
            .Replace("from lead.audio -> audio\n}", "from lead.audio -> audio\n  from moves.level -> gain\n}", StringComparison.Ordinal) + "curve moves {\n  value auto(1:300, 3:700)\n}\n";
        (EngineRig rig, BuildReport built, _) = await BuildAsync(song);
        using (rig)
        {
            short[][] fx = P.Take(rig, built, "fx"), band = P.Take(rig, built, "band");
            Assert.Equal(0, P.Differ(fx, P.Take(rig, built, "xi"), 0, 2L * P.Bar));
            Assert.NotEqual(0, P.Differ(fx, Slice(band, 4L * P.Bar, 6L * P.Bar), 0, 2L * P.Bar));   // the control does something
        }
    }

    [Fact]
    public async Task Moving_the_effect_makes_a_new_take_of_the_bars_it_moved_to()
    {
        (EngineRig rig, BuildReport first, _) = await BuildAsync(Song(3, at: 5));
        using (rig)
        {
            BuildReport moved = await rig.Engine.BuildAsync(EngineRig.Parse(Song(3, at: 7)));
            Assert.NotEqual(first.Blocks.Single(b => b.Block == "fx").TakeId, moved.Blocks.Single(b => b.Block == "fx").TakeId);
            Assert.Equal(0, P.Differ(P.Take(rig, moved, "fx"), Slice(P.Take(rig, moved, "band"), 6L * P.Bar, 8L * P.Bar), 0, 2L * P.Bar));
        }
    }

    [Fact]
    public async Task Migrating_an_ample_2_song_writes_the_old_reading_and_builds_bit_identical()
    {
        string two = Song(2);
        SongMigrationPlan plan = AmpleMigration.Plan(two, EngineRig.Spec);
        Assert.Equal(AmpleVersions.Current, plan.To);
        Assert.Contains("crop " + EffectWindow.Legacy, plan.Text, StringComparison.Ordinal);
        Assert.Equal(1, plan.Text.Split("crop ").Length - 1);   // only the effect that would change (xi reads an instrument)
        (EngineRig a, BuildReport before, _) = await BuildAsync(two);
        (EngineRig b, BuildReport after, _) = await BuildAsync(plan.Text);
        using (a) using (b)
        {
            foreach (string block in new[] { "lead", "band", "fx", "xi", "master" })
            {
                short[][] x = P.Take(a, before, block), y = P.Take(b, after, block);
                Assert.Equal(x[0].Length, y[0].Length);
                Assert.Equal(0, P.Differ(y, x, 0, x[0].Length));
            }
        }
    }

    [Fact]
    public void A_song_without_such_an_effect_gets_no_crop_line()
    {
        string text = Song(2).Replace("from band.audio -> audio\n}\n", "from lead.audio -> audio\n}\n", StringComparison.Ordinal);
        Assert.DoesNotContain("crop ", AmpleMigration.Plan(text, EngineRig.Spec).Text, StringComparison.Ordinal);
    }

    // the types the guard cannot build with their defaults: they need a second input or a file of their own (each is built by its own tests)
    private static readonly HashSet<string> NeedsMore = new(StringComparer.Ordinal) { "convolution", "talkbox", "ringmod" };

    // the types whose random pattern follows the name of the block: the oracle xi sounds, but is another pattern
    private static readonly HashSet<string> SeededByName = new(StringComparer.Ordinal) { "granular" };

    public static IEnumerable<object[]> EveryType => EffectWindow.Types.Where(t => !NeedsMore.Contains(t)).Order(StringComparer.Ordinal).Select(t => new object[] { t });

    // the guard against "a new option tested on one simple effect type only" (lesson of 2026-12-14): the rule runs over every effect type that has the crop line,
    // against the placed effect on the instrument (the oracle), and the take-relative ones (reverse, fade, trim, cut, chop, stretch, shift, rewind, scratch) must sound
    [Theory]
    [MemberData(nameof(EveryType))]
    [Trait("Speed", "Slow")]
    public async Task Every_effect_type_after_a_mixer_gives_the_take_of_the_same_effect_on_the_instrument(string type)
    {
        (EngineRig rig, BuildReport built, _) = await BuildAsync(Song(3, type: type));
        using (rig)
        {
            Assert.Equal("rendered", built.Blocks.Single(b => b.Block == "fx").Status);
            Assert.Equal(0, P.Differ(P.Take(rig, built, "band"), P.Take(rig, built, "lead"), 0, P.Take(rig, built, "lead")[0].Length));   // the oracle reads the same sound
            short[][] fx = P.Take(rig, built, "fx"), xi = P.Take(rig, built, "xi");
            Assert.Equal(xi[0].Length, fx[0].Length);
            if (!SeededByName.Contains(type)) Assert.Equal(0, P.Differ(fx, xi, 0, xi[0].Length));   // a seed that follows the block name gives another grain pattern to xi
            else Assert.True(Sounding(fx, 0, fx[0].Length) > 0 && Sounding(xi, 0, xi[0].Length) > 0);
            if (type is "reverse" or "fade" or "trim" or "cut" or "chop" or "stretch" or "shift" or "rewind" or "scratch")
            {
                Assert.True(Sounding(xi, 0, xi[0].Length) > 0, $"{type} on the instrument is silent: the oracle tests nothing");
                Assert.True(Sounding(fx, 0, fx[0].Length) > 0, $"{type} after a mixer is silent");
            }
        }
    }

    // the window is what the build keys the effect's take by (effect-window:<at>+<bars>) and what the planner asks about: its start and length are worked out here in frames
    // (tempo 120 in 4/4 at 44.1 kHz is 88,200 frames a bar), for an effect placed after bar 1, with an odd length and with two parts (#2747)
    private const long FramesPerBar = 88200;

    [Theory]
    [InlineData("at 5 for 3", 5, 3)]
    [InlineData("at 4 for 7", 4, 7)]
    [InlineData("at 3 for 1, 7 for 2", 3, 6)]
    public void The_window_of_an_effect_after_a_mixer_starts_at_its_first_bar_and_ends_with_its_last_part_in_frames(string places, int firstBar, int bars)
    {
        AmpleDocument doc = EngineRig.Parse(Song(3, places: places));
        BlockNode fx = doc.Blocks.Single(b => b.Name == "fx");
        (int At, int Bars)? window = EffectWindow.Of(fx, doc.Blocks, 3);
        Assert.NotNull(window);
        Assert.Equal((firstBar - 1) * FramesPerBar, (window.Value.At - 1) * FramesPerBar);
        Assert.Equal(bars * FramesPerBar, window.Value.Bars * FramesPerBar);
        Assert.Equal((firstBar, bars), window.Value);
    }

    [Fact]
    public void The_types_the_guard_leaves_out_are_the_only_ones_and_are_effect_types()
    {
        Assert.All(NeedsMore, t => Assert.Contains(t, EffectWindow.Types));
    }

    [Fact]
    public async Task Several_parts_make_one_window_from_the_first_bar_to_the_end_of_the_last()
    {
        (EngineRig rig, BuildReport built, _) = await BuildAsync(Song(3, places: "at 3 for 1, 7 for 1"));
        using (rig)
        {
            short[][] fx = P.Take(rig, built, "fx"), xi = P.Take(rig, built, "xi");
            Assert.Equal(5L * P.Bar, fx[0].Length);   // bars 3 to 7
            Assert.Equal(0, P.Differ(fx, xi, 0, xi[0].Length));
            Assert.Equal(0, P.Differ(fx, Slice(P.Take(rig, built, "band"), 2L * P.Bar, 7L * P.Bar), 0, 5L * P.Bar));
        }
    }

    [Fact]
    public async Task At_the_preview_rate_in_3_4_and_in_a_range_from_a_later_bar_the_effect_has_the_same_take()
    {
        const string Three = "  meter 3/4";
        BuildOptions preview = new("preview");
        (EngineRig full, BuildReport whole, _) = await BuildAsync(Song(3, meter: Three), preview);
        (EngineRig ranged, BuildReport part, _) = await BuildAsync(Song(3, meter: Three), new BuildOptions("preview", new BarRange(4, 5)));
        using (full) using (ranged)
        {
            short[][] fx = P.Take(full, whole, "fx"), xi = P.Take(full, whole, "xi"), inRange = P.Take(ranged, part, "fx");
            Assert.Equal(2 * 33075, fx[0].Length);   // two bars of 3/4 at 120 BPM and 22050 Hz
            Assert.Equal(0, P.Differ(fx, xi, 0, fx[0].Length));
            Assert.True(Sounding(fx, 0, fx[0].Length) > 0);
            Assert.Equal(fx[0].Length, inRange[0].Length);
            Assert.Equal(0, P.Differ(inRange, fx, 0, fx[0].Length));   // the range starts at bar 4: the window at bar 5 is read from bar 2 of the range's take
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [Trait("Speed", "Slow")]
    public async Task Pulse_plays_the_effect_as_Build_made_it(int ample)
    {
        (EngineRig rig, BuildReport built, AmpleDocument doc) = await BuildAsync(Song(ample));
        using (rig)
        {
            Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, built, "chords") };
            foreach (string block in new[] { "fx", "master" })
            {
                short[][] want = P.Take(rig, built, block);
                long length = want[0].LongLength;
                Assert.True(want[0].Any(v => v != 0), "silent: the fixture tests nothing");
                Assert.Equal(ample == 3 && block == "fx" ? 2L * P.Bar : 12L * P.Bar, length);
                foreach ((long a, long b) in new[] { (0L, length), (P.Bar - 77, (2L * P.Bar) + 5), (length - P.Bar, length) })
                {
                    Assert.Equal(0, P.Differ(new Planner(EngineRig.Spec, doc, notes, 12, P.FromStart).Range(block, a, b), want, a, b));
                    Planner local = new(EngineRig.Spec, doc, notes, 12, P.FromStart, Start.Checkpoint, new Checkpoints(), new SegmentStore(1L << 29, P.Bar, maxSegmentBars: 1), new StateLedger());
                    Assert.Equal(0, P.Differ(local.Range(block, a, b), want, a, b));
                }
            }
        }
    }

    [Fact]
    public async Task Pulse_refuses_an_effect_it_cannot_follow_with_the_reason()
    {
        (EngineRig rig, BuildReport built, AmpleDocument doc) = await BuildAsync(Song(3, type: "reverse"));
        using (rig)
        {
            Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, built, "chords") };
            NotSupportedException refused = Assert.Throws<NotSupportedException>(() => new Planner(EngineRig.Spec, doc, notes, 12, P.FromStart).Range("fx", 0, P.Bar));
            Assert.Contains("after a mixer", refused.Message, StringComparison.Ordinal);
        }
    }
}
