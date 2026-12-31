using System.Runtime.InteropServices;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The first clip of a line with more on it goes (clip.arrange): note effects with clips of their own, more instruments, notes that begin again, gaps, helpers.</summary>
public sealed class ClipArrangeLineSoundTests
{
    private const int Beat = 22050;   // samples of a beat at tempo 120
    private const string Notes = "  notes 1:0:3:45:96 2:0:2:41:90 5:0:3:52:96 6:0:2:43:70 9:0:3:47:90 10:0:2:57:90\n";
    private const string Fours = "1 for 4, 5 for 4, 9 for 4";
    private const string Up = "transpose up {\n  semitones 12\n  from riff.notes -> notes\n}\n\n";

    private static SongEditContext Context => ClipPasteSoundTests.Context;

    private static string At(string places) => places.Length == 0 ? string.Empty : " at " + places;

    private static string Song(string riff, string lead, string more = "", string from = "riff", string notes = Notes, string also = "") =>
        "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip riff" + At(riff) + " {\n" + notes + "}\n\n" + more
        + "synth lead" + At(lead) + " {\n  wave saw\n  from " + from + ".notes -> notes\n}\n\n"
        + "mixer mix {\n  from lead.audio -> audio1\n" + also + "}\n\nmaster out {\n  from mix.audio -> audio\n}\n";

    private static async Task<float[]> Sound(string text) =>
        [.. (await ClipPasteSoundTests.Bars(text)).SelectMany(b => MemoryMarshal.Cast<byte, float>(b).ToArray())];

    // the bars of the clips that stay (from 1) sound as they did, but for the first half of a bar where the end of what was before it can still be heard
    private static async Task Stay(string song, string text, params int[] bars)
    {
        Task<float[]> was = Sound(song), now = Sound(text);
        float[] a = await was, b = await now;
        foreach (int bar in bars)
        {
            int from = (bar - 1) * 4 * Beat, length = 4 * Beat;
            Assert.True(a.Length >= from + length && b.Length >= from + length, $"The sound is too short for bar {bar}: {a.Length}, {b.Length}.");
            Assert.Contains(a[from..(from + length)], x => Math.Abs(x) > 0.01);
            float most = 0;
            for (int i = from + (length / 2) - (Beat / 2); i < from + length; i++) most = Math.Max(most, Math.Abs(a[i] - b[i]));
            Assert.True(most <= 0.0005f, $"bar {bar} is not what it was: {most}\n{text}");
        }
    }

    private static SongEditResult Gone(string song, string block, int part = 0)
    {
        SongEditResult made = ClipRepeats.Without(song, Context, block, part);
        Assert.True(made.Ok, made.Error);
        return made;
    }

    [Theory]
    [InlineData(Fours, "1 for 12")]
    [InlineData(Fours, Fours)]
    [InlineData("", "1 for 12")]
    [InlineData("", Fours)]
    public async Task The_first_clip_of_the_notes_goes_and_a_note_effect_is_in_between(string effect, string lead)
    {
        string song = Song(Fours, lead, Up.Replace("up {", "up" + At(effect) + " {", StringComparison.Ordinal), "up");
        await Stay(song, Gone(song, "riff").Text!, 5, 6, 9, 10);
    }

    [Theory]
    [InlineData("1 for 6", new[] { 5, 6 })]
    [InlineData("1 for 12", new[] { 5, 6, 9, 10 })]
    [InlineData("", new[] { 5, 6, 9, 10 })]
    public async Task The_first_clip_of_the_instrument_goes_and_a_note_effect_has_other_clips(string effect, int[] bars)
    {
        string song = Song("", Fours, Up.Replace("up {", "up" + At(effect) + " {", StringComparison.Ordinal), "up"), made = Gone(song, "lead").Text!;
        await Stay(song, made, bars);
        float[] was = await Sound(song), now = await Sound(made);
        string Loud(float[] sound) => string.Join(' ', Enumerable.Range(5, 7).Select(b => sound[(((b * 4) - 2) * Beat)..(b * 4 * Beat)].Any(x => Math.Abs(x) > 0.001) ? "x" : "."));
        Assert.True(Loud(was) == Loud(now), $"{Loud(was)} became {Loud(now)}\n{made}");   // also where nothing is heard
    }

