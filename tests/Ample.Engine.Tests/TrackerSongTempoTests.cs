using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Audio.Tracker;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Core.Tests;

/// <summary>A tracker with <c>tempo song</c> in a song whose tempo changes later (plan/tracker/LIVE-TEMPO.md): its rows stay on the beats of the song, in the build and live.</summary>
[Trait("Category", "Engine")]
public sealed class TrackerSongTempoTests
{
    private const string Later = "120  tempo 151.3 at 2  tempo 90 at 4 over 1";

    private static string Song(string lines, string tempos = Later, string place = "at 1 for 6") => TrackerRig.Song("seven", lines, place, tempo: tempos);

    private static long[] NotesOf(string root, BlockNode block, SongClock? clock) =>
        [.. TrackerNotes.Events(PreparedOf(root, block, clock).Plan, CancellationToken.None).Where(e => e.Channel == 1).Select(e => e.Frame)];

    private static TrackerPrepared PreparedOf(string root, BlockNode block, SongClock? clock) => TrackerPrepared.Of(
        BuildFiles.Of(root, null), block, new BlockClock(44100, 88200, 4, 120_000, 4) { Song = clock }, 6, null, TrackerLimits.Default, CancellationToken.None);

    [Fact]
    public async Task Every_row_falls_on_its_sixteenth_of_the_song()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("seven");
        AmpleDocument doc = TrackerRig.Parse(Song("  tempo song\n  end loop\n"));
        SongClock clock = BuildEngine.SongClockOf(doc);
        BlockNode block = doc.Blocks.Single(b => b.Name == "t");
        long[] notes = NotesOf(rig.Root, block, clock);
        Assert.InRange(notes.Length, 40, 49);   // an eighth each
        for (int i = 0; i < notes.Length; i++) Assert.InRange((clock.QuartersAt(notes[i]) - (i / 2.0)) * clock.FramesPerQuarterAt(notes[i]), -2.5, 2.5);
        Assert.InRange(notes[40] - clock.BarStart(6), -2, 2);

