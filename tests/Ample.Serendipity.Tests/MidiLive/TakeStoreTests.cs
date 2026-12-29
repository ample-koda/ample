using System.IO;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>M25 LK6: the timing a take was played with, kept with the project and read back as text from disk.</summary>
public sealed class TakeStoreTests
{
    [Fact]
    public void A_take_comes_back_as_it_was_played() => InProject(root =>
    {
        KeptTake kept = Kept("songs/a.amplet", 0.123);
        DateTimeOffset made = new(2026, 3, 4, 14, 32, 5, TimeSpan.FromHours(1));
        Assert.Null(TakeStore.Save(root, [kept with { Take = kept.Take with { Made = made } }]));
        KeptTake back = Assert.Single(TakeStore.Load(root));
        Assert.Equal(made, back.Take.Made);
        Assert.Equal(("songs/a.amplet", 0.0, 8.0, 4.0, 4.0, 8.0, 2, true), (back.Path, back.Take.From, back.Take.To, back.Take.BeatsPerBar, back.Take.LoopFrom, back.Take.LoopTo,
            back.Take.Laps, back.Take.InSong));
        TakePart part = Assert.Single(back.Take.Parts);
        Assert.Equal((LiveTarget.Drums, "kit"), (part.Target, part.Block));
        TakeNote note = Assert.Single(part.Notes);
        Assert.Equal((0.123, 0.5, 38, 90, 1), (note.Start, note.Length, note.Pitch, note.Velocity, note.Lap));
        Assert.Equal([new TakePress(0.1, 64)], note.Press);
        TakeLane lane = Assert.Single(part.Lanes);
        Assert.Equal((TakeLane.Bend, 8000), (lane.Number, lane.Initial));
        Assert.Equal([new TakePoint(1.5, 16383, 1)], lane.Points);
        Assert.Equal(["1:0:1:38:90"], Assert.Single(back.Clips).Entries);
    });

    [Fact]
    public void A_session_takes_the_kept_takes_of_its_project_back() => InProject(root =>
    {
        TakeStore.Save(root, [Kept("a.amplet", 1), Kept("b.amplet", 2)]);
        TakeSession session = new();
        session.UseProject(root, mayWrite: true);
        KeptTake last = session.Reopen("a.amplet")!;
        Assert.Equal(1, last.Take.Parts[0].Notes[0].Start);
        Assert.NotNull(session.WrittenBefore(last.Take, "a.amplet"));
        Assert.Null(session.WrittenBefore(last.Take, "b.amplet"));
        session.Keep(last.Take, last.Clips, "a.amplet");   // kept again: it is the last one now, and not there twice
        Assert.Equal(["b.amplet", "a.amplet"], TakeStore.Load(root).Select(t => t.Path));
        session.UseProject(null, mayWrite: true);
        Assert.Null(session.Reopen());
    });

    [Fact]
    public void A_project_that_is_only_looked_at_is_not_written() => InProject(root =>
    {
        TakeSession session = new();
        session.UseProject(root, mayWrite: false);
        session.Keep(Kept("a.amplet", 1).Take, [], "a.amplet");
        Assert.False(File.Exists(FileOf(root)));
    });

    [Fact]
    public void At_most_eight_takes_and_two_megabytes_are_kept() => InProject(root =>
    {
        Assert.Null(TakeStore.Save(root, [.. Enumerable.Range(0, 12).Select(i => Kept($"{i}.amplet", 1))]));
        Assert.Equal(Enumerable.Range(4, 8).Select(i => $"{i}.amplet"), TakeStore.Load(root).Select(t => t.Path));
        // some 60 characters a note: 15000 notes are about 1 MB, so two takes fit at most and one of 60000 does not
        Assert.Null(TakeStore.Save(root, [Kept("old", 1, 15_000), Kept("mid", 1, 15_000), Kept("new", 1, 15_000)]));
        Assert.InRange(new FileInfo(FileOf(root)).Length, 1, TakeStore.MaxBytes);
        Assert.Equal("new", TakeStore.Load(root)[^1].Path);
        Assert.NotNull(TakeStore.Save(root, [Kept("huge", 1, 60_000)]));
        Assert.Equal("new", TakeStore.Load(root)[^1].Path);   // what was there stays
    });