    [Theory]
    [InlineData(Fours, "1 for 12")]
    [InlineData("1 for 12", "1 for 12")]
    public async Task The_first_clip_of_the_note_effect_itself_goes(string riff, string lead)
    {
        string song = Song(riff, lead, Up.Replace("up {", "up" + At(Fours) + " {", StringComparison.Ordinal), "up");
        await Stay(song, Gone(song, "up").Text!, 5, 6, 9, 10);
    }

    [Theory]
    [InlineData("1 for 3, 6 for 3, 9 for 3", "1 for 3, 6 for 3, 9 for 3", "")]
    [InlineData("1 for 3, 6 for 3, 9 for 3", "1 for 12", "")]
    [InlineData("1 for 3, 6 for 3, 9 for 3", "1 for 3, 6 for 3, 9 for 3", "synth other at 1 for 12 {\n  wave sine\n  from riff.notes -> notes\n}\n\n")]
    public async Task Notes_that_begin_again_on_other_distances(string riff, string lead, string more)
    {
        string song = Song(riff, lead, more, notes: "  placements restart\n  notes 1:0:3:45:96 2:0:2:41:90\n");
        SongEditResult made = Gone(song, lead == "1 for 12" ? "riff" : "lead");
        if (made.Summary is null || !made.Summary.Contains("other notes", StringComparison.Ordinal)) await Stay(song, made.Text!, 6, 7, 9, 10);
        else Assert.NotEmpty(more);
    }

    [Theory]
    [InlineData("")]
    [InlineData("synth other at 1 for 12 {\n  wave sine\n  from riff.notes -> notes\n}\n\n")]
    public async Task A_clip_that_moves_again_and_again_makes_one_reader(string more)
    {
        string song = Song("", "1 for 4 as a, 5 for 4 as b, 9 for 4 as c", more + "midi-clip tune {\n" + Notes + "}\n\n", notes: "  notes tune.notes |> transpose(2)\n  bars 12\n"), text = song;
        foreach ((string name, int to) in new[] { ("a", 14), ("b", 20), ("b", 5), ("a", 1) })   // every time another clip becomes the first one
        {
            IEnumerable<ClipBarsWish> clips = Context.Parse(text).Blocks.First(b => b.Name == "lead").Parts.Select((p, i) => new ClipBarsWish(i, p.Name == name ? to : p.At, p.Length, p.Name == name));
            SongEditResult made = ClipRepeats.Arrange(text, Context, "lead", [.. clips]);
            Assert.True(made.Ok, made.Error);
            text = made.Text!;
            Assert.True(Context.Parse(text).Blocks.Count(b => b.Type == "midi-clip") <= 3, text);
        }

        await Stay(song, text, 1, 2, 5, 6, 9, 10);
        text = Gone(Gone(text, "lead").Text!, "lead").Text!;
        Assert.True(Context.Parse(text).Blocks.Count(b => b.Type == "midi-clip") <= 3, text);
        await Stay(song, text, 9, 10);
    }

