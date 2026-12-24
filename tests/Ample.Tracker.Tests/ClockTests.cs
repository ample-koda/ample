using System.Numerics;
using Ample.Tracker.Playing;

namespace Ample.Tracker.Tests;

/// <summary>The clock of the ticks against whole numbers of any size: nothing is ever lost, however long a song is.</summary>
public class ClockTests
{
    private const int Rate = 44100;
    private const long Even = 1L << 24;

    /// <summary>The frames of a tick as a fraction. The tempo is in ten-thousandths.</summary>
    private static (BigInteger Up, BigInteger Down) TickOf(TempoMode mode, int tempo, int speed, int rows, long weight, Rational factor)
    {
        (BigInteger up, BigInteger down) = mode switch
        {
            TempoMode.Classic => (new BigInteger(Rate) * 25000, new BigInteger(tempo)),
            TempoMode.Alternative => (new BigInteger(Rate) * 10000, new BigInteger(tempo)),
            _ => (new BigInteger(Rate) * 600000 * weight, new BigInteger(tempo) * speed * rows * Even),
        };
        return (up * factor.Denominator, down * factor.Numerator);
    }

    [Fact]
    [Trait("Matrix", "KP-04")]
    public void A_thousand_changes_of_tempo_lose_less_than_a_frame()
    {
        // the sum of all ticks in 1/2^200 of a frame: what that leaves out is far below one frame
        TickClock clock = new(Rate, TempoMode.Classic, Rational.One);
        BigInteger sum = 0;
        long frames = 0;
        for (int row = 0; row < 1000; row++)
        {
            int tempo = 320000 + (row * 7919 % 2230000);
            (BigInteger up, BigInteger down) = TickOf(TempoMode.Classic, tempo, 3, 4, Even, Rational.One);
            for (int tick = 0; tick < 3; tick++)
            {
                Assert.InRange(frames - (long)(sum >> 200), -1, 1);
                frames += clock.Next(tempo, 3, 4, Even);
                sum += (up << 200) / down;
            }
        }
    }

    public static TheoryData<TempoMode, int, int> LongRuns
    {
        get
        {
            TheoryData<TempoMode, int, int> all = [];
            foreach (TempoMode mode in new[] { TempoMode.Classic, TempoMode.Alternative, TempoMode.Modern })
            {
                all.Add(mode, 1, 1);
                all.Add(mode, 125001, 125000);
                all.Add(mode, int.MaxValue, int.MaxValue - 2);
            }

            return all;
        }
    }

    [Theory]
    [MemberData(nameof(LongRuns))]
    [Trait("Matrix", "KP-21 KP-22")]
    public void After_45_minutes_every_tick_still_starts_at_its_exact_frame(TempoMode mode, int up, int down)
    {
        const int Tempo = 1337000, Speed = 5;
        Rational factor = new(up, down);
        TickClock clock = new(Rate, mode, factor);

        // a long row and a short one in the modern mode; the other modes know no swing
        long[] weights = mode == TempoMode.Modern ? [Even * 3 / 2, Even / 2] : [Even, Even];
        (BigInteger even, BigInteger below) = TickOf(mode, Tempo, Speed, 4, Even, factor);
        BigInteger sum = 0;
        long frames = 0;
        for (int tick = 0; frames < 45L * 60 * Rate; tick++)
        {
            long weight = weights[tick / Speed % 2];
            Assert.Equal((long)(sum / below), frames);
            frames += clock.Next(Tempo, Speed, 4, weight);
            sum += weight == Even ? even : even * weight / Even;
        }
    }

    [Theory]
    [InlineData("classic", 133.7)]
    [InlineData("alternative", 133.7)]
    [InlineData("modern", 133.7)]
    [Trait("Matrix", "KP-21")]
    [Trait("Speed", "Slow")]
    public void A_song_of_45_minutes_has_every_row_at_its_exact_frame(string words, double tempo)
    {
        TempoMode mode = words == "modern" ? TempoMode.Modern : words == "alternative" ? TempoMode.Alternative : TempoMode.Classic;
        string swing = mode == TempoMode.Modern ? "swing 25165824,8388608\n" : "";
        TrackerModule module = CaseFiles.Module(FormattableString.Invariant(
            $"tracker 1\nformat mptm\ntempo {tempo}\ntempo-mode {words}\n{swing}channel 1 pan 128\nsample 1 empty\n")
            + FormattableString.Invariant($"pattern 0 rows 64 {{\n  10 1 ... .. ... SE2\n}}\nsequence 1 {{ 0 }} speed 5\n"), words);
        TrackerPlan once = Songs.Plan(module, new TrackerPlayOptions { Tail = TrackerTail.Cut });
        int repeats = (int)(45L * 60 * Rate / once.LengthFrames);
        TrackerPlan plan = Songs.Plan(module, new TrackerPlayOptions { Tail = TrackerTail.Cut, Repeats = repeats });
        IReadOnlyList<TrackerRowTime> rows = TrackerTimeline.Rows(plan, CancellationToken.None);
        Assert.Equal(64 * (repeats + 1), rows.Count);
        (BigInteger even, BigInteger below) = TickOf(mode, (int)Math.Round(tempo * 10000), 5, 4, Even, Rational.One);
        BigInteger sum = 0;
        foreach (TrackerRowTime row in rows)
        {
            Assert.Equal((long)(sum / below), row.Frame);
            long weight = mode != TempoMode.Modern ? Even : row.Row % 2 == 0 ? Even * 3 / 2 : Even / 2;
            sum += even * weight / Even * (row.Row == 10 ? 15 : 5);
        }

        Assert.Equal((long)(sum / below), plan.LengthFrames);
    }

