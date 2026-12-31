using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Delete, Cut, Move and the start of a clip in the Studio: the clips that stay keep the notes they played (clip.arrange).</summary>
[Collection(WorkflowAlone.Name)]
public sealed class ArrangedClipsTests
{
    private const string Riff = "midi-clip riff {\n  notes 1:0:2:45:96 5:0:3:52:96 9:0:2:47:90\n}\n\n";

    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private static SongEditContext Context => new(Spec, t => Parser.Parse(t, Spec), () => new ParseOptions());

    private static string Song(string places, string sound = "", string riff = Riff) =>
        "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\n" + riff + "synth lead at " + places + " {\n" + sound
        + "  from riff.notes -> notes\n}\n\nmixer mix {\n  from lead.audio -> audio1\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";

    private const string Three = "1 for 4 as a, 5 for 4 as b, 9 for 4 as c";

    private static string Header(string text, string block) => text.Split('\n').First(l => l.Contains(" " + block + " ", StringComparison.Ordinal) && l.EndsWith('{'));

    private static string Notes(string text) => text.Split('\n').First(l => l.StartsWith("  notes ", StringComparison.Ordinal)).Trim();

    [Fact]
    public void The_first_clip_goes_and_the_others_keep_their_notes()
    {
        SongEditResult made = ArrangedClips.Without(Song(Three), Context, "lead", [0]);
        Assert.True(made.Ok, made.Error);
        Assert.Equal("synth lead at 5 for 4 as b, 9 for 4 as c {", Header(made.Text!, "lead"));
        Assert.Equal("notes 1:0:3:52:96 5:0:2:47:90", Notes(made.Text!));   // bar 5 of the song still plays 52, bar 9 still 47
        Assert.Null(made.Summary);
    }

    [Fact]
    public void Another_clip_goes_and_only_the_header_changes()
    {
        SongEditResult made = ArrangedClips.Without(Song(Three), Context, "lead", [1]);
        Assert.Equal(Song("1 for 4 as a, 9 for 4 as c"), made.Text);
        Assert.Null(made.Summary);
    }

    [Fact]
    public void Two_clips_that_go_together_are_one_change()
    {
        SongEditResult made = ArrangedClips.Without(Song(Three), Context, "lead", [1, 0]);
        Assert.Equal("synth lead at 9 for 4 as c {", Header(made.Text!, "lead"));
        Assert.Equal("notes 1:0:2:47:90", Notes(made.Text!));
    }

    // the Arrangement allows two clips over each other (L004)
    [Fact]
    public void The_first_clip_on_the_very_bars_of_another_one_leaves_that_one_its_notes_and_its_name()
    {
        SongEditResult made = ArrangedClips.With(Song(Three), Context, "lead", [new(0, 5, 4, true)]);
        Assert.True(made.Ok, made.Error);
        Assert.Equal("Bars 5 to 8 of a lie under b and are gone.", made.Summary);
        Assert.Equal("synth lead at 5 for 4 as a, 5 for 4 as b, 9 for 4 as c {", Header(made.Text!, "lead"));
        Assert.Equal("notes 1:0:3:52:96 5:0:2:47:90", Notes(made.Text!));
    }

    [Fact]
    public void The_first_clip_behind_the_others_keeps_its_number()
    {
        SongEditResult made = ArrangedClips.With(Song(Three), Context, "lead", [new(0, 13, 4, true)]);
        Assert.True(made.Ok, made.Error);
        Assert.Equal("synth lead at 13 for 4 as a, 5 for 4 as b, 9 for 4 as c {", Header(made.Text!, "lead"));
        Assert.Equal(["1:0:3:52:96", "5:0:2:47:90", "9:0:2:45:96"], Notes(made.Text!)["notes ".Length..].Split(' ').Order(StringComparer.Ordinal));
    }

    [Fact]
    public void All_clips_that_move_alike_leave_the_notes_as_they_are()
    {
        SongEditResult made = ArrangedClips.With(Song(Three), Context, "lead", [new(0, 5, 4, true), new(1, 9, 4, true), new(2, 13, 4, true)]);
        Assert.Equal(Song("5 for 4 as a, 9 for 4 as b, 13 for 4 as c"), made.Text);
        Assert.Null(made.Summary);
    }

    [Fact]
    public void A_later_clip_that_is_moved_takes_its_notes_along_and_keeps_its_number()
    {
        SongEditResult made = ArrangedClips.With(Song(Three), Context, "lead", [new(1, 13, 4, true)]);
        Assert.True(made.Ok, made.Error);
        Assert.Equal("synth lead at 1 for 4 as a, 13 for 4 as b, 9 for 4 as c {", Header(made.Text!, "lead"));
        Assert.Equal(["13:0:3:52:96", "1:0:2:45:96", "9:0:2:47:90"], Notes(made.Text!)["notes ".Length..].Split(' ').Order(StringComparer.Ordinal));
        Assert.Equal(Song(Three), ArrangedClips.With(made.Text!, Context, "lead", [new(1, 5, 4, true)]).Text);
    }

    [Fact]
    public void An_edge_that_is_dragged_only_changes_the_header()
    {
        Assert.Equal(Song("1 for 4 as a, 6 for 3 as b, 9 for 4 as c"), ArrangedClips.With(Song(Three), Context, "lead", [new(1, 6, 3)]).Text);
        Assert.Equal(Song("1 for 2 as a, 5 for 4 as b, 9 for 4 as c"), ArrangedClips.With(Song(Three), Context, "lead", [new(0, 1, 2)]).Text);
    }

