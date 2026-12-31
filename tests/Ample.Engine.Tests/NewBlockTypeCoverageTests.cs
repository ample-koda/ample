using System.Text.RegularExpressions;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>
/// A block type is named in many tables that no compiler ties together. The tracker is the sister of the sequencer (files, lanes, a live twin, an editor), so a line that names the
/// sequencer names the tracker close by, or stands here with the reason why it is not about the tracker. The twin for the browser: web/lib/test/new-block-type.test.mjs.
/// </summary>
public sealed partial class NewBlockTypeCoverageTests
{
    /// <summary>How many lines above and below count as close by.</summary>
    private const int Near = 4;

    // the file, how many lines of it name the sequencer alone, and why the tracker does not belong there
    private static readonly Dictionary<string, (int Lines, string Why)> Alone = new(StringComparer.Ordinal)
    {
        ["src/Ample.Audio/Engine/BlockPreflight.cs"] = (1, "its lanes name channels of a sequence; those of a tracker are checked by TrackerPreflight"),
        ["src/Ample.Audio/Engine/GainCurve.cs"] = (1, "the tracker does its own curves on gain, pan and channels (TrackerNear)"),
        ["src/Ample.Audio/Engine/NoteTools.cs"] = (2, "reads the notes of a sequence; those of a tracker come from TrackerFromSong and TrackerNoteList"),
        ["src/Ample.Audio/Engine/Sequencer.cs"] = (2, "the renderer of the sequencer itself"),
        ["src/Ample.Audio/Engine/Sequencer.Twin.cs"] = (1, "the renderer of the sequencer itself"),
        ["src/Ample.Audio/Streaming/SequencerStream.cs"] = (1, "the live twin of the sequencer itself"),
        ["src/Ample.Audio/Streaming/StreamingInstruments.cs"] = (
            3, "two branches of the sequencer, each with the one of the tracker a few lines further; and the tone of a channel under the keys, which is TrackerKeys for a tracker"),
        ["src/Ample.Engine/Engine/BuildEngine.cs"] = (6,
            "the ties of its gm channels, the files of a sequence in its key, old levels that were cut off, and words that came later (placements, swing, bends): a tracker is ample 4 only"),
        ["src/Ample.Language/BlockUnits.cs"] = (1, "the units of the sequencer; the tracker has its own entry"),
        ["src/Ample.Language/CurveParameters.cs"] = (1, "a generated table in alphabetical order; the tracker has its own row"),
        ["src/Ample.Language/Fine.cs"] = (1, "the decimals of the swing: a tracker has none"),
        ["src/Ample.Language/MathReading.cs"] = (1, "blocks with a math word: a tracker always has the exact mathematics"),
        ["src/Ample.Language/Parser.cs"] = (1, "the old bends of a sequence in a file: a tracker is ample 4 only"),
        ["src/Ample.Language/SequencerMeter.cs"] = (1, "the old reading of the beats of a sequencer: a tracker is ample 4 only"),
        ["src/Ample.Language/SongEdits/EmbeddedSequence.Rack.cs"] = (1, "the rack that a sound makes: a new sequencer or a new beat"),
        ["src/Ample.Language/SongEdits/SequenceSplit.cs"] = (2, "takes the channels of a sequence apart into sequences"),
        ["src/Ample.Language/TiedBends.cs"] = (
            4, "the bends of the notes of a sequence, a tracker bends with effects; and what an ample 3 song does with them, where a tracker cannot be"),
        ["src/Ample.Serendipity/BlockActivity.cs"] = (1, "the tracker is with the instruments of the same table"),
        ["src/Ample.Serendipity/ChannelRackSong.cs"] = (3, "the channels of a sequence are rows of the rack; a tracker is one row and opens in its own editor"),
        ["src/Ample.Serendipity/MainWindow.StepLoop.cs"] = (1, "loops a pattern of a sequence; a tracker loops its own patterns"),
        ["src/Ample.Audio/Engine/BlockPreflight.Readers.cs"] = (1, "the text of a sequence; a tracker has a check of its own (TrackerPreflight)"),
        ["src/Ample.Audio/Engine/SfzOffsets.cs"] = (1, "the text of a sequence file, for the SFZ files it names; a tracker plays none"),
        ["src/Ample.Language/SfzKeys.cs"] = (3, "the SFZ files a channel of a sequence names; a tracker plays none"),
        ["src/Ample.Language/TiedNotes.cs"] = (1, "the ties of a gm channel of a sequence; a tracker writes its notes without numbers and joins them itself"),
        ["src/Ample.Audio/Engine/SoundChanges.cs"] = (1, "the same ties in the list of changes"),
        ["src/Ample.Language/GapNotes.cs"] = (3, "a sequence played on in a bar without a clip up to ample 3; a tracker asks its bars itself and was silent there"),
        ["src/Ample.Language/ToneLevel.cs"] = (1, "the built-in tones of a sequence; a tracker has none"),
        ["src/Ample.Serendipity/PatternChoice.cs"] = (2, "the pattern that is chosen in the rack or in the sequencer; a tracker plays its own patterns"),
        ["src/Ample.Serendipity/PlaylistDetailRows.cs"] = (1, "the rows of a sequence; those of a tracker come next"),
        ["src/Ample.Serendipity/RollTarget.cs"] = (1, "a sequence has no notes input; for a tracker the roll shows the clip that feeds it, as for an instrument"),
        ["src/Ample.Serendipity/SequencerSongs.cs"] = (1, "the songs that use a sequence"),
        ["src/Ample.Serendipity/SequencerView.cs"] = (1, "the editor of the sequencer itself"),
        ["src/Ample.Serendipity/SongDocument.EditorMenu.cs"] = (1, "opens the editor of the sequencer; the menu of a tracker is in SongDocument.Tracker.cs"),
        ["src/Ample.Serendipity/SongDocument.Files.cs"] = (1, "an edit of the file of a sequence"),
        ["src/Ample.Serendipity/SongDocument.Rack.cs"] = (12, "the channel rack: the blocks whose steps and notes it shows; a tracker is one row"),
        ["src/Ample.Serendipity/SongDocument.Tracks.cs"] = (2, "the clips and patterns of a sequence in the Playlist; a tracker is one clip and has its patterns in its own editor"),
        ["src/Ample.Serendipity/TrackModel.cs"] = (1, "the patterns of a sequence as clips of their own; a tracker is one clip"),
        ["src/Ample.Serendipity/PatternList.cs"] = (1, "the patterns of a sequence in the list; a tracker is one row and has its patterns in its own editor"),
        ["src/Ample.Serendipity/PatternPlace.cs"] = (1, "where a pattern of a sequence plays; the editor of the tracker reads its own order"),
        ["src/Ample.Server/AiService.cs"] = (1, "problems of a sequence in a proposal; those of a tracker come from the check of the song"),
    };

