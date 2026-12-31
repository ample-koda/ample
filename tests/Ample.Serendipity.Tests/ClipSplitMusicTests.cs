using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A split of a clip changes no music: the second piece goes on where the first one stops (the Playlist says so, and the web). The notes that are heard are read
/// before and after the split, through a clip that reads them.
/// </summary>
public sealed class ClipSplitMusicTests
{
    private const string Head = "composition \"p\" { ample 4  tempo 120  master-seed 1 }\n\n";
    private const string Tune = "notes 1:0:1:60:96 2:0:1:62:96 3:0:6:64:96 4:2:1:65:96";   // the third note is held from bar 3 into bar 4

    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private static AmpleDocument Edit(string text) => Parser.Parse(text, Spec);

    // what the instrument is given in the bars that it plays: the notes of the block it reads, as a clip that reads them gets them
    private static string Heard(string text)
    {
        BlockNode lead = Edit(text).Blocks.First(b => b.Name == "lead");
        string source = lead.Froms.First(f => !f.Disabled && f.Input == "notes").Block;
        string all = Parser.Parse(text + $"\nmidi-clip heard at 1 for 16 {{\n  notes {source}.notes\n}}\n", Spec, new ParseOptions { ApplyNoteFlow = true })
            .Blocks.First(b => b.Name == "heard").Parameters.First(p => p.Name == "notes").Value;
        HashSet<int> bars = [.. lead.Parts.SelectMany(p => Enumerable.Range(p.At, p.Length))];
        return string.Join(' ', all.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(n => bars.Contains(int.Parse(n.Split(':')[0], System.Globalization.CultureInfo.InvariantCulture))));
    }

    [Theory]
    [InlineData("clip", "at 1 for 4", "", 0, 3, false)]                                  // the plain clip, over several lines
    [InlineData("lead", "at 1 for 4", "", 0, 3, false)]
    [InlineData("clip", "at 1 for 4", "", 0, 3, true)]                                   // on one line
    [InlineData("lead", "at 1 for 4", "", 0, 3, true)]
    [InlineData("clip", "at 1 for 4", "", 0, 4, false)]                                  // in the middle of the held note
    [InlineData("lead", "at 1 for 4", "", 0, 4, false)]
    [InlineData("clip", "at 1 for 4", "placements restart", 0, 3, false)]                // one clip of notes that begin again: the second piece must not begin again
    [InlineData("lead", "at 1 for 4", "placements restart", 0, 3, false)]
    [InlineData("clip", "at 1 for 4", "placements restart", 0, 3, true)]
    [InlineData("lead", "at 1 for 4", "placements restart", 0, 3, true)]
    [InlineData("clip", "at 1 for 4, 9 for 4", "placements restart", 0, 3, false)]       // two clips that begin again: the first is split
    [InlineData("lead", "at 1 for 4, 9 for 4", "placements restart", 0, 3, false)]
    [InlineData("clip", "at 1 for 4, 9 for 4", "placements restart", 1, 11, false)]      // the second is split
    [InlineData("lead", "at 1 for 4, 9 for 4", "placements restart", 1, 11, false)]
    public void The_notes_that_are_heard_are_the_same_after_a_split(string block, string header, string word, int part, int bar, bool oneLine)
    {
        string clip = oneLine
            ? $"midi-clip clip {header} {{ {(word.Length > 0 ? word + "  " : string.Empty)}{Tune} }}\n"
            : $"midi-clip clip {header} {{\n{(word.Length > 0 ? "  " + word + "\n" : string.Empty)}  {Tune}\n}}\n";
        string song = Head + clip + $"\nsynth lead {header} {{\n  from clip.notes -> notes\n}}\n";
        string before = Heard(song);
        Assert.Contains(":64:", before, StringComparison.Ordinal);

        (string? made, string? error) = TimelineClipEdits.Split(Edit(song), song, block, part, bar, new SongEditContext(Spec, Edit, () => new ParseOptions()));

        Assert.Null(error);
        Assert.True(before == Heard(made!), $"before: {before}\nafter:  {Heard(made!)}\n{made}");
    }