    // twenty times a pattern of 64 rows; the lengths are the sums of the ticks that libopenmpt 0.8.10 plays at 44,100 Hz
    private static TrackerModule Twenty(string format, string head, int speed, string rows) => CaseFiles.Module(
        $"tracker 1\nformat {format}\n{head}\nchannel 1{(format == "mod" ? "\nchannel 2\nchannel 3\nchannel 4" : " pan 128")}\n"
        + "sample 1 file \"s/loop.wav\" rate 8363 volume 64 loop 0..64\n" + (format == "mptm" ? "instrument 1 \"\" {\n  map C-0..B-9 = 1\n}\n" : string.Empty)
        + $"pattern 0 rows 64 {{\n  0 1 C-5 01\n{rows}}}\nsequence 1 {{ {string.Join(' ', Enumerable.Repeat("0", 20))} }} speed {speed}\n", head);

    private const string Swung = "tempo 133.7\ntempo-mode modern\nswing 20000000,13554432";
    private const string Moves = "  8 1 ... .. ... T96\n  30 1 ... .. ... T8B\n  40 1 ... .. ... A07\n";

    [Theory]
    [Trait("Matrix", "KP-23")]
    [InlineData("mod", "tempo 137", 6, "", 6_174_720, 6_180_437)]
    [InlineData("mptm", "tempo 137\ntempo-mode classic", 6, "", 6_174_720, 6_180_437)]
    [InlineData("mptm", "tempo 137\ntempo-mode alternative", 6, "", 2_465_280, 2_472_175)]
    [InlineData("mptm", "tempo 137\ntempo-mode modern", 6, "", 6_180_437, 6_180_437)]
    [InlineData("mptm", Swung, 5, Moves, 5_939_463, 5_939_463)]
    public void With_the_ticks_of_OpenMPT_a_song_is_as_long_as_there(string format, string head, int speed, string rows, long openMpt, long exact)
    {
        TrackerModule module = Twenty(format, head, speed, rows);
        TrackerPlayOptions options = new() { Tail = TrackerTail.Cut, Ticks = TrackerTicks.OpenMpt };
        TrackerPlan plan = Songs.Plan(module, options);
        Assert.Equal((openMpt, openMpt), (plan.SongFrames, plan.LengthFrames));
        Assert.Equal(exact, Songs.Plan(module, options with { Ticks = TrackerTicks.Exact }).LengthFrames);
    }

    [Theory]
    [Trait("Matrix", "KP-23")]
    [InlineData("mod", "tempo 137", 6, "")]
    [InlineData("mptm", Swung, 5, Moves)]
    public void With_the_ticks_of_OpenMPT_a_seek_a_state_and_small_blocks_change_nothing(string format, string head, int speed, string rows)
    {
        TrackerPlan plan = Songs.Plan(Twenty(format, head, speed, rows), new TrackerPlayOptions { Tail = TrackerTail.Cut, Ticks = TrackerTicks.OpenMpt, MaxFrames = 400_000 });
        float[] whole = Songs.Whole(plan);
        Songs.Same(whole, Songs.Whole(plan, 77), "blocks of 77");
        foreach (int at in new[] { 1, 805, 99_999, 310_000 })
        {
            TrackerPlayer first = new(plan), second = new(plan), third = new(plan);
            Songs.Next(first, at);
            second.RestoreState(first.SaveState());
            third.Advance(at, CancellationToken.None);
            Assert.Equal(first.SaveState(), third.SaveState());
            foreach (TrackerPlayer player in new[] { second, third }) Songs.Same(whole.AsSpan(at * 2, 60_000), Songs.Next(player, 30_000), $"from frame {at}");
        }

        // every row starts where the ticks before it end
        IReadOnlyList<TrackerRowTime> times = TrackerTimeline.Rows(plan, CancellationToken.None);
        Assert.All(times, r => Assert.Contains((int)r.Frame, plan.Ticks));
    }

    [Fact]
    [Trait("Matrix", "KP-23")]
    public void The_choice_of_the_ticks_is_in_the_identity_only_when_it_is_made()
    {
        TrackerPlayOptions plain = new(), chosen = plain with { Ticks = TrackerTicks.OpenMpt };
        Assert.DoesNotContain("ticks", plain.Identity, StringComparison.Ordinal);
        Assert.Contains("; ticks 1; ", chosen.Identity, StringComparison.Ordinal);
        TrackerModule song = Songs.Module("mod");
        Assert.Equal(0, TrackerPlan.SameUntil(Songs.Plan(song, plain), Songs.Plan(song, chosen)));
        Assert.Throws<ArgumentException>(() => Songs.Plan(song, plain with { Ticks = (TrackerTicks)2 }));
    }
}
