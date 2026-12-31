using Ample.Audio.Engine;
using Ample.Language;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity;

/// <summary>What the on-screen keyboard (todo K1) needs of a song: the block it plays, the sound of its notes, and a take written into the chosen clip.</summary>
public sealed partial class SongDocument
{
    /// <summary>Gets the General MIDI sounds of the project (the own sound of the keyboard, as the piano roll plays its keys).</summary>
    public GmNoteSounds NoteSounds => session.NoteSounds;

    /// <summary>
    /// Writes a take into the song as one change that Undo takes back: into the chosen block when it is a midi-clip that fits, else into new clips, the melody and
    /// the drums each in their own.
    /// </summary>
    /// <param name="parts">What is kept.</param>
    /// <param name="replace">Whether the notes in the bars of the take make room for it.</param>
    /// <param name="bendRange">The semitones of the wheel at its end.</param>
    /// <param name="before">What the same take wrote before, or null.</param>
    /// <param name="sounds">What sounded, so the clips get it in the same change; null for the clips only.</param>
    /// <param name="knobs">The knobs that were turned, in the same change; null for none.</param>
    /// <param name="chosen">The chosen block when Keep was pressed; null for the one that is chosen now.</param>
    /// <param name="looked">Whether the files that this project has already were looked at just now, beside the window.</param>
    /// <returns>What was written; no text when the song refused it.</returns>
    internal TakeWritten KeepTake(
        IReadOnlyList<KeptPart> parts, bool replace, double bendRange, IReadOnlyList<WrittenClip>? before, TakeSounds? sounds, KeptKnobs? knobs = null, string? chosen = null, bool looked = false)
    {
        TakeWritten written = new(null, "The song is read-only.", [], []);
        string was = editor.Text;
        // the files first, all of them or none; then the one change of the text
        (IReadOnlyList<BlockFileCopy> copies, IReadOnlyList<BlockFileUse> uses) = sounds is null || editor.IsReadOnly ? ([], []) : Takes.FilesOf(session.Parse(was), parts, before, sounds);
        if (looked) uses = [];
        (IReadOnlyList<string> made, string? error) = copies.Count + uses.Count == 0 ? ([], null) : MidiLive.TakeFiles.Write(copies, uses, ProjectRoot);
        if (error is not null) return written with { Error = error };
        ApplyEdit(
            (_, text) =>
            {
                written = Takes.Write(text, parts, chosen ?? ChosenBlock, replace, bendRange, before, sounds);
                if (knobs is not null) written = knobs.Into(written, text, new SongEditContext(session.Spec, session.Parse, session.NoteOptions), sounds, parts.Count == 0);
                if (written is { Text: { } next, Clips.Count: > 0 }) ShowAdded(text, next, written.Clips[0].Clip);
                return (written.Text, written.Error);
            },
            parts.Count > 0 ? $"Recorded {parts.Sum(p => p.Notes.Count)} notes from the keyboard." : "Recorded knob moves.");
        if (editor.Text == was) BlockFileScan.TakeBack(made);
        else if (made.Count > 0) FilesCame(copies);
        return written;
    }

    /// <summary>Gets a value indicating whether files can be copied into the project of this song: not when it is on a server.</summary>
    internal bool TakesFiles => session.Upstream is null;

    /// <summary>The files that the instruments of a take need: those this project does not have, and those it has already.</summary>
    /// <param name="parts">What is kept.</param>
    /// <param name="before">What the same take wrote before, or null.</param>
    /// <param name="sounds">What sounded.</param>
    /// <returns>The files.</returns>
    internal (IReadOnlyList<BlockFileCopy> Copies, IReadOnlyList<BlockFileUse> Uses) FilesOfTake(IReadOnlyList<KeptPart> parts, IReadOnlyList<WrittenClip>? before, TakeSounds sounds) =>
        !editor.IsReadOnly && Parsed is { } doc ? Takes.FilesOf(doc, parts, before, sounds) : ([], []);

    /// <summary>Notes in the history of the project that files came with a take. Undo takes the text back; the files stay, as after a paste.</summary>
    /// <param name="copies">The files.</param>
    internal void FilesCame(IReadOnlyList<BlockFileCopy> copies) => session.RecordProject($"Copied {BlockFileScan.Count(copies)} with a take");