    private static string Restarting(string header) => Head + $"midi-clip clip {header} {{\n  placements restart\n  {Tune}\n}}\n\nsynth lead {header} {{\n  from clip.notes -> notes\n}}\n";

    // The one difference that stays, and the rule of every clip that the Playlist places: a clip never sounds past its end. The second piece begins in the middle of
    // the held note, and a note is struck at its start or not at all.
    [Fact]
    public void A_note_that_is_held_over_the_split_of_a_clip_that_begins_again_ends_at_the_split()
    {
        string song = Restarting("at 1 for 4");
        Assert.Equal("1:0:1:60:96 2:0:1:62:96 3:0:4:64:96;tie=1000000 4:0:2:64:96;tie=1000000 4:2:1:65:96", Heard(song));

        (string? made, string? error) = TimelineClipEdits.Split(Edit(song), song, "clip", 0, 4, new SongEditContext(Spec, Edit, () => new ParseOptions()));

        Assert.Null(error);
        Assert.Equal("1:0:1:60:96 2:0:1:62:96 3:0:4:64:96 4:2:1:65:96", Heard(made!));
    }

    [Fact]
    public void Without_the_way_to_write_it_the_split_of_a_clip_that_begins_again_is_refused_and_nothing_changes()
    {
        string song = Restarting("at 1 for 4");

        (string? made, string? error) = TimelineClipEdits.Split(Edit(song), song, "clip", 0, 3);

        Assert.Null(made);
        Assert.Equal("\"clip\" begins again at every clip, so its second piece would play the start again. Split it in the Playlist.", error);
    }

    [Fact]
    public void A_clip_that_begins_again_and_that_no_instrument_plays_is_not_split()
    {
        string song = Head + "midi-clip clip at 1 for 4 {\n  placements restart\n  " + Tune + "\n}\n";

        (string? made, string? error) = TimelineClipEdits.Split(Edit(song), song, "clip", 0, 3, new SongEditContext(Spec, Edit, () => new ParseOptions()));

        Assert.Null(made);
        Assert.Equal("No instrument plays clip: connect one first.", error);
    }

    private const string Hangs = "notes 1:0:1:60:96 2:0:1:62:96 3:0:1:64:96 4:2:4:65:96";   // the last note hangs two beats over the end of a clip of four bars

    // Bob's reading: does the wish of part n land on part n, and is a clip that was not split left as it sounded?
    [Theory]
    [InlineData("at 9 for 4, 1 for 4", "at 9 for 4, 1 for 4", Tune, "clip", 0, 11)]     // the header is not in order of time: its first part is the later clip
    [InlineData("at 9 for 4, 1 for 4", "at 9 for 4, 1 for 4", Tune, "clip", 1, 3)]
    [InlineData("at 1 for 4, 9 for 4", "at 1 for 4, 9 for 4", Hangs, "clip", 1, 11)]
    [InlineData("at 1 for 4, 9 for 4", "at 1 for 4, 9 for 4", Hangs, "clip", 0, 3)]
    public void A_split_lands_on_the_clip_that_was_asked_and_leaves_the_others_as_they_sounded(string clipHeader, string leadHeader, string tune, string block, int part, int bar)
    {
        string song = Head + $"midi-clip clip {clipHeader} {{\n  placements restart\n  {tune}\n}}\n\nsynth lead {leadHeader} {{\n  from clip.notes -> notes\n}}\n";
        string before = Heard(song);

        (string? made, string? error) = TimelineClipEdits.Split(Edit(song), song, block, part, bar, new SongEditContext(Spec, Edit, () => new ParseOptions()));

        Assert.True(error is null && before == Heard(made!), $"{error}\nbefore: {before}\nafter:  {(made is null ? null : Heard(made))}\n{made}");
    }