    [GeneratedRegex("\"sequencer\"")]
    private static partial Regex Sequencer();

    [Fact]
    public void Where_the_sequencer_is_named_the_tracker_is_too()
    {
        Dictionary<string, List<int>> found = new(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(Path.Combine(RepoRoot.Folder, "src"), "*.cs", SearchOption.AllDirectories))
        {
            string name = Path.GetRelativePath(RepoRoot.Folder, file).Replace('\\', '/');
            if (name.Contains("/obj/", StringComparison.Ordinal) || name.Contains("/bin/", StringComparison.Ordinal)) continue;
            if (AloneIn(File.ReadAllLines(file)) is { Count: > 0 } lines) found[name] = lines;
        }

        Assert.NotEmpty(found);
        List<string> wrong = [];
        foreach ((string file, List<int> lines) in found)
        {
            int allowed = Alone.TryGetValue(file, out (int Lines, string Why) known) ? known.Lines : 0;
            if (lines.Count > allowed) wrong.Add($"{file}: \"sequencer\" without the tracker close by at line {string.Join(", ", lines)} ({allowed} allowed)");
        }

        foreach ((string file, (int allowed, _)) in Alone)
        {
            int now = found.TryGetValue(file, out List<int>? lines) ? lines.Count : 0;
            if (now < allowed) wrong.Add($"{file}: {allowed} allowed and {now} found: lower the number");
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public void A_line_far_from_the_tracker_is_found_and_a_comment_is_not()
    {
        Assert.Equal([1], AloneIn(["case \"sequencer\":", "", "", "", "", "case \"tracker\":"]));
        Assert.Empty(AloneIn(["case \"sequencer\":", "", "", "", "case \"tracker\":"]));
        Assert.Empty(AloneIn(["    // a \"sequencer\""]));
    }

    private static List<int> AloneIn(string[] lines)
    {
        List<int> alone = [];
        for (int i = 0; i < lines.Length; i++)
        {
            if (!Sequencer().IsMatch(lines[i]) || lines[i].TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
            bool near = false;
            for (int at = Math.Max(0, i - Near); at <= Math.Min(lines.Length - 1, i + Near); at++) near |= lines[at].Contains("tracker", StringComparison.OrdinalIgnoreCase);
            if (!near) alone.Add(i + 1);
        }

        return alone;
    }
}