    [Fact]
    public async Task A_helper_that_names_the_notes_keeps_them()
    {
        string other = "synth other at 1 for 12 {\n  wave sine\n  from twin.notes -> notes\n}\n\nmidi-clip twin {\n  notes high()\n  bars 12\n}\n\n";
        string song = Song("", Fours, other, also: "  from other.audio -> audio2\n") + "\nhelper high() -> Notes {\n  riff.notes |> transpose(12)\n}\n";
        Assert.Empty(Context.Parse(song).Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message));
        await Stay(song, Gone(song, "lead").Text!, 5, 6, 9, 10);
    }

    [Fact]
    public void Bars_that_are_written_twice_get_tie_numbers_of_their_own()
    {
        string song = Song("", "1 for 4, 5 for 4", notes: "  notes 1:0:2:45:96:0:0:0:3 1:2:2:45:96:0:0:0:3 5:0:2:52:96\n");
        SongEditResult once = ClipRepeats.Repeat(song, Context, "lead", 9);
        Assert.True(once.Ok, once.Error);
        // the clip at bar 5 is put where it plays the bars the first one plays too
        EditSteps steps = new(song, Context);
        SongEditResult made = ClipRepeats.Arranged(steps, Context, "lead", [new(new Part(1, 4, ""), 0, true), new(new Part(5, 4, ""), 0, false)], 1, false);
        Assert.Contains("1:0:2:45:96:0:0:0:3 1:2:2:45:96:0:0:0:3 5:0:2:45:96:0:0:0:4 5:2:2:45:96:0:0:0:4", made.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1 for 2, 5 for 2, 9 for 4", "midi-clip riff at 5 for 2, 9 for 4 {")]
    [InlineData("1 for 6, 9 for 4", "midi-clip riff at 5 for 2, 9 for 4 {")]
    public async Task The_gaps_that_the_notes_have_of_their_own_stay(string riff, string head)
    {
        string song = Song(riff, "1 for 4, 5 for 8"), made = Gone(song, "lead").Text!;
        Assert.Contains(head, made, StringComparison.Ordinal);
        await Stay(song, made, 5, 6, 9, 10);
    }

    [Fact]
    public async Task The_start_of_a_later_clip_is_cut_off_and_only_hides_a_bar()
    {
        string song = Song("", Fours);
        SongEditResult made = ClipRepeats.Arrange(song, Context, "lead", [new(0, 1, 4), new(1, 6, 3), new(2, 9, 4)]);
        Assert.Equal(song.Replace("5 for 4", "6 for 3", StringComparison.Ordinal), made.Text);
        await Stay(song, made.Text!, 1, 2, 6, 9, 10);
    }

    [Fact]
    public async Task A_first_clip_that_is_put_over_another_one_leaves_that_one_its_notes()
    {
        string song = Song("", Fours);
        SongEditResult made = ClipRepeats.Arrange(song, Context, "lead", [new(0, 7, 4, true), new(1, 5, 4), new(2, 9, 4)]);
        Assert.Contains("5 for 4, 7 for 4, 9 for 4", made.Text, StringComparison.Ordinal);
        await Stay(song, made.Text!, 5, 6, 9, 10);
    }

    [Fact]
    public void Only_what_the_edit_makes_is_refused()
    {
        // two clips past bar 256 and two that lie over each other already: the first one can still go
        string song = Song("", "1 for 4, 5 for 4, 7 for 4, 300 for 4");
        Assert.True(ClipRepeats.Without(song, Context, "lead", 0).Ok);
        Assert.False(ClipRepeats.Arrange(song, Context, "lead", [new(0, 254, 4), new(1, 5, 4), new(2, 7, 4), new(3, 300, 4)]).Ok);
    }

    // the bars of one song sound as other bars of another
    private static async Task Plays(string song, int bar, string text, int at, int bars)
    {
        Task<float[]> was = Sound(song), now = Sound(text);
        float[] a = await was, b = await now;
        int from = (bar - 1) * 4 * Beat, to = (at - 1) * 4 * Beat, length = bars * 4 * Beat;
        Assert.Contains(a[from..(from + length)], x => Math.Abs(x) > 0.01);
        Assert.True(Enumerable.Range(0, length).Max(i => Math.Abs(a[from + i] - b[to + i])) <= 0.0005f, $"bars {at} to {at + bars - 1} are not bar {bar} and on\n{text}");
    }

    [Theory]
    [InlineData("", "5 for 4, 9 for 4", "lead", "")]
    [InlineData("", "5 for 4, 9 for 4", "lead", "synth other at 1 for 12 {\n  wave sine\n  from riff.notes -> notes\n}\n\n")]
    [InlineData("5 for 4, 9 for 4", "5 for 8", "riff", "")]
    [InlineData("5 for 4, 9 for 4", "5 for 4, 9 for 4", "riff", "")]
    public async Task A_new_clip_in_front_plays_the_first_bars_and_the_others_stay(string riff, string lead, string block, string more)
    {
        string song = Song(riff, lead, more);
        SongEditResult made = ClipEdits.Add(song, Context, block, 2, 2);
        Assert.True(made.Ok, made.Error);
        await Stay(song, made.Text!, 5, 6, 9, 10);
        await Plays(song, 5, made.Text!, 2, 1);
        await Plays(song, 6, made.Text!, 3, 1);
    }

    [Fact]
    public async Task A_clip_of_another_line_that_comes_in_front_leaves_the_others_their_notes()
    {
        string song = Song("", "5 for 4, 9 for 4", "synth other at 1 for 2, 14 for 2 {\n  wave sine\n  from riff.notes -> notes\n}\n\n");
        SongEditResult made = ClipEdits.ToLine(song, Context, new ClipMove("other", 0, "other", null, "lead", false));
        Assert.True(made.Ok, made.Error);
        Assert.Contains("synth lead at 1 for 2, 5 for 4, 9 for 4", made.Text, StringComparison.Ordinal);
        await Stay(song, made.Text!, 5, 6, 9, 10);
    }

    [Fact]
    public async Task Tied_notes_that_are_written_twice_are_tied_apart()
    {
        // two notes that sound at once, tied over the bar line; the new clip and the first one both play them
        const string Tied = "  notes 1:2:2:45:96;tie=1 1:2:2:52:96;tie=2 2:0:2:45:96;tie=1 2:0:2:52:96;tie=2 5:0:3:47:96\n";
        string song = Song("", "5 for 4, 9 for 4", notes: Tied), text = ClipEdits.Add(song, Context, "lead", 1, 4).Text!;
        string notes = Context.Parse(text).Blocks.First(b => b.Name == "riff").Parameters.First(p => p.Name == "notes").Value;
        Assert.Equal(4, notes.Split(' ').Where(n => n.Contains("tie=", StringComparison.Ordinal)).GroupBy(n => n[n.IndexOf("tie=", StringComparison.Ordinal)..]).Count(g => g.Count() == 2));
        await Stay(song, text, 5, 6, 9);
        await Plays(song, 5, text, 1, 3);
    }

    private static string Moved(string song, string block, int from, int to)
    {
        SongEditResult made = ClipRepeats.Arrange(song, Context, block,
            [.. Context.Parse(song).Blocks.First(b => b.Name == block).Parts.Select((p, i) => new ClipBarsWish(i, p.At == from ? to : p.At, p.Length, p.At == from))]);
        Assert.True(made.Ok, made.Error);
        return made.Text!;
    }

    [Theory]
    [InlineData("", Fours, "lead", 9, 13, "")]
    [InlineData("", Fours, "lead", 5, 13, "")]
    [InlineData("", Fours, "lead", 5, 14, "synth other at 1 for 12 {\n  wave sine\n  from riff.notes -> notes\n}\n\n")]
    [InlineData(Fours, Fours, "lead", 5, 13, "")]
    [InlineData(Fours, Fours, "riff", 9, 13, "")]
    [InlineData(Fours, Fours, "riff", 5, 13, "")]
    public async Task A_later_clip_that_moves_takes_its_notes_along(string riff, string lead, string block, int from, int to, string more)
    {
        // the notes have music on the bars where the clip goes
        string song = Song(riff, lead, more, notes: Notes.Replace("10:0:2:57:90", "10:0:2:57:90 13:0:3:36:96 14:0:2:38:96", StringComparison.Ordinal)), text = Moved(song, block, from, to);
        await Stay(song, text, from == 9 ? [1, 2, 5, 6] : [1, 2, 9, 10]);
        await Plays(song, from, text, to, 3);
    }

    [Fact]
    public async Task A_later_clip_that_moves_back_is_the_song_it_was()
    {
        string song = Song("", Fours), text = song;
        foreach ((int from, int to) in new[] { (5, 13), (13, 20), (20, 25), (25, 14), (14, 30), (30, 40), (40, 17), (17, 22), (22, 13), (13, 5) }) text = Moved(text, "lead", from, to);
        Assert.Equal(song, text);
        string piped = Song("", Fours, "midi-clip tune {\n" + Notes + "}\n\n", notes: "  notes tune.notes |> transpose(2)\n  bars 12\n");
        text = piped;
        foreach ((int from, int to) in new[] { (5, 13), (13, 20), (20, 25), (25, 14), (14, 30), (30, 40), (40, 17), (17, 22), (22, 13), (13, 5) }) text = Moved(text, "lead", from, to);
        Assert.True(Context.Parse(text).Blocks.Count(b => b.Type == "midi-clip") <= 3, text);
        await Stay(piped, text, 1, 2, 5, 6, 9, 10);
    }

    [Fact]
    public async Task Notes_that_begin_again_do_so_where_the_clip_goes()
    {
        const string Again = "  placements restart\n  notes 1:0:3:45:96 2:0:2:41:90\n";
        foreach (string riff in new[] { Fours, "1 for 4, 6 for 3, 9 for 4" })
        {
            string song = Song(riff, riff, notes: Again), text = Moved(song, "lead", 9, 14);
            await Stay(song, text, 1, 2);
            await Plays(song, 9, text, 14, 2);
        }
    }

    [Fact]
    public void Clips_that_all_move_alike_and_edges_only_change_the_header()
    {
        string song = Song("", Fours);
        SongEditResult all = ClipRepeats.Arrange(song, Context, "lead", [new(0, 3, 4, true), new(1, 7, 4, true), new(2, 11, 4, true)]);
        Assert.Equal(song.Replace(Fours, "3 for 4, 7 for 4, 11 for 4", StringComparison.Ordinal), all.Text);
        SongEditResult edge = ClipRepeats.Arrange(song, Context, "lead", [new(0, 1, 4), new(1, 7, 2), new(2, 9, 6)]);
        Assert.Equal(song.Replace(Fours, "1 for 4, 7 for 2, 9 for 6", StringComparison.Ordinal), edge.Text);
    }

    [Fact]
    public async Task Clips_over_each_other_have_their_notes_once()
    {
        string song = Song("", "1 for 4, 5 for 4, 7 for 4", notes: Notes.Replace("9:0:3:47:90", "7:0:3:47:90 9:0:3:50:90", StringComparison.Ordinal)), text = Gone(song, "lead").Text!;
        string notes = Context.Parse(text).Blocks.First(b => b.Name == "riff").Parameters.First(p => p.Name == "notes").Value;
        Assert.Single(notes.Split(' '), n => n.StartsWith("3:0:3:47", StringComparison.Ordinal));
        await Stay(song, text, 5, 6, 7, 9, 10);
    }

    [Theory]
    [InlineData(Fours, false)]
    [InlineData(Fours, true)]
    [InlineData("1 for 4, 5 for 8", false)]
    [InlineData("1 for 4, 5 for 8", true)]
    public async Task The_first_clips_of_the_notes_and_the_instrument_go_together(string riff, bool move)
    {
        string song = Song(riff, Fours), text = song;
        AmpleDocument doc = Context.Parse(song);
        foreach (string block in new[] { "lead", "riff" })
        {
            List<Part> was = doc.Blocks.First(b => b.Name == block).Parts;
            SongEditResult made = ClipRepeats.Arrange(
                text, Context, block, [.. was.Select((p, i) => new ClipBarsWish(i, i == 0 && move ? 13 : p.At, p.Length, i == 0 && move)).Skip(move ? 0 : 1)], was);
            Assert.True(made.Ok, made.Error);
            text = made.Text!;
        }

        await Stay(song, text, 5, 6, 9, 10);
        if (move) await Plays(song, 1, text, 13, 3);
    }

    [Fact]
    public void The_clips_behind_keep_their_names()
    {
        string song = Song("1 for 4 as x, 5 for 4 as y, 9 for 4 as z", "1 for 4 as a, 5 for 4 as b, 9 for 4 as c");
        string text = Gone(song, "riff").Text!;
        Assert.Contains("synth lead at 5 for 4 as b, 9 for 4 as c", text, StringComparison.Ordinal);
        Assert.Contains("midi-clip riff at 5 for 4 as y, 9 for 4 as z", Gone(song, "lead").Text!, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "lead")]
    [InlineData(Fours, "lead")]
    [InlineData(Fours, "riff")]
    public async Task The_edge_of_the_first_clip_only_hides_or_shows_bars(string riff, string block)
    {
        string song = Song(riff, Fours, notes: Notes.Replace("5:0:3", "3:0:3:36:96 4:0:2:38:96 5:0:3", StringComparison.Ordinal));
        string cut = ClipRepeats.Arrange(song, Context, block, [new(0, 3, 2), new(1, 5, 4), new(2, 9, 4)]).Text!;
        await Stay(song, cut, 3, 4, 5, 6, 9, 10);
        Assert.Contains("  offset -2bars\n", cut, StringComparison.Ordinal);
        // drawn out again to the left: the bars are there again, in the text of before
        string back = ClipRepeats.Arrange(cut, Context, block, [new(0, 1, 4), new(1, 5, 4), new(2, 9, 4)]).Text!;
        Assert.Equal(song, back);
    }

    [Fact]
    public async Task Drawn_out_further_than_it_hides_the_bars_come_back_also_when_somebody_else_plays_the_notes()
    {
        // riff hides its first two bars; lead begins at bar 4 and is drawn out to bar 1: one empty bar, then the two that were hidden
        const string Other = "synth other at 4 for 6 {\n  wave sine\n  from riff.notes -> notes\n}\n\n";
        string song = Song(string.Empty, "4 for 6", Other, notes: "  offset -2bars\n" + Notes, also: "  from other.audio -> audio2\n");
        SongEditResult made = ClipRepeats.Arrange(song, Context, "lead", [new(0, 1, 9)]);
        Assert.True(made.Ok, made.Error);
        Assert.Contains("lead now plays riff-own, a copy of riff", made.Summary, StringComparison.Ordinal);
        await Stay(song, made.Text!, 6, 7);
        string whole = Song(string.Empty, "2 for 8", Other, notes: "  offset 0\n" + Notes);
        await Plays(whole, 2, made.Text!.Replace("  from other.audio -> audio2\n", string.Empty, StringComparison.Ordinal), 2, 2);
    }

    [Fact]
    public void No_copy_of_the_notes_stays_in_the_song_when_they_cannot_follow()
    {
        // notes in ticks that nobody can read: the copy for lead is made first, and then the notes cannot be written on the other bars
        const string Other = "synth other at 4 for 6 {\n  wave sine\n  from riff.notes -> notes\n}\n\n";
        string song = Song(string.Empty, "4 for 6", Other, notes: "  offset -2bars\n  ppq 480\n  notes gone.notes\n", also: "  from other.audio -> audio2\n");
        SongEditResult made = ClipRepeats.Arrange(song, Context, "lead", [new(0, 1, 9)]);
        Assert.True(made.Ok, made.Error);
        Assert.Contains("The notes of riff count from the first clip of lead", made.Summary, StringComparison.Ordinal);
        Assert.Equal(song.Replace("synth lead at 4 for 6", "synth lead at 1 for 9", StringComparison.Ordinal), made.Text);
    }

    [Fact]
    public void The_clips_that_go_along_keep_their_names_when_a_start_is_drawn_out()
    {
        string song = Song("5 for 4 as x, 10 for 3 as y", "5 for 4 as a, 10 for 3 as b");
        string first = ClipRepeats.Arrange(song, Context, "lead", [new(0, 3, 6), new(1, 10, 3)]).Text!;
        Assert.Contains("midi-clip riff at 3 for 6 as x, 10 for 3 as y", ClipRepeats.Arrange(song, Context, "riff", [new(0, 3, 6), new(1, 10, 3)]).Text!, StringComparison.Ordinal);
        Assert.Contains("synth lead at 3 for 6 as a, 10 for 3 as b", ClipRepeats.Arrange(song, Context, "riff", [new(0, 3, 6), new(1, 10, 3)]).Text!, StringComparison.Ordinal);
        Assert.Contains("synth lead at 3 for 6 as a, 10 for 3 as b", first, StringComparison.Ordinal);
    }
}
