using System.Collections.Immutable;
using Ample.Core.Abstractions;
using Ample.Testing;
using Ample.Tracker.Playing;

namespace Ample.Tracker.Tests;

/// <summary>What must be true of every song, whatever it plays: the five full songs of songs.json have everything of their format at
/// once.</summary>
public class PropertyTests
{
    public static TheoryData<string> Names => [.. Songs.Names];

    /// <summary>The songs without a plugin: there the parts add up to the whole.</summary>
    public static TheoryData<string> Plain => ["mod", "s3m", "xm"];

    [Theory]
    [MemberData(nameof(Names))]
    [Trait("Matrix", "KQ-01")]
    [Trait("Speed", "Slow")]
    public void The_size_of_the_blocks_changes_nothing(string name)
    {
        TrackerPlan plan = Songs.Plan(name, Songs.Options(22050));
        float[] whole = Songs.Whole(plan);
        Assert.Contains(whole, x => x != 0);
        foreach (int block in new[] { 1, 7, 480, 4096 }) Songs.Same(whole, Songs.Whole(plan, block), $"{name} in blocks of {block}");
    }

    [Theory]
    [MemberData(nameof(Names))]
    [Trait("Matrix", "KQ-02")]
    [Trait("Speed", "Slow")]
    public void A_saved_state_goes_on_as_if_nothing_happened(string name)
    {
        TrackerPlan plan = Songs.Plan(name, Songs.Options(22050));
        float[] whole = Songs.Whole(plan);
        TrackerPlayer first = new(plan);
        for (int i = 0; i < 20; i++)
        {
            // odd places, so inside a tick and inside a ramp as well
            long at = plan.LengthFrames * i / 20 + (i * 37);
            Songs.Next(first, at - first.Position, 333);
            long[] state = first.SaveState();
            Assert.Equal(first.StateWords, state.Length);
            Assert.Equal(at, state[6]);
            TrackerPlayer second = new(plan);
            second.RestoreState(state);
            Assert.Equal(at, second.Position);
            Assert.Equal(first.Now, second.Now);
            long rest = i % 5 == 4 ? plan.LengthFrames - at : Math.Min(22050, plan.LengthFrames - at);
            Songs.Same(whole.AsSpan((int)at * 2, (int)rest * 2), Songs.Next(second, rest), $"{name} from frame {at}");
            Assert.Equal(state, first.SaveState());
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    [Trait("Matrix", "KQ-03")]
    [Trait("Speed", "Slow")]
    public void Lanes_change_nothing_in_the_mix(string name)
    {
        TrackerPlayOptions options = Songs.Options(22050);
        float[] whole = Songs.Whole(Songs.Plan(name, options));
        TrackerPlan plan = Songs.Plan(name, options with { LaneOfChannel = [1, 2, 3, 4, 5, 6, 7, 8] });
        float[][] all = Songs.WithLanes(new TrackerPlayer(plan), plan.LengthFrames);
        Songs.Same(whole, all[0], name);
        Assert.Contains(all[1], x => x != 0);
    }

    [Theory]
    [MemberData(nameof(Plain))]
    [Trait("Matrix", "KQ-03")]
    [Trait("Speed", "Slow")]
    public void The_lanes_of_all_channels_add_up_to_the_mix(string name)
    {
        TrackerPlan plan = Songs.Plan(name, Songs.Options(22050) with { LaneOfChannel = [1, 2, 3, 4, 5, 6, 7, 8] });
        float[][] all = Songs.WithLanes(new TrackerPlayer(plan), plan.LengthFrames);
        float[] sum = new float[all[0].Length];
        for (int i = 0; i < sum.Length; i++) sum[i] = (float)all.Skip(1).Sum(lane => (double)lane[i]);
        Songs.Near(all[0], sum, 1e-6, name);
    }

    [Theory]
    [MemberData(nameof(Plain))]
    [Trait("Matrix", "KQ-04")]
    [Trait("Speed", "Slow")]
    public void A_channel_that_is_muted_glides_to_silence_in_10_ms(string name)
    {
        TrackerPlan plan = Songs.Plan(name);
        const int At = 40001;
        long rest = plan.LengthFrames - At;
        TrackerPlayer late = new(plan), early = new(plan), never = new(plan);
        early.SetMute(2, true);
        Songs.Next(late, At);
        Songs.Next(early, At);
        Songs.Next(never, At);
        late.SetMute(2, true);
        float[] a = Songs.Next(late, rest), b = Songs.Next(early, rest), c = Songs.Next(never, rest);
        Songs.Same(b.AsSpan(441 * 2), a.AsSpan(441 * 2), name);
        Assert.False(a.AsSpan().SequenceEqual(c));

        // and back: after the glide it is as if nothing happened
        TrackerPlayer back = new(plan);
        back.SetMute(2, true);
        Songs.Next(back, At);
        back.SetMute(2, false);
        // a note that ends inside the glide leaves its last sample to fade, and that sample was softer
        Songs.Near(c.AsSpan(441 * 2), Songs.Next(back, rest).AsSpan(441 * 2), 1e-7, name);
    }

    [Theory]
    [MemberData(nameof(Names))]
    [Trait("Matrix", "KQ-05")]
    [Trait("Speed", "Slow")]
    public void Going_ahead_without_sound_ends_in_the_same_place(string name)
    {
        TrackerPlan plan = Songs.Plan(name, Songs.Options(22050));
        float[] whole = Songs.Whole(plan);
        foreach (long at in new[] { 1, 33333, plan.LengthFrames - 9000 })
        {
            TrackerPlayer player = new(plan);
            player.Advance(at, CancellationToken.None);
            Assert.Equal(at, player.Position);
            Songs.Same(whole.AsSpan((int)at * 2), Songs.Next(player, plan.LengthFrames - at), $"{name} from frame {at}");
        }

        Assert.Throws<OperationCanceledException>(() => new TrackerPlayer(plan).Advance(1000, new CancellationToken(true)));
    }

    [Theory]
    [MemberData(nameof(Names))]
    [Trait("Matrix", "KQ-08")]
    [Trait("Speed", "Slow")]
    public void A_state_of_another_song_or_a_broken_one_is_refused_and_the_player_goes_on(string name)
    {
        TrackerPlan plan = Songs.Plan(name, Songs.Options(22050));
        TrackerPlayer player = new(plan), other = new(Songs.Plan(name, Songs.Options(24000)));
        Songs.Next(player, 30000);
        long[] state = player.SaveState();
        Refuses(player, other.SaveState());
        Refuses(player, []);
        Refuses(player, state[..1]);
        Refuses(player, state[..(state.Length / 2)]);
        Refuses(player, [.. state, 0]);
        for (int i = 0; i < state.Length; i += Math.Max(1, state.Length / 200))
        {
            long[] wrong = [.. state];
            wrong[i]++;
            Refuses(player, wrong);
        }

        Songs.Same(Songs.Whole(plan).AsSpan(60000, 20000), Songs.Next(player, 10000), name);
    }

    [Fact]
    [Trait("Matrix", "KQ-08")]
    [Trait("Speed", "Slow")]
    public void A_state_with_any_wrong_word_and_a_right_sum_never_leads_outside_the_song()
    {
        TrackerLimits few = TrackerLimits.Default with { MaxVoices = 12 };
        foreach (string name in new[] { "mod", "it" })
        {
            TrackerPlan plan = TrackerPlayer.Prepare(Songs.Module(name), Songs.Options(8000), few, CancellationToken.None);
            TrackerPlayer player = new(plan);
            Songs.Next(player, 12345);
            long[] state = player.SaveState();
            long[] values = [-1, 0, 1L << 40, int.MaxValue, int.MinValue];
            float[] block = new float[256];
            int step = Math.Max(1, state.Length / 6000) | 1;
            for (int i = 0; i < state.Length - 1; i += step)
            {
                long[] wrong = [.. state];
                wrong[i] = i % 6 == 5 ? state[i] + 1 : values[i % 6];
                wrong[^1] = Bits.Sum(wrong, wrong.Length - 1);
                TrackerPlayer next = new(plan);
                try
                {
                    next.RestoreState(wrong);
                }
                catch (AmpleException e) when (e.DiagnosticCode == "AMP5801")
                {
                    continue;
                }

                Exception? wild = Record.Exception(() => next.Render(block, 128));
                Assert.True(wild is null, $"{name}, word {i} as {wrong[i]}, was {state[i]}: {wild}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    [Trait("Matrix", "KQ-09")]
    [Trait("Speed", "Slow")]
    public void Two_versions_of_a_song_are_the_same_until_the_frame_that_is_told(string name)
    {
        TrackerModule module = Songs.Module(name);
        TrackerPlayOptions options = Songs.Options(11025);
        TrackerPlan before = Songs.Plan(module, options);
        float[] whole = Songs.Whole(before);
        int random = 77, later = 0;
        List<TrackerModule> versions = [];
        for (int n = 0; n < 200; n++)
        {
            // another note, instrument, effect or parameter somewhere
            int p = Next(module.Patterns.Length), at = Next(module.Patterns[p].Cells.Length), what = Next(4), value = Next(60);
            TrackerCell cell = module.Patterns[p].Cells[at];
            cell = what switch
            {
                0 => cell with { Note = (byte)(37 + (value % 36)) },
                1 => cell with { Instrument = (byte)(1 + (value % 5)) },
                2 => cell with { Effect = TrackerEffect.None, Param = 0 },
                _ => cell with { Param = (byte)(cell.Param ^ (1 + value)) },
            };
            TrackerPattern pattern = module.Patterns[p] with { Cells = module.Patterns[p].Cells.SetItem(at, cell) };
            versions.Add(module with { Patterns = module.Patterns.SetItem(p, pattern) });
        }

        // side by side: every version is played from its start, which is the slowest work of this project
        Parallel.For(0, versions.Count, n =>
        {
            TrackerPlan after = Songs.Plan(versions[n], options);
            long same = Math.Min(TrackerPlan.SameUntil(before, after), Math.Min(before.LengthFrames, after.LengthFrames));
            TrackerPlayer fresh = new(after);
            Songs.Same(whole.AsSpan(0, (int)same * 2), Songs.Next(fresh, same), $"{name}, change {n}, the same until {same}");
            if (same == 0) return;
            Interlocked.Increment(ref later);

            // the state of the old version goes on in the new one
            TrackerPlayer old = new(before);
            old.Advance(old.RestorePoint(same), CancellationToken.None);
            TrackerPlayer next = new(after);
            next.AdoptState(old.SaveState(), before);
            next.Advance(same - next.Position, CancellationToken.None);
            long rest = Math.Min(4000, after.LengthFrames - same);
            Songs.Same(Songs.Next(fresh, rest), Songs.Next(next, rest), $"{name}, change {n}, adopted");
        });

        Assert.InRange(later, 100, 200);

        int Next(int count)
        {
            random = (int)(random * 48271L % 2147483647);
            return random / 7 % count;
        }
    }

    [Fact]
    [Trait("Matrix", "KQ-09")]
    public void A_state_after_the_change_is_not_adopted()
    {
        TrackerModule module = Songs.Module("it");
        TrackerPattern last = module.Patterns[2];
        TrackerPlan before = Songs.Plan(module, Songs.Options());

        // the song enters pattern 2 at row 4: a cell of row 8 is played
        TrackerPattern changed = last with { Cells = last.Cells.SetItem(8 * last.Channels, new TrackerCell(61, 1, 0, 0, 0, 0)) };
        TrackerPlan after = Songs.Plan(module with { Patterns = module.Patterns.SetItem(2, changed) }, Songs.Options());
        long same = TrackerPlan.SameUntil(before, after);
        Assert.InRange(same, 1, before.SongFrames - 1);
        TrackerPlayer old = new(before);
        old.Advance(same + 1, CancellationToken.None);
        long[] state = old.SaveState();
        Assert.Equal("AMP5802", Assert.Throws<AmpleException>(() => new TrackerPlayer(after).AdoptState(state, before)).DiagnosticCode);
        Assert.Equal(long.MaxValue, TrackerPlan.SameUntil(before, before));
        Assert.Equal(0, TrackerPlan.SameUntil(before, Songs.Plan(module, Songs.Options() with { Seed = 5 })));
    }

    [Fact]
    [Trait("Matrix", "KQ-10")]
    public void Notes_from_outside_at_the_start_of_a_row_sound_as_notes_in_a_pattern()
    {
        const string Head = "tracker 1\nformat it\nflags instruments\nchannel 1 pan 128\nsample 1 file \"s/loop.wav\" rate 8363 volume 64 loop 0..64\n"
            + "instrument 1 \"\" {\n  map C-0..B-9 = 1\n  volume-envelope on { 0:64 8:30 40:50 }\n  filter cutoff 90 resonance 40\n  nna fade\n  fadeout 700\n}\n";
        TrackerPlayOptions options = Songs.Options();
        TrackerPlan written = Songs.Plan(CaseFiles.Module(
            Head + "pattern 0 rows 16 {\n  0 1 C-5 01\n  4 1 E-5 01 v40 H48\n  8 1 G-4 01\n}\nsequence 1 { 0 } speed 6\n", "written"), options);
        ImmutableArray<TrackerOutsideNote> notes =
        [
            new(0, 1, new TrackerCell(61, 1, 0, 0, 0, 0), false),
            new(4 * 5292, 1, new TrackerCell(65, 1, VolumeCommand.Volume, 40, TrackerEffect.Vibrato, 0x48), false),
            new(8 * 5292, 1, new TrackerCell(56, 1, 0, 0, 0, 0), false),
        ];
        TrackerPlan given = Songs.Plan(CaseFiles.Module(Head + "pattern 0 rows 16 {\n}\nsequence 1 { 0 } speed 6\n", "given"), options with { PlayPatterns = false, Notes = notes });
        long frames = 16 * 5292;
        Assert.True(given.LengthFrames >= frames);
        Songs.Same(Songs.Whole(written).AsSpan(0, (int)frames * 2), Songs.Next(new TrackerPlayer(given), frames), "notes from outside");
    }

    [Theory]
    [InlineData("s3m")]
    [InlineData("xm")]
    [Trait("Matrix", "KQ-11")]
    [Trait("Speed", "Slow")]
    public void A_song_without_an_instrument_is_the_song_minus_its_lane(string name)
    {
        // without glides and with them: a silent voice lives as in the whole song, so what comes after it does too
        foreach (TrackerRamping ramping in new[] { TrackerRamping.Off, TrackerRamping.Song }) LeavesNothingBehind(name, ramping);
    }

    private static void LeavesNothingBehind(string name, TrackerRamping ramping)
    {
        TrackerPlayOptions options = Songs.Options(22050) with { Ramping = ramping, Interpolation = TrackerInterpolation.Linear };
        TrackerPlan full = Songs.Plan(name, options with { LaneOfInstrument = [1] }), without = Songs.Plan(name, options with { SilentInstruments = [1] });
        Assert.Equal(full.SongFrames, without.SongFrames);
        float[][] all = Songs.WithLanes(new TrackerPlayer(full), full.SongFrames);
        Assert.Contains(all[1], x => x != 0);
        float[] rest = new float[all[0].Length];
        for (int i = 0; i < rest.Length; i++) rest[i] = all[0][i] - all[1][i];
        Songs.Near(rest, Songs.Next(new TrackerPlayer(without), without.SongFrames), 1e-6, name);
    }

    // the voice of row 0 is over after 64 frames and the plugin has another one; both die out over about 3000 frames
    private const string Dying = "tracker 1\nformat it\nchannel 1 pan 60\nchannel 2 pan 200 plugin 1\nsample 1 file \"s/ramp.wav\" rate 44100 volume 64\n"
        + "plugin 1 \"even\" {\n  id 44584D4F 120CED89\n  gain 20\n}\npattern 0 rows 4 {\n  0 1 C-5 01 | 2 C-6 01\n}\nsequence 1 { 0 } speed 6\n";

    [Fact]
    [Trait("Matrix", "KQ-01")]
    public void What_a_sample_leaves_behind_does_not_hang_on_the_size_of_the_blocks()
    {
        TrackerPlan plan = Songs.Plan(CaseFiles.Module(Dying, "dying"), new TrackerPlayOptions { Tail = TrackerTail.Cut });
        float[] whole = Songs.Whole(plan);
        Assert.True(whole[1000 * 2] != 0 && whole[1000 * 2 + 1] != 0 && whole.Skip(6000 * 2).All(x => x == 0));
        foreach (int block in new[] { 1, 7, 63, 64, 65, 480 }) Songs.Same(whole, Songs.Whole(plan, block), $"blocks of {block}");
    }

    [Fact]
    [Trait("Matrix", "KQ-02")]
    public void What_a_sample_leaves_behind_is_in_a_saved_state_and_there_after_a_seek()
    {
        TrackerPlan plan = Songs.Plan(CaseFiles.Module(Dying, "dying"), new TrackerPlayOptions { Tail = TrackerTail.Cut });
        float[] whole = Songs.Whole(plan);
        foreach (int at in new[] { 31, 32, 63, 64, 65, 881, 882, 1500 })
        {
            TrackerPlayer first = new(plan), second = new(plan), third = new(plan);
            Songs.Next(first, at);
            second.RestoreState(first.SaveState());
            third.Advance(at, CancellationToken.None);
            Assert.Equal(first.SaveState(), third.SaveState());
            foreach (TrackerPlayer player in new[] { second, third }) Songs.Same(whole.AsSpan(at * 2, 4000).ToArray(), Songs.Next(player, 2000), $"from frame {at}");
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    [Trait("Matrix", "KQ-12")]
    [Trait("Speed", "Slow")]
    public void Two_players_on_two_threads_do_not_touch_each_other(string name)
    {
        TrackerPlan plan = Songs.Plan(name, Songs.Options(22050));
        float[] whole = Songs.Whole(plan);
        float[][] made = new float[4][];
        using Barrier together = new(made.Length);
        Thread[] threads = [.. Enumerable.Range(0, made.Length).Select(i => new Thread(() =>
        {
            together.SignalAndWait();
            made[i] = Songs.Whole(plan, 256 + i);
        }))];
        foreach (Thread thread in threads) thread.Start();
        foreach (Thread thread in threads) thread.Join();
        foreach (float[] sound in made) Songs.Same(whole, sound, name);
    }

    private static void Refuses(TrackerPlayer player, long[] state) =>
        Assert.Equal("AMP5801", Assert.Throws<AmpleException>(() => player.RestoreState(state)).DiagnosticCode);
}

/// <summary>Alone, and counted by <see cref="AudioThreadBytes"/>: a collection that runs in the background adds up to 8 KB to the counter of a thread that
/// does nothing, also when no other test runs beside this one.</summary>
[Collection(nameof(TrackerSpeed))]
public class MemoryTests
{
    [Theory]
    [MemberData(nameof(PropertyTests.Names), MemberType = typeof(PropertyTests))]
    [Trait("Matrix", "KQ-07")]
    [Trait("Speed", "Slow")]
    public void Making_sound_takes_no_memory(string name)
    {
        TrackerPlan plan = Songs.Plan(name);
        float[] block = new float[1024];
        float[] peaks = new float[8];
        long[] counted = new long[(plan.LengthFrames / 512) + 1];
        Assert.Null(AudioThreadBytes.Measure(() =>
        {
            TrackerPlayer player = new(plan);
            Play(player);
            return () => Whole(player);
        }));

        void Play(TrackerPlayer player)
        {
            player.Render(block, 512);
            player.ChannelPeaks(peaks);
        }

        AudioThreadBytes.Pass Whole(TrackerPlayer player)
        {
            for (int k = 1; k * 512L < plan.LengthFrames; k++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                Play(player);
                counted[k] = GC.GetAllocatedBytesForCurrentThread() - before;
            }

            return new([.. counted.Select((bytes, k) => (k * 512L, bytes)).Where(b => b.bytes != 0)], name);
        }
    }
}
