using System.Text.Json;

namespace Ample.Tracker.Tests;

/// <summary>What a module gives to the rest of AMPLE: notes with exact frames, clip texts, the tempo, and movements that other blocks follow. The
/// numbers are those of tools/tracker-oracle/notes.py.</summary>
public class NoteTests
{
    private static readonly JsonElement[] Data = [.. Corpus.Json("notes.json").List("songs")];

    public static TheoryData<string> Names => [.. Data.Select(s => s.Str("name"))];

    private static TrackerNoteOptions Options(JsonElement one)
    {
        TrackerNoteOptions options = new();
        if (!one.TryGetProperty("options", out JsonElement given)) return options;
        foreach (JsonProperty o in given.EnumerateObject())
        {
            options = o.Name switch
            {
                "ppq" => options with { Ppq = o.Value.GetInt32() },
                "beatsPerBar" => options with { BeatsPerBar = o.Value.GetInt32() },
                "tempoTenThousandths" => options with { TempoTenThousandths = o.Value.GetInt32() },
                "splitByInstrument" => options with { SplitByInstrument = o.Value.GetBoolean() },
                "bendRange" => options with { BendRange = o.Value.GetInt32() },
                _ => throw new InvalidOperationException($"no option {o.Name}"),
            };
        }

        return options;
    }

    [Theory]
    [MemberData(nameof(Names))]
    [Trait("Matrix", "KN-01")]
    public void A_song_becomes_the_notes_that_were_worked_out(string name)
    {
        JsonElement one = Data.First(s => s.Str("name") == name);
        TrackerPlan plan = Songs.Plan(CaseFiles.Module(one, name), new TrackerPlayOptions { Tail = TrackerTail.Cut });
        if (one.TryGetProperty("events", out JsonElement events))
        {
            string[] wanted = [.. events.EnumerateArray().Select(e => e.GetRawText().Replace(" ", "", StringComparison.Ordinal))];
            string[] found = [.. TrackerNotes.Events(plan, CancellationToken.None).Select(e =>
                $"[{e.Frame},{e.Frames},{e.Channel},{e.Instrument},{e.Pitch},{e.Cents},{e.Velocity},{e.Pan},{(e.Tied ? "true" : "false")}]")];
            Assert.Equal(wanted, found);
        }

        TrackerProjection projection = TrackerNotes.Project(plan, Options(one), CancellationToken.None);
        if (one.TryGetProperty("tracks", out JsonElement tracks))
        {
            Assert.Equal(
                tracks.EnumerateArray().Select(t => (t.Int("channel"), t.Int("instrument"), t.Str("name"), t.Str("text"))),
                projection.Tracks.Select(t => (t.Channel, t.Instrument, t.Name, t.ClipText)));
            Assert.All(projection.Tracks, t => Assert.Equal(Options(one).Ppq, t.Ppq));
        }

        if (one.TryGetProperty("tempo", out JsonElement tempo))
        {
            Assert.Equal(tempo.EnumerateArray().Select(t => (t[0].GetInt64(), t[1].GetInt32(), t[2].GetInt32())), projection.Tempo);
        }

        if (one.TryGetProperty("losses", out JsonElement losses))
        {
            Assert.Equal(losses.EnumerateArray().Select(l => (l[0].GetString()!, l[1].GetInt32(), l[2].GetInt32())), projection.Losses.Select(l => (l.What, l.Count, l.First.Channel)));
            Assert.All(projection.Losses, l => Assert.Equal("AMP7072", l.Code));
        }

        // test-pattern-ok: the case has no control lane, what it has is asserted above
        if (!one.TryGetProperty("control", out JsonElement control)) return;
        TrackerControlSource source = new(Enum.Parse<TrackerControlKind>(control.Str("kind")), control.Int("a"), control.Int("b"));
        Assert.Equal(control.List("steps").Select(s => (s[0].GetInt64(), s[1].GetInt32())), TrackerNotes.Controls(plan, source, CancellationToken.None));
    }

    [Theory]
    [InlineData("mod")]
    [InlineData("s3m")]
    [InlineData("xm")]
    [InlineData("it")]
    [InlineData("mptm")]
    [Trait("Matrix", "KN-02")]
    public void The_notes_of_a_full_song_are_in_order_and_inside_it(string name)
    {
        TrackerPlan plan = Songs.Plan(name);
        IReadOnlyList<TrackerNoteEvent> events = TrackerNotes.Events(plan, CancellationToken.None);
        Assert.NotEmpty(events);
        long before = 0;
        foreach (TrackerNoteEvent e in events)
        {
            Assert.True(e.Frame >= before && e.Frames > 0 && e.Frame + e.Frames <= plan.SongFrames, $"{e}");
            Assert.InRange(e.Pitch, 0, 127);
            Assert.InRange(e.Cents, -50, 50);
            Assert.InRange(e.Velocity, 1, 127);
            Assert.InRange(e.Pan, -100, 100);
            before = e.Frame;
        }

        TrackerProjection projection = TrackerNotes.Project(plan, new TrackerNoteOptions(), CancellationToken.None);
        Assert.NotEmpty(projection.Tracks);
        Assert.All(projection.Tracks, t => Assert.NotEmpty(t.ClipText));
        foreach (TrackerControlKind kind in Enum.GetValues<TrackerControlKind>())
        {
            IReadOnlyList<(long Frame, int Value)> steps = TrackerNotes.Controls(plan, new TrackerControlSource(kind, 1, 0), CancellationToken.None);
            Assert.Equal(0, steps[0].Frame);
            Assert.All(steps, s => Assert.InRange(s.Value, 0, 1000));
        }

        Assert.Throws<ArgumentException>(() => TrackerNotes.Project(plan, new TrackerNoteOptions { Ppq = 0 }, CancellationToken.None));
        Assert.ThrowsAny<OperationCanceledException>(() => TrackerNotes.Events(plan, new CancellationToken(true)));
    }

    [Fact]
    [Trait("Matrix", "KN-03")]
    public void Every_effect_of_a_format_has_a_help_text()
    {
        foreach (TrackerFormat format in Enum.GetValues<TrackerFormat>())
        {
            IReadOnlyList<TrackerEffectInfo> all = TrackerEffects.For(format);
            Assert.NotEmpty(all);
            Assert.All(all, e => Assert.False(string.IsNullOrWhiteSpace(e.Letter) || string.IsNullOrWhiteSpace(e.Name) || string.IsNullOrWhiteSpace(e.Help)));
            Assert.Equal(all.Count, all.Select(e => (e.Letter, e.Name, e.SubCommand)).Distinct().Count());
        }
    }
}