    [Theory]
    [InlineData("")]
    [InlineData("{oops")]
    [InlineData("[1,2]")]
    [InlineData("""{"takes":[5,{"song":"a"},{"song":"a","parts":[{"target":"melody","notes":[[0,1,"x"]]}]}]}""")]
    public void A_file_that_is_no_list_of_takes_gives_none(string text) => InProject(root =>
    {
        Put(root, text);
        Assert.Empty(TakeStore.Load(root));
    });

    [Fact]
    public void Numbers_from_the_file_are_held_to_their_ranges() => InProject(root =>
    {
        Put(root, """
            {"takes":[{"song":"a","from":-5,"to":1e300,"beatsPerBar":0,"laps":0,"loopFrom":9,"loopTo":3,"parts":[{"target":"melody",
              "notes":[[-1,-1,999,0,7,0,500]],"controllers":[{"number":500,"points":[]},{"number":1,"initial":-4,"points":[1,900,3]}]}]}]}
            """);
        Take take = Assert.Single(TakeStore.Load(root)).Take;
        Assert.Equal((0.0, 100_000.0, 0.25, 1, false), (take.From, take.To, take.BeatsPerBar, take.Laps, take.Loops));
        TakeNote note = take.Parts[0].Notes[0];
        Assert.Equal((0.0, 0.001, 127, 1, 0), (note.Start, note.Length, note.Pitch, note.Velocity, note.Lap));
        Assert.Equal(127, note.Press[0].Value);
        TakeLane lane = take.Parts[0].Lanes[^1];
        Assert.Equal((1, 0, 127), (lane.Number, lane.Initial, lane.Points[0].Value));
        Assert.NotEmpty(TakeEdit.Keep(take, new TakeChoice { ToBar = 1 }));
    });

    [Fact]
    public void A_take_with_only_knobs_comes_back_with_its_curves() => InProject(root =>
    {
        Take take = new([], 0, 8, 4, 0, 0, 1, true) { Knobs = [new KnobLane("lead", "cutoff", [new KnobPoint(1.5, 800.25, 0), new KnobPoint(2, 900, 0)]) { From = 8000.5 }] };
        KeptTake kept = new(take, [], "a.amplet", "a.amplet") { Curves = [new WrittenCurve("lead", "cutoff", null, "auto(1:800)"), new WrittenCurve("mix", "gains", "\"0 0\"", "\"0 -3\"")] };
        Assert.Null(TakeStore.Save(root, [kept]));
        KeptTake back = Assert.Single(TakeStore.Load(root));
        KnobLane lane = Assert.Single(back.Take.Knobs);
        Assert.Equal(("lead", "cutoff", 8000.5), (lane.Block, lane.Parameter, lane.From!.Value));
        Assert.Equal([new KnobPoint(1.5, 800.25, 0), new KnobPoint(2, 900, 0)], lane.Points);
        Assert.Equal(kept.Curves, back.Curves);
        Assert.True(back.IsWritten);
    });

    [Theory]
    [InlineData("800 Hz\\n}\\nmaster x {")]
    [InlineData("800 Hz }")]
    [InlineData("800 # Hz")]
    [InlineData("\\\"800")]
    [InlineData("800\\u0000")]
    [InlineData("")]
    public void A_value_that_is_more_than_a_value_is_not_read(string before) => InProject(root =>
    {
        Put(root, "{\"version\":1,\"takes\":[{\"song\":\"a.amplet\",\"to\":4,\"knobs\":[{\"block\":\"lead\",\"parameter\":\"cutoff\",\"points\":[1,2,0]}],\"curves\":[{\"block\":\"lead\","
            + "\"parameter\":\"cutoff\",\"before\":\"" + before + "\",\"written\":\"auto(1:2)\"}]}]}");
        Assert.Empty(Assert.Single(TakeStore.Load(root)).Curves);
    });

