using System.Text.Json;
using Ample.Tracker.Foundations;

namespace Ample.Tracker.Tests;

/// <summary>Tempo map, scales, loops and voice choices against answers that tools/tracker-oracle/foundations.py worked out apart.</summary>
public class FoundationsTests
{
    private static readonly JsonElement Data = Corpus.Json("foundations.json");

    private static TempoMeterMap MapOf(JsonElement m) => TempoMeterMap.Create(
        [.. m.List("tempos").Select(t => new TempoEntry(t.Int("bar"), new Rational(t.GetProperty("beat")[0].GetInt32(),
            t.GetProperty("beat")[1].GetInt32()), t.Int("tempo"), t.Int("ramp")))],
        [.. m.List("meters").Select(x => new MeterEntry(x[0].GetInt32(), x[1].GetInt32(), x[2].GetInt32()))],
        m.Int("rate"));

    [Fact]
    [Trait("Matrix", "KG-01")]
    public void Bars_and_places_start_at_the_frames_of_exact_fractions()
    {
        foreach (JsonElement m in Data.List("maps"))
        {
            TempoMeterMap map = MapOf(m);
            int bar = 0;
            foreach (JsonElement at in m.List("bars")) Assert.Equal(at.GetInt64(), map.BarStart(++bar));
            foreach (JsonElement p in m.List("places")) Assert.Equal(p[2].GetInt64(), map.FrameOf(p[0].GetInt32(), p[1].GetInt64()));
        }
    }

    // security finding 203: halving and doubling never ended for these
    [Fact]
    [Trait("Matrix", "KG-01")]
    public void The_logarithm_ends_for_every_number()
    {
        Assert.Equal(double.NegativeInfinity, Logs.Log2(0));
        Assert.Equal(double.PositiveInfinity, Logs.Log2(double.PositiveInfinity));
        Assert.All([-1, double.NegativeInfinity, double.NaN], value => Assert.Equal(double.NaN, Logs.Log2(value)));
        Assert.Equal(-1074, Logs.Log2(double.Epsilon));
        Assert.Equal(1024, Logs.Log2(double.MaxValue), 9);
        Assert.Equal(3, Logs.Log2(8));
    }

    [Fact]
    [Trait("Matrix", "KG-02")]
    public void A_place_of_a_frame_gives_the_frame_back()
    {
        foreach (JsonElement m in Data.List("maps"))
        {
            TempoMeterMap map = MapOf(m);
            uint random = 1;
            long before = -1;
            for (int i = 0; i < 10000; i++)
            {
                random = unchecked(random * 1664525 + 1013904223);
                long frame = i * 700L + random % 700;
                BarPlace p = map.Place(frame);
                Assert.Equal(frame, map.FrameOf(p.Bar, p.Microbeats));
                Assert.True(frame > before);
                before = frame;
            }
        }
    }

    [Fact]
    [Trait("Matrix", "KG-01")]
    public void A_tempo_map_tells_the_tempo_inside_a_ramp()
    {
        TempoMeterMap map = MapOf(Data.GetProperty("maps")[1]);
        Assert.False(map.IsConstant);
        Assert.Equal(125, map.TempoAt(0));
        Assert.Equal(140, map.TempoAt(map.BarStart(17)));
        // a bar starts on a whole frame, up to half a frame beside the end of the ramp, which falls by 0.00014 a frame
        Assert.InRange(map.TempoAt(map.BarStart(29)), 89.9998, 90.0002);
        long half = (map.BarStart(25) + map.BarStart(29)) / 2;
        Assert.InRange(map.TempoAt(half), 114.999, 115.001);
        Assert.Equal(3.5, MapOf(Data.GetProperty("maps")[2]).BeatsInBar(8));
    }

    [Fact]
    [Trait("Matrix", "KG-01")]
    public void A_map_that_does_not_begin_at_bar_1_or_goes_back_is_refused()
    {
        MeterEntry[] four = [new(1, 4, 4)];
        Assert.Throws<ArgumentException>(() => TempoMeterMap.Create([new(2, Rational.One, 1250000)], four, 48000));
        Assert.Throws<ArgumentException>(() => TempoMeterMap.Create([new(1, Rational.One, 1250000), new(9, Rational.One, 1000000, 4),
            new(10, Rational.One, 1300000)], four, 48000));
        Assert.Throws<ArgumentException>(() => TempoMeterMap.Create([new(1, Rational.One, 1250000)], [new(1, 4, 3)], 48000));
    }

