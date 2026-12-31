using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The small drawings of the notes in the rack and the Playlist (AMPLE Metal). A view asks for one while it draws and gets what is known; what is not known yet is worked out in the
/// background, a block at a time, and the views draw again when it is there. Notes that a pipeline makes are made as the build makes them.
/// </summary>
public sealed partial class SongDocument
{
    private readonly Dictionary<string, NoteArt?> noteArts = new(StringComparer.Ordinal);
    private readonly HashSet<string> noteArtsAsked = new(StringComparer.Ordinal);
    private readonly Queue<string> noteArtsWaiting = new();
    private AmpleDocument? noteArtsOf;
    private bool noteArtsBusy;

    /// <summary>Gets a value indicating whether drawings of notes are still being made.</summary>
    internal bool NoteArtsBusy => noteArtsBusy;

    /// <summary>Whether the notes of a block were looked at in the song as it is now.</summary>
    /// <param name="block">The block.</param>
    /// <returns>False while its drawing is being made.</returns>
    internal bool NoteArtKnown(string block) => ReferenceEquals(noteArtsOf, Parsed) && noteArts.ContainsKey(block) && !noteArtsWaiting.Contains(block);

    /// <summary>Gives the drawing of the notes a block plays, or null when it has none or it is not known yet.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The drawing; of the song before the last change until the new one is there.</returns>
    internal NoteArt? NoteArtOf(string block)
    {
        if (Parsed is not { } doc) return null;
        if (!ReferenceEquals(noteArtsOf, doc))
        {
            noteArtsOf = doc;
            noteArtsAsked.Clear();
            noteArtsWaiting.Clear();
        }

        if (noteArtsAsked.Add(block))
        {
            noteArtsWaiting.Enqueue(block);
            if (!noteArtsBusy) _ = MakeNoteArtsAsync();
        }

        return noteArts.GetValueOrDefault(block);
    }

    private async Task MakeNoteArtsAsync()
    {
        noteArtsBusy = true;
        try
        {
            await Task.Delay(PictureRun ? 1 : 150);   // typing goes first
            AmpleDocument? madeOf = null;
            IReadOnlyDictionary<string, string>? pipelines = null;   // what the pipelines of that song make, read once for all its clips
            while (noteArtsWaiting.TryDequeue(out string? block))
            {
                if (noteArtsOf is not { } doc) return;
                string text = string.Join('\n', doc.Lines);
                SpecData spec = doc.Spec ?? session.Spec;
                ParseOptions options = session.NoteOptions();
                if (!ReferenceEquals(madeOf, doc)) (madeOf, pipelines) = (doc, null);
                (NoteArt? made, pipelines) = await Task.Run(() => MakeNoteArt(doc, () => NoteBake.MadeAll(text, spec, options), pipelines, block));
                if (!ReferenceEquals(noteArtsOf, doc)) continue;
                noteArts[block] = made;
                if (noteArtsWaiting.Count % 8 != 0) continue;
                playlist.InvalidateVisual();
                tracksView?.InvalidateVisual();
                timeline.InvalidateVisual();
                (RackHost.Content as SongRackPanel)?.View.InvalidateVisual();
            }
        }
        finally
        {
            noteArtsBusy = false;
        }
    }

    private static bool PictureRun => Environment.GetCommandLineArgs().Contains("--shot", StringComparer.Ordinal);

    /// <summary>Makes the drawing of the notes of a block.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="pipelines">Works out what the pipelines of the song make.</param>
    /// <param name="had">What they make when that is known.</param>
    /// <param name="name">The block.</param>
    /// <returns>The drawing, or null without notes, and what the pipelines make when that is known now.</returns>
    internal static (NoteArt? Art, IReadOnlyDictionary<string, string>? Made) MakeNoteArt(
        AmpleDocument doc, Func<IReadOnlyDictionary<string, string>> pipelines, IReadOnlyDictionary<string, string>? had, string name)
    {
        if (doc.Blocks.FirstOrDefault(b => b.Name == name) is not { } block) return (null, had);
        if (block.Type == "drums") return (From(NoteArt.OfDrums(block, doc.Project), block, ClipPlaces.Restarts(block)), had);
        if (NoteArt.ClipOf(doc, block) is not { } clip) return (null, had);
        string own = clip.Parameters.LastOrDefault(p => p.Name == "notes")?.Value.Trim().Trim('"') ?? string.Empty;
        string loop = Comments.WithoutTrailing(clip.Parameters.LastOrDefault(p => p.Name == "loop")?.Value ?? string.Empty).Trim().Trim('"');
        bool plain = own.Length > 0 && !NotePipeline.IsExpression(own);   // the notes of a pipeline, a melody or chords have the repeats and the later clips already
        // a list that goes round does so first, after its last bar with a note, and then its first bars are hidden: all of it is drawn, turned by that many bars
        bool round = plain && loop is not ("" or "off"), again = plain && clip.Parts.Count > 1 && ClipPlaces.Restarts(clip);
        string? notes = round ? own : own.Length == 0 ? RollBake.WrittenNotes(doc, clip.Name)?.Text
            : NotePipeline.IsExpression(own) ? (had ??= pipelines()).GetValueOrDefault(clip.Name) : ClipWindow.Seen(doc.Project, clip)?.Trim().Trim('"');
        NoteArt? art = NoteArt.OfNotes(notes ?? string.Empty, round ? 0 : NoteArt.WrittenBars(clip), SongPlaces.BeatsOf(doc.Project, clip));
        if (round) art = art?.Turned(ClipWindow.Hidden(clip));
        art = From(art, clip.Parts.Count > 0 ? clip : block, again) is { } made
            ? made with { Once = loop is "" or "off" || NotePipeline.IsExpression(own) } : null;
        return (art is null || ReferenceEquals(clip, block) ? art : art with { Placed = [.. clip.Parts.Select(p => ((double)p.At, (double)p.Length))] }, had);
    }

    // notes that begin again at every clip (placements restart) have no first bar in the song
    private static NoteArt? From(NoteArt? art, BlockNode placed, bool again) => art is null || again || placed.Parts.Count == 0 ? art : art with { First = placed.Parts.Min(p => (double)p.At) };
}