    // The layout counts the clips of the block that is heard. Where the instrument lies at other bars than its notes, part n of the notes is not clip n of the line:
    // refused, with the way that works (a split of the instrument's own clip is a plain one and changes no note).
    [Theory]
    [InlineData(Tune, 1, 11)]
    [InlineData(Tune, 0, 3)]
    [InlineData(Hangs, 1, 11)]
    public void Notes_that_begin_again_under_an_instrument_at_other_bars_are_not_split_and_the_instrument_is(string tune, int part, int bar)
    {
        string song = Head + $"midi-clip clip at 1 for 4, 9 for 4 {{\n  placements restart\n  {tune}\n}}\n\nsynth lead at 1 for 16 {{\n  from clip.notes -> notes\n}}\n";
        string before = Heard(song);

        (string? made, string? error) = TimelineClipEdits.Split(Edit(song), song, "clip", part, bar, new SongEditContext(Spec, Edit, () => new ParseOptions()));

        Assert.Null(made);
        Assert.Equal("\"clip\" begins again at every clip, and \"lead\" plays it at other bars. Split the clip of \"lead\" instead.", error);
        (made, error) = TimelineClipEdits.Split(Edit(song), song, "lead", 0, bar, new SongEditContext(Spec, Edit, () => new ParseOptions()));
        Assert.Null(error);
        Assert.Equal(before, Heard(made!));
    }

    // Bob's second reading: the same bars in another order are other clips for the layout (it counts in the order of the header), and a block that plays the
    // notes through another block counts too.
    [Theory]
    [InlineData("at 9 for 4, 1 for 4", "synth lead at 1 for 4, 9 for 4 {\n  from clip.notes -> notes\n}\n", "lead", 0, 11)]
    [InlineData("at 1 for 4, 9 for 4", "transpose up {\n  from clip.notes -> notes\n  semitones 12\n}\n\nsynth lead at 1 for 16 {\n  from up.notes -> notes\n}\n", "lead", 0, 3)]
    public void Clips_in_another_order_or_behind_another_block_are_not_taken_for_the_same(string clipHeader, string rest, string named, int part, int bar)
    {
        string song = Head + $"midi-clip clip {clipHeader} {{\n  placements restart\n  {Tune}\n}}\n\n" + rest;

        (string? made, string? error) = TimelineClipEdits.Split(Edit(song), song, "clip", part, bar, new SongEditContext(Spec, Edit, () => new ParseOptions()));

        Assert.True(made is null, made);
        Assert.Equal($"\"clip\" begins again at every clip, and \"{named}\" plays it at other bars. Split the clip of \"{named}\" instead.", error);
    }

    // a midi-clip that already reads the pattern once for every clip (the form a first split leaves): the second split counts its clips
    [Theory]
    [InlineData(3, 2)]
    [InlineData(3, 11)]
    [InlineData(11, 3)]
    public void A_second_split_of_what_a_first_split_made_changes_no_note_either(int firstBar, int secondBar)
    {
        string song = Restarting("at 1 for 4, 9 for 4");
        string before = Heard(song);
        string once = TimelineClipEdits.Split(Edit(song), song, "clip", firstBar < 9 ? 0 : 1, firstBar, new SongEditContext(Spec, Edit, () => new ParseOptions())).Text!;
        AmpleDocument doc = Edit(once);
        BlockNode lead = doc.Blocks.First(b => b.Name == "lead");
        string holder = lead.Froms.First(f => !f.Disabled && f.Input == "notes").Block;
        BlockNode held = doc.Blocks.First(b => b.Name == holder);
        int part = held.Parts.FindIndex(p => p.At < secondBar && secondBar < p.At + p.Length);

        (string? made, string? error) = TimelineClipEdits.Split(doc, once, holder, part, secondBar, new SongEditContext(Spec, Edit, () => new ParseOptions()));

        Assert.True(error is null && before == Heard(made!), $"{error}\nholder {holder} part {part}\nbefore: {before}\nafter:  {(made is null ? null : Heard(made))}\n{once}\n----\n{made}");
    }
}