    [Fact]
    [Trait("Matrix", "KG-03")]
    public void Scales_have_the_right_ratios_and_a_wrong_line_is_named()
    {
        JsonElement tunings = Data.GetProperty("tunings");
        foreach (JsonElement t in tunings.List("equal"))
        {
            TuningTable table = TuningTable.Equal(t.Int("steps"), t.Int("ratio"));
            foreach (JsonElement v in t.List("values"))
            {
                double right = v[1].GetDouble();
                Assert.InRange(table.Ratio(v[0].GetInt32()) / right, 1 - 1e-14, 1 + 1e-14);
            }
        }

        JsonElement good = tunings.GetProperty("good");
        Assert.True(TuningTable.TryParseScala(good.Str("text"), out TuningTable? read, out string error, out _), error);
        Assert.Equal(good.Str("name"), read!.Name);
        Assert.Equal(7, read.Steps);
        int step = 0;
        foreach (JsonElement r in good.List("ratios")) Assert.InRange(read.Ratio(step++) / r.GetDouble(), 1 - 1e-14, 1 + 1e-14);
        Assert.True(TuningTable.TryParseScala(read.ToScala(), out TuningTable? again, out _, out _));
        for (int i = 0; i < 7; i++) Assert.InRange(again!.Cents(i) - read.Cents(i), -1e-6, 1e-6);
        foreach (JsonElement bad in tunings.List("bad"))
        {
            Assert.False(TuningTable.TryParseScala(bad.Str("text"), out TuningTable? none, out string why, out int line));
            Assert.Null(none);
            Assert.NotEmpty(why);
            Assert.Equal(bad.Int("line"), line);
        }
    }

    [Fact]
    [Trait("Matrix", "KG-04")]
    public void A_cursor_walks_as_a_pointer_does_and_many_steps_are_one()
    {
        foreach (JsonElement c in Data.List("cursors"))
        {
            JsonElement s = c.GetProperty("spec");
            LoopSpec spec = new(s[0].GetInt32(), s[1].GetInt32(), s[2].GetInt32(), s[3].GetBoolean(), s[4].GetInt32(), s[5].GetInt32(), s[6].GetBoolean());
            int release = c.Int("release"), whole = c.Int("whole"), n = 0;
            uint fraction = c.GetProperty("fraction").GetUInt32();
            DualLoopCursor cursor = default, far = default;
            cursor.Start(spec, c.Int("start"));
            far.Start(spec, c.Int("start"));
            long waiting = 0;
            foreach (JsonElement seen in c.List("seen"))
            {
                if (n == release)
                {
                    far.Advance(whole, fraction, waiting);
                    waiting = 0;
                    cursor.Release();
                    far.Release();
                }

                Assert.Equal((c.Str("name"), n, seen[0].GetInt32(), seen[1].GetInt32() == 1), (c.Str("name"), n, cursor.Position, cursor.Backward));
                if (n % 7 == 0)
                {
                    far.Advance(whole, fraction, waiting);
                    waiting = 0;
                    Assert.Equal((cursor.Position, cursor.Fraction, cursor.Backward), (far.Position, far.Fraction, far.Backward));
                }

                cursor.Advance(whole, fraction, 1);
                waiting++;
                n++;
            }
        }
    }

    [Fact]
    [Trait("Matrix", "KG-04")]
    public void The_neighbours_of_a_place_in_a_loop_are_the_frames_that_are_heard_next_to_it()
    {
        DualLoopCursor cursor = default;
        cursor.Start(new LoopSpec(30, 10, 20), 19);
        Assert.Equal([18, 10, 11, 0], [cursor.Neighbour(-1), cursor.Neighbour(1), cursor.Neighbour(2), cursor.Neighbour(-19)]);
        cursor.Start(new LoopSpec(30, 10, 20, true), 19);
        Assert.Equal([19, 18], [cursor.Neighbour(1), cursor.Neighbour(2)]);
        cursor.Start(new LoopSpec(30), 29);
        Assert.Equal([28, -1], [cursor.Neighbour(-1), cursor.Neighbour(1)]);
    }

    [Fact]
    [Trait("Matrix", "KG-04")]
    public void The_voice_that_goes_first_is_the_quietest_and_then_the_oldest()
    {
        VoiceView loud = new(true, false, false, 60, 60, 1, 1, 0, 5), soft = loud with { Level = 9 }, old = soft with { Age = 50 };
        Assert.Equal(2, VoiceLifecycle.Steal([loud, soft, old]));
        Assert.Equal(1, VoiceLifecycle.Steal([loud, loud with { Sounds = false }, old]));
        Assert.Equal(0, VoiceLifecycle.Steal([loud with { Level = 0, Fading = true }, loud with { Level = 0 }]));
        Assert.Equal(-1, VoiceLifecycle.Steal([]));
        Assert.Equal(VoiceFate.Stay, VoiceLifecycle.OnNewNote(NewNoteAction.Continue));
        Assert.Equal(VoiceFate.Fade, VoiceLifecycle.OnDuplicate(loud, 60, 9, 1, DuplicateCheck.Note, DuplicateAction.Fade));
        Assert.Equal(VoiceFate.Stay, VoiceLifecycle.OnDuplicate(loud, 61, 9, 1, DuplicateCheck.Note, DuplicateAction.Fade));
    }

    [Fact]
    public void Numbers_are_written_as_short_as_they_can_be_and_read_back()
    {
        foreach (JsonElement f in Data.List("floats"))
        {
            float value = (float)f.GetProperty("value").GetDouble();
            string text = Num.Shortest32(value);
            Assert.DoesNotContain('E', text);
            Assert.Equal(value, (float)Num.Parse(text));
        }

        Assert.Equal("0.1", Num.Shortest32(0.1f));
        Assert.Equal("0.0000001", Num.Shortest32(1e-7f));
        Assert.Equal("16777216", Num.Shortest32(16777216f));
        Assert.Equal(-1, Num.Hex("12G"));
        Assert.Equal(7, Num.Int("99999999999", 7));
    }
}