    // everything of the file that goes into a song, each with a text that would write a line of its own
    [Theory]
    [InlineData("lead\\n}\\nmaster x {", "cutoff")]
    [InlineData("lead", "cutoff 1\\n}\\nmaster x {")]
    [InlineData("lead", "cutoff 1 }")]
    [InlineData("lead", "cut off")]
    [InlineData("lead", "")]
    public void A_name_that_is_more_than_a_name_is_not_read(string block, string parameter) => InProject(root =>
    {
        string row = "\"block\":\"" + block + "\",\"parameter\":\"" + parameter + "\"";
        Put(root, "{\"version\":1,\"takes\":[{\"song\":\"a.amplet\",\"to\":4,\"knobs\":[7,{" + row + ",\"points\":[1,2,0]},{\"block\":\"lead\",\"parameter\":\"filter1.cutoff\",\"points\":[1,2,0]}],"
            + "\"curves\":[\"x\",{" + row + ",\"written\":\"auto(1:2)\"}]}]}");
        KeptTake back = Assert.Single(TakeStore.Load(root));
        Assert.Equal("filter1.cutoff", Assert.Single(back.Take.Knobs).Parameter);
        Assert.Empty(back.Curves);
    });

    [Fact]
    public void The_blocks_that_came_along_are_remembered_with_the_project() => InProject(root =>
    {
        BroughtBlock harm = new("songs/a.amplet", "harm", "songs/b.amplet", "harm-2", "synth");
        Assert.Null(TakeStore.Save(root, [Kept("a.amplet", 1)], [harm, harm with { Name = "x\"}" }]));
        Assert.Equal([harm], TakeStore.LoadBrought(root));
        Assert.Single(TakeStore.Load(root));
    });

    [Fact]
    public void A_take_comes_back_with_what_it_sounded_with_and_a_name_that_is_no_name_is_left_out() => InProject(root =>
    {
        TakenSound own = new(null, "Telephone Ring", new Ample.Audio.Live.LiveSoundFontChoice("pack:musescore-general", 0, 124, false));
        TakePart Part(TakenSound sound) => new(LiveTarget.Melody, null, [new TakeNote(0, 1, 60, 90, 0, [])], []) { Sound = sound };
        Take take = new([Part(new TakenSound("strings", "strings", null)), Part(own), Part(own with { Font = own.Font! with { File = "a\"b.sf2" } })], 0, 4, 4, 0, 0, 1, true);
        Assert.Null(TakeStore.Save(root, [new KeptTake(take, [new WrittenClip(LiveTarget.Melody, "line", []) { Sound = own.Key }], "a.amplet", "a.amplet")]));
        KeptTake back = Assert.Single(TakeStore.Load(root));
        Assert.Equal([new TakenSound("strings", "strings", null), own, null], back.Take.Parts.Select(p => p.Sound));
        Assert.Equal(own.Key, Assert.Single(back.Clips).Sound);
    });

    private static KeptTake Kept(string song, double start, int notes = 1)
    {
        List<TakeNote> played = [.. Enumerable.Range(0, notes).Select(_ => new TakeNote(start, 0.5, 38, 90, 1, [new TakePress(0.1, 64)]))];
        if (notes > 1) played = [.. played.Select((n, i) => n with { Start = Math.Round(i * 0.00123, 5), Press = [new TakePress(0.12345, 64), new TakePress(0.23456, 90)] })];
        TakePart part = new(LiveTarget.Drums, "kit", played, [new TakeLane(TakeLane.Bend, 8000, [new TakePoint(1.5, 16383, 1)])]);
        return new KeptTake(new Take([part], 0, 8, 4, 4, 8, 2, true), [new WrittenClip(LiveTarget.Drums, "drums-notes", ["1:0:1:38:90"])], song, song);
    }

    private static string FileOf(string root) => Path.Combine(root, ".ample", "played-takes.json");

    private static void Put(string root, string text)
    {
        Directory.CreateDirectory(Path.Combine(root, ".ample"));
        File.WriteAllText(FileOf(root), text);
    }

    private static void InProject(Action<string> body)
    {
        string root = Directory.CreateTempSubdirectory("ample-takes-").FullName;
        try
        {
            body(root);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