    /// <summary>The parts of a take as they go into the song: the pads in two where two sounds were heard.</summary>
    /// <param name="parts">What is kept.</param>
    /// <param name="sounds">What sounded, or null for the clips only.</param>
    /// <returns>The parts.</returns>
    internal IReadOnlyList<KeptPart> PartsOfTake(IReadOnlyList<KeptPart> parts, TakeSounds? sounds) => Parsed is { } doc ? TakeWriter.Split(doc, parts, sounds) : parts;

    /// <summary>What keeping the parts of a take does.</summary>
    /// <param name="parts">What is kept.</param>
    /// <param name="before">What the same take wrote before, or null.</param>
    /// <param name="sounds">What sounded.</param>
    /// <returns>The clip (null for a new one) and the plan of each part; empty while the song is not read yet.</returns>
    internal IReadOnlyList<(string? Clip, TakePlan Plan)> PlansOfTake(IReadOnlyList<KeptPart> parts, IReadOnlyList<WrittenClip>? before, TakeSounds sounds) =>
        Parsed is { } doc ? [.. parts.Select(p => Takes.PlanOf(doc, p, ChosenBlock, before, sounds))] : [];

    /// <summary>Why the parts of a take cannot be kept with their sound, or null when they can.</summary>
    /// <param name="parts">What is kept.</param>
    /// <param name="before">What the same take wrote before, or null.</param>
    /// <param name="sounds">What sounded.</param>
    /// <returns>The reason.</returns>
    internal string? StuckOnTake(IReadOnlyList<KeptPart> parts, IReadOnlyList<WrittenClip>? before, TakeSounds sounds) =>
        Parsed is { } doc ? Takes.StuckOn(doc, parts, ChosenBlock, before, sounds) : null;

    /// <summary>Gets what reads a text the way this song does: a song that is a sound set is read with it.</summary>
    internal Func<string, AmpleDocument> ParseText => session.Parse;

    /// <summary>The song as it is now, for a take that is played on it.</summary>
    /// <returns>The song.</returns>
    internal TakeOrigin AsOrigin() => new(Path, editor.Text, session.Parse);

    /// <summary>Another song of the project as it is on the disk, for a take of an earlier run of the Studio.</summary>
    /// <param name="path">The path in the project.</param>
    /// <returns>The song, or null when it cannot be read or lies outside the project.</returns>
    internal TakeOrigin? OriginOf(string path) => ProjectFileAccess.ReadText(ProjectRoot, path) is { } text ? new(System.IO.Path.Combine(ProjectRoot, path), text, session.Parse) : null;

    private TakeWriter Takes => new(session.Parse, session.Spec, session.NoteOptions) { ParseWith = session.ParseWith, ProjectRoot = session.ProjectRoot };

    /// <summary>The clip a part of a take would go into, or null when it gets a new one.</summary>
    /// <param name="part">The part.</param>
    /// <param name="before">What the take wrote before, or null.</param>
    /// <returns>The name of the clip.</returns>
    /// <param name="sounds">What sounded, or null for the clips only.</param>
    internal string? PlaceOfTake(KeptPart part, IReadOnlyList<WrittenClip>? before, TakeSounds? sounds) =>
        Parsed is { } doc ? TakeWriter.PlaceOf(doc, session.Spec, part, ChosenBlock, before, sounds) : null;

    /// <summary>Chooses the block before or after the chosen one, in the order of the song (a button of a controller).</summary>
    /// <param name="by">-1 or 1.</param>
    /// <returns>The block, or null when the song has none.</returns>
    public string? SelectNeighbour(int by)
    {
        List<string> names = [.. Parsed?.Blocks.Select(b => b.Name) ?? []];
        if (names.Count == 0) return null;
        int at = ChosenBlock is { } chosen ? names.IndexOf(chosen) : -1;
        string next = names[at < 0 ? (by < 0 ? names.Count - 1 : 0) : (((at + by) % names.Count) + names.Count) % names.Count];
        board.SelectBlock(next);
        return next;
    }
}