        // the same block at one tempo keeps its options, so its takes are found again
        Assert.DoesNotContain("map", PreparedOf(rig.Root, block, null).Plan.Options.Identity, StringComparison.Ordinal);
    }

    /// <summary>A tick is cut to whole frames at the first tempo and then follows the song: every row is early by one share, before, in and after the ramp.</summary>
    /// <returns>The task.</returns>
    [Fact]
    [Trait("Tracker", "V-29")]
    public async Task With_the_ticks_of_OpenMPT_the_module_runs_ahead_by_the_same_share_at_every_tempo()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("seven");
        AmpleDocument doc = TrackerRig.Parse(Song("  tempo song\n  ticks openmpt\n  end loop\n"));
        SongClock clock = BuildEngine.SongClockOf(doc);
        BlockNode block = doc.Blocks.Single(b => b.Name == "t");
        long[] notes = NotesOf(rig.Root, block, clock);
        Assert.InRange(notes.Length, 40, 49);
        const double share = 918 / 918.75;   // the frames of a tick at 120 bpm
        for (int i = 0; i < notes.Length; i++) Assert.InRange((clock.QuartersAt(notes[i]) - (i / 2.0 * share)) * clock.FramesPerQuarterAt(notes[i]), -2.5, 2.5);
        Assert.True(clock.BarStart(6) - notes[40] > 300);   // 20 beats of 0.08 % at 90 bpm
        string said = Assert.Single(PreparedOf(rig.Root, block, clock).Warnings, w => w.Contains("AMP7117", StringComparison.Ordinal));
        Assert.Contains("0.08 % ahead", said, StringComparison.Ordinal);
    }

    // web/lib/test/tracker-placements-tempo.test.mjs reads the same cases: the maps, first tempos and lengths of both runtimes are one text
    [Fact]
    public async Task The_plans_of_the_placements_are_those_of_the_browser()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("seven");
        using JsonDocument corpus = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(RepoRoot.Folder, "spec-tests", "tracker-block", "placements-tempo.json")));
        string composition = corpus.RootElement.GetProperty("composition").GetString()!;
        foreach (JsonElement c in corpus.RootElement.GetProperty("cases").EnumerateArray())
        {
            string place = "at " + string.Join(", ", c.GetProperty("parts").EnumerateArray().Select(p => $"{p[0].GetInt32()} for {p[1].GetInt32()}"));
            string lines = string.Concat(c.GetProperty("params").EnumerateObject().Select(p => $"  {p.Name} {p.Value.GetString()}\n"));
            AmpleDocument doc = TrackerRig.Parse($"{composition}\ntracker t {place} {{\n  file trackers/seven.ampletracker\n{lines}}}\nmaster m {{\n  from t.audio -> audio\n}}\n");
            TrackerPrepared prepared = PreparedOf(rig.Root, doc.Blocks.Single(b => b.Name == "t"), BuildEngine.SongClockOf(doc));
            Assert.InRange(prepared.Warnings.Count(w => w.Contains("AMP7117", StringComparison.Ordinal)), 0, 1);
            Assert.Equal(c.GetProperty("plans").EnumerateArray().Select(p => p.GetString()), prepared.Places.Parts.Select((_, i) => prepared.PlanOf(i).Options.Identity));
        }
    }

    [Fact]
    public void The_notes_of_the_first_placement_keep_their_beats_at_another_one()
    {
        SongClock song = BuildEngine.SongClockOf(TrackerRig.Parse(Song("  tempo song\n"))), to = song.From(4);
        TrackerOutsideNote[] notes = [.. Enumerable.Range(0, 12).Select(i => new TrackerOutsideNote(song.FrameOf(1, i * 500_000L), 1, default, Off: false))];
        TrackerOutsideNote[] moved = [.. TrackerTempoMap.Moved([.. notes], song, to)];
        for (int i = 0; i < notes.Length; i++) Assert.InRange(moved[i].Frame - to.FrameOf(1, i * 500_000L), -2, 2);
    }

    [Fact]
    public async Task Varispeed_moves_the_pitch_with_the_tempo_of_the_place()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("seven");
        const string lines = "  tempo song\n  varispeed on\n  end loop\n";
        // from bar 2 on the song is twice as fast
        AmpleDocument later = TrackerRig.Parse(Song(lines, "100  tempo 200 at 2"));
        AmpleDocument kept = TrackerRig.Parse(Song("  tempo song\n  end loop\n", "100  tempo 200 at 2"));
        TrackerPlayOptions moved = PreparedOf(rig.Root, later.Blocks.Single(b => b.Name == "t"), BuildEngine.SongClockOf(later)).Plan.Options;
        TrackerPlayOptions still = PreparedOf(rig.Root, kept.Blocks.Single(b => b.Name == "t"), BuildEngine.SongClockOf(kept)).Plan.Options;
        Assert.True(moved.TempoMapMovesPitch);
        Assert.False(still.TempoMapMovesPitch);
        Assert.NotEqual(still.Identity, moved.Identity);
        TrackerTempoPoint[] map = [.. moved.TempoMap];
        Assert.Equal(1.0, (map[1].Steady - map[0].Steady) / (double)(map[1].Frame - map[0].Frame), 3);
        Assert.Equal(2.0, (map[^1].Steady - map[^2].Steady) / (double)(map[^1].Frame - map[^2].Frame), 3);
    }

    [Theory]
    [InlineData("  tempo song\n  end loop\n  placements restart\n")]
    [InlineData("  tempo song\n  varispeed on\n  end loop\n  placements restart\n")]
    public async Task Every_placement_that_begins_again_follows_the_tempos_at_its_own_place(string lines)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("seven");
        AmpleDocument doc = TrackerRig.Parse(Song(lines, place: "at 1 for 2, 3 for 1, 4 for 2, 7 for 1, 9 for 1"));
        SongClock clock = BuildEngine.SongClockOf(doc);
        TrackerPrepared prepared = PreparedOf(rig.Root, doc.Blocks.Single(b => b.Name == "t"), clock);
        Assert.Equal(5, prepared.Plans.Count);
        Assert.Same(prepared.PlanOf(3), prepared.PlanOf(4));   // both at the last tempo, where nothing changes any more
        Assert.DoesNotContain(prepared.Warnings, w => w.Contains("AMP7113", StringComparison.Ordinal));
        int[] bars = [1, 3, 4, 7, 9];
        for (int part = 0; part < bars.Length; part++)
        {
            long start = clock.BarStart(bars[part]);
            // with varispeed a note goes on in tied pieces of another pitch
            long[] notes =
            [
                .. TrackerNotes.Events(prepared.PlanOf(part), CancellationToken.None).Where(e => e.Channel == 1 && !e.Tied).Select(e => e.Frame + start),
            ];
            Assert.True(notes.Length >= 8);
            for (int i = 0; i < 8; i++)
            {
                double beat = clock.QuartersAt(start) + (i / 2.0);
                Assert.InRange((clock.QuartersAt(notes[i]) - beat) * clock.FramesPerQuarterAt(notes[i]), -2.5, 2.5);
            }
        }

        // a quick start in the third placement begins at a row of its plan, and goes on at the tempos there
        long line = clock.BarStart(4);
        TrackerPrepared near = TrackerNear.Of(prepared, line + 40_000) ?? throw new InvalidOperationException("no quick start");
        IReadOnlyList<TrackerRowTime> all = TrackerTimeline.Rows(prepared.PlanOf(2), CancellationToken.None), later = TrackerTimeline.Rows(near.Plan, CancellationToken.None);
        int from = all.TakeWhile(r => r.Frame <= 40_000).Count() - 1;
        Assert.Equal(line + all[from].Frame, near.Places.Parts[0].Start);
        for (int i = 0; i < 8; i++) Assert.InRange(all[from].Frame + later[i].Frame - all[from + i].Frame, -2, 2);

        // a song of one tempo keeps one plan and the key it had
        TrackerPrepared one = PreparedOf(rig.Root, doc.Blocks.Single(b => b.Name == "t"), null);
        Assert.Empty(one.Plans);
        Assert.Equal(TrackerPlanCache.Key(one.Loaded, one.Plan.Options), one.Key);
    }

    [Theory]
    [InlineData("  tempo song\n  end loop\n", "at 1 for 6")]
    [InlineData("  tempo song\n  end loop\n", "at 3 for 3")]
    [InlineData("  tempo song\n  varispeed on\n  end loop\n", "at 1 for 6")]
    [InlineData("  tempo song\n  varispeed on\n  end loop\n", "at 3 for 3")]
    [InlineData("  tempo song\n  end loop\n  placements restart\n", "at 1 for 2, 4 for 2")]
    [InlineData("  tempo song\n  end loop\n  placements restart\n  varispeed on\n", "at 1 for 1, 3 for 1, 5 for 1")]
    [InlineData("  tempo song\n  ticks openmpt\n  end loop\n", "at 1 for 6")]
    [InlineData("  tempo song\n  ticks openmpt\n  end loop\n  placements restart\n", "at 1 for 1, 3 for 1, 5 for 1")]
    [InlineData("  end loop\n", "at 1 for 6")]
    public async Task What_plays_live_is_the_take_from_the_start_and_after_a_jump(string lines, string place)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("seven");
        string song = Song(lines, place: place);
        AmpleDocument doc = TrackerRig.Parse(song);
        BuildReport report = await rig.BuildAsync(song);
        float[] take = rig.Sound(report);
        Assert.Contains(take, v => v != 0);
        BlockNode block = doc.Blocks.Single(b => b.Name == "t");
        SongClock clock = BuildEngine.SongClockOf(doc, block);
        IStreamingInstrument Twin() => StreamingInstruments.Create(
            block, EngineRig.Spec.Templates["tracker"], null, LiveTempoTwinTests.TimingOf(doc, block), place.Contains(',', StringComparison.Ordinal) ? 5 : block.Parts[0].Length,
            BuildEngine.RenderSeed(doc, block), rig.Root)
            ?? throw new InvalidOperationException("no twin");
        IStreamingInstrument whole = Twin();
        Assert.Equal(take.Length / 2, whole.LengthFrames);
        Same(whole, 0, take.Length / 2);
        ISeekableInstrument jump = Assert.IsAssignableFrom<ISeekableInstrument>(Twin());
        long at = clock.BarStart(2) - 100;
        if (jump.SkipTo(at) || jump.WalkTo(at)) Same(jump, at, at + 40000);
        if (place.Contains(',', StringComparison.Ordinal))
        {
            // into the last placement, and back into the first: every placement has a player that knows where it stands
            at = clock.BarStart(5) + 9000;
            Assert.True(jump.SkipTo(at) || jump.WalkTo(at));
            Same(jump, at, at + 20000);
            Assert.True(jump.SkipTo(5000) || jump.WalkTo(5000));
            Same(jump, 5000, 25000);
        }

        void Same(IStreamingInstrument twin, long from, long to)
        {
            float[] made = new float[1024];
            int[] steps = new int[1024];
            bool floats = twin is IFloatInstrument { GivesFloat: true };
            Assert.True(floats);
            for (long at = from; at < to; at += 512)
            {
                int n = (int)Math.Min(512, to - at);
                ((IFloatInstrument)twin).RenderFloat(made.AsSpan(0, 2 * n), n, 2);
                for (int i = 0; i < 2 * n; i++) Assert.True(made[i] == take[(2 * at) + i], $"frame {at + (i / 2)}: {made[i]} against {take[(2 * at) + i]}");
            }
        }
    }
}