    // the start of the first clip is an edge like any other: bar 3 keeps the notes of bar 3
    [Fact]
    public void The_start_of_the_first_clip_only_hides_bars()
    {
        string song = Song(Three, riff: Riff.Replace("5:0:3", "3:0:1:40:90 5:0:3", StringComparison.Ordinal));
        SongEditResult made = ArrangedClips.With(song, Context, "lead", [new(0, 3, 2)]);
        Assert.True(made.Ok, made.Error);
        Assert.Equal("synth lead at 3 for 2 as a, 5 for 4 as b, 9 for 4 as c {", Header(made.Text!, "lead"));
        // the notes stay in the text, and the clip hides its first two bars
        Assert.StartsWith("notes 1:0:2:45:96 3:0:1:40:90 5:0:3:52:96", Notes(made.Text!), StringComparison.Ordinal);
        Assert.Contains("\n  offset -2bars\n", made.Text!, StringComparison.Ordinal);
    }

    // the timing box: another start moves the clip, the new length is cut at the end
    [Fact]
    public void Another_start_and_length_move_the_clip_and_cut_its_end()
    {
        SongEditResult made = ArrangedClips.With(Song(Three), Context, "lead", [new(2, 17, 2, true)]);
        Assert.Equal("synth lead at 1 for 4 as a, 5 for 4 as b, 17 for 2 as c {", Header(made.Text!, "lead"));
        Assert.Contains("17:0:2:47:90", Notes(made.Text!), StringComparison.Ordinal);
    }

    // the notes and the instrument are chosen together: the edit of the instrument moves the clips of the notes, and the second edit finds them done
    [Fact]
    public void The_notes_and_the_instrument_move_together_once()
    {
        string song = Song(Three, riff: Riff.Replace("riff {", "riff at 1 for 4, 5 for 4, 9 for 4 {", StringComparison.Ordinal));
        IReadOnlyList<Part> seen = Context.Parse(song).Blocks.First(b => b.Name == "riff").Parts;
        SongEditResult first = ArrangedClips.With(song, Context, "lead", [new(1, 13, 4, true)]);
        Assert.True(first.Ok, first.Error);
        SongEditResult both = ArrangedClips.With(first.Text!, Context, "riff", [new(1, 13, 4, true)], seen);
        Assert.True(both.Ok, both.Error);
        Assert.Equal([(1, 4), (9, 4), (13, 4)], Context.Parse(both.Text!).Blocks.First(b => b.Name == "riff").Parts.Select(p => (p.At, p.Length)).Order());
        Assert.Equal(Notes(first.Text!), Notes(both.Text!));
    }

    [Fact]
    public void What_cannot_stay_is_said()
    {
        SongEditResult made = ArrangedClips.Without(Song(Three, "  cutoff auto(1:200, 8:900)\n"), Context, "lead", [0]);
        Assert.Equal("The curve of lead (cutoff) counts from the first clip: it now begins at bar 5.", made.Summary);
    }

    [Fact]
    public void A_clip_that_went_along_is_not_taken_for_another_one()
    {
        IReadOnlyList<Part> seen = Context.Parse(Song(Three)).Blocks.First(b => b.Name == "lead").Parts;
        string now = Song("5 for 4 as b, 9 for 4 as c");
        Assert.Equal(now, ArrangedClips.Without(now, Context, "lead", [0], seen).Text);
        Assert.Equal(Song("5 for 4 as b"), ArrangedClips.Without(now, Context, "lead", [2], seen).Text);
        Assert.False(ArrangedClips.Without(now, Context, "gone", [0], seen).Ok);
    }

    [Fact]
    public async Task The_song_does_it_in_one_step_and_says_it_in_the_status_line()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-arranged-" + Guid.NewGuid().ToString("N"));
        using (StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder))
        {
            WpfThread.Run(() =>
            {
                string song = Song(Three, "  cutoff auto(1:200, 8:900)\n");
                SongDocument document = new(session, session.FirstSong, song);
                try
                {
                    MovesAndSays(document, song);
                }
                finally
                {
                    document.Close();
                }
            });
        }

        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    private static void MovesAndSays(SongDocument document, string song)
    {
        List<string> said = [];
        document.StatusChanged += said.Add;
        TrackClip[] clips = [.. document.TracksNow().Where(c => c.Block == "lead" && c.Curve is null).OrderBy(c => c.At)];
        Assert.Equal(3, clips.Length);

        // all of them together: one after the other, the first would have taken the notes of the others apart
        Assert.True(document.MoveClips([.. clips.Select(c => new ClipGoes(c, c.At + 4, c.Track))], copy: false), string.Join(" / ", said));
        Assert.Equal("synth lead at 5 for 4 as a, 9 for 4 as b, 13 for 4 as c {", Header(document.Text, "lead"));
        Assert.Equal("notes 1:0:2:45:96 5:0:3:52:96 9:0:2:47:90", Notes(document.Text));
        document.Undo();
        Assert.Equal(song, document.Text);

        // the first alone: the others keep their notes, the line says what the curve does, and one Undo brings the text back
        Assert.True(document.MoveClips([new ClipGoes(clips[0], 13, clips[0].Track)], copy: false), string.Join(" / ", said));
        Assert.Contains("1:0:3:52:96", Notes(document.Text), StringComparison.Ordinal);
        Assert.StartsWith("Moved 1 clip. ", said[^1], StringComparison.Ordinal);
        Assert.Contains("The curve of lead (cutoff)", said[^1], StringComparison.Ordinal);
        document.Undo();
        Assert.Equal(song, document.Text);

        // a later one alone takes its notes along
        Assert.True(document.MoveClips([new ClipGoes(clips[2], 17, clips[2].Track)], copy: false), string.Join(" / ", said));
        Assert.Contains("17:0:2:47:90", Notes(document.Text), StringComparison.Ordinal);
        document.Undo();
        Assert.Equal(song, document.Text);
    }
}
