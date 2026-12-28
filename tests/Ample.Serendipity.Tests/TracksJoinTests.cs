using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>Clips on the tracks that touch become one clip.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class TracksJoinTests
{
    private static readonly string[] SynthAndDrums = ["a", "d"];

    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\n"
        + "midi-clip n at 1 for 12 {\n  notes 1:0:1:60:90\n}\nsynth a at 1 for 2, 3 for 2, 9 for 2 {\n  from n.notes -> notes\n}\n"
        + "drums d at 1 for 8 {\n  pattern kick:x...x...x...x...\n  patterns \"{ fill: snare:x.x.x.x.x.x.x.x.x.x.x.x.x.x.x.x. }\"\n  song main*2 main*2 fill*2 fill*1 fill*1\n}\n"
        + "sequencer band at 1 for 8 {\n  sequence {\n    sequencer 1\n    channel low bass\n    pattern a bars=2\n      low 1:0:1:33:110\n    playlist\n"
        + "      clip a track=3 at=1 for=2\n      clip a track=3 at=3 for=2\n      clip a track=3 at=5 for=1\n      clip a track=3 at=6 for=2\n  }\n}\n"
        + "mixer mix {\n  from a.audio -> audio1\n  from d.audio -> audio2\n  from band.audio -> audio3\n}\nmaster out {\n  from mix.audio -> audio\n}\n";

    [Fact]
    public async Task Each_row_that_touches_becomes_one_clip_and_Undo_brings_them_back()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-tracksjoin-" + Guid.NewGuid().ToString("N"));
        using (StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder))
        {
            WpfThread.Run(() =>
            {
                SongDocument document = new(session, session.FirstSong, Song);
                try
                {
                    Joins(document);
                    if (document.Text != Song) document.Undo();
                    Assert.Equal(Song, document.Text);
                    Colours(document);
                }
                finally
                {
                    document.Close();
                }
            });
        }

        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    private static void Colours(SongDocument document)
    {
        IReadOnlyList<ColourChoice> all = NameColourWindow.BlockColours;
        IReadOnlyList<TrackClip> clips = document.TracksNow();
        Assert.True(document.ColourClips(clips, i => all[i]));   // the sound of a, the drums and the pattern of the sequencer
        Assert.Equal([all[0].Value, all[1].Value], SynthAndDrums.Select(document.TintNow));
        Assert.Contains($"color={BlockTints.Hex(all[2].Colour)}", document.Text, StringComparison.OrdinalIgnoreCase);
        document.Undo();
        Assert.Equal(Song, document.Text);

        Assert.False(document.ColourClips(clips, _ => null));   // none of them has a colour of its own
        Assert.True(document.ColourClips([.. clips.Where(c => c.Block == "a")], _ => all[4]));
        Assert.Equal((all[4].Value, null), (document.TintNow("a"), document.TintNow("d")));
        Assert.True(document.ColourClips(clips, _ => null));
        Assert.Null(document.TintNow("a"));
    }

    private static void Joins(SongDocument document)
    {
        List<string> said = [];
        document.StatusChanged += said.Add;
        string[] Spans(string block) => [.. document.TracksNow().Where(c => c.Block == block).OrderBy(c => c.At).Select(c => $"{c.Name} {c.At}-{c.Span}")];
        IReadOnlyList<TrackClip> Of(string block) => [.. document.TracksNow().Where(c => c.Block == block)];

        Assert.True(document.JoinClips(Of("a")), document.Text);
        Assert.Contains("synth a at 1 for 4, 9 for 2", document.Text, StringComparison.Ordinal);
        document.Undo();
        Assert.Equal(Song, document.Text);

        string drums = string.Join(", ", Spans("d"));
        Assert.True(document.JoinClips(Of("d")), drums);
        Assert.Equal([4.0, 4.0], Of("d").OrderBy(c => c.At).Select(c => c.Span));
        document.Undo();
        Assert.Equal(Song, document.Text);

        // the third clip ends in the middle of its pattern, so the fourth would go on instead of beginning again
        Assert.False(document.JoinClips(Of("band")));
        Assert.Equal(Song, document.Text);
        Assert.True(document.JoinClips([.. Of("band").Where(c => c.At < 6)]), string.Join(" / ", said) + string.Join(", ", Spans("band")));
        Assert.Equal(["1-5", "6-2"], Of("band").OrderBy(c => c.At).Select(c => $"{c.At}-{c.Span}"));

        Assert.False(document.JoinClips([.. Of("a").Where(c => c.At != 3)]));   // they do not touch
    }
}
