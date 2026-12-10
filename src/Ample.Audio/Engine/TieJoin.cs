using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// When the piece of a tied note goes on with the piece before it: the earlier piece ends within <see cref="Frames"/> frames of where the later one starts.
/// A piece that starts off the frame grid rounds its start and its length apart, so it can end a frame before the bar line. One rule for every instrument
/// (JavaScript twins: <c>tieContinues</c> and <c>tiesRestrike</c> in web/lib/note-frames.mjs).
/// </summary>
internal static class TieJoin
{
    /// <summary>The frames an end and a start may differ by.</summary>
    internal const int Frames = 2;

    /// <summary>The word of <c>ties</c> that keeps the join of 0.1.32 (only on the exact frame); the migration writes it into a synth.</summary>
    internal const string Legacy = AmpleVersions.LegacyTies;

    /// <summary>True when a piece that ends at <paramref name="end"/> goes on with a tied piece that starts at <paramref name="start"/>.</summary>
    internal static bool Continues(long end, long start) => Math.Abs(end - start) <= Frames;

    /// <summary>True when a piece that ends at <paramref name="end"/> goes on with one that starts at <paramref name="start"/>, within <paramref name="frames"/>.</summary>
    internal static bool Continues(long end, long start, int frames) => Math.Abs(end - start) <= frames;

    /// <summary>
    /// True when a voice that sounds up to <paramref name="end"/> takes a slide that starts at <paramref name="start"/> (not before the voice): the voice
    /// still sounds there, or the slide is a tied piece that starts within <paramref name="frames"/> of the end (the piece before it ended a frame early).
    /// </summary>
    internal static bool Reaches(long end, long start, bool tied, int frames) => end >= start || (tied && start - end <= frames);

    /// <summary>
    /// The frames the synth (voices and tied slides) allows between pieces: <see cref="Frames"/> in ample 2, 0 (the exact frame, as 0.1.32) for an ample 1 block
    /// or a block that says <c>ties ample-legacy-v0.1.32</c> or <c>ties restrike</c>. One rule for the build, the streaming twin and the segment planner.
    /// </summary>
    internal static int FramesOf(string? ties, int blockVersion)
    {
        string word = (ties ?? string.Empty).Trim().Trim('"');
        return word is Legacy or "restrike" || (word.Length == 0 && blockVersion < 2) ? 0 : Frames;
    }

    /// <summary>
    /// The frames of <see cref="FramesOf(string?, int)"/> for a block of a song of <paramref name="songVersion"/>: its own <c>ties</c> word (never the template
    /// default, which would make an ample 1 block read as ample 2) and its own version (a module block keeps its file's). The build, the streaming twin and
    /// the segment planner all ask this.
    /// </summary>
    internal static int BlockFrames(BlockNode block, int songVersion) =>
        FramesOf(block.Parameters.FirstOrDefault(p => p.Name == "ties")?.Value, AmpleVersions.OfBlock(block, songVersion));

    /// <summary>The frames of <see cref="BlockFrames(BlockNode, int)"/> for a block as it is rendered.</summary>
    internal static int FramesOf(RenderRequest r) => BlockFrames(r.Block, r.AmpleVersion);

    /// <summary>
    /// True when the block strikes every piece of a tied note again: it says <c>ties restrike</c>, or it is an ample 1 block that does not say <c>ties</c>
    /// (the sound of 0.1.32; the upgrade step writes the word, this covers a request made without the steps). One rule for the sampler and the piano.
    /// </summary>
    internal static bool Restrikes(RenderRequest r)
    {
        Parameter? ties = r.Block.Parameters.FirstOrDefault(p => p.Name == "ties");
        return ties is not null ? ties.Value.Trim().Trim('"') == "restrike" : AmpleVersions.OfBlock(r.Block, r.AmpleVersion) < 2;
    }

    /// <summary>
    /// For each piece in play order, the index of the piece it goes on with (the first piece of its note), or -1 when it is struck:
    /// a tied piece goes on with the open note of the same pitch and channel that ends where it starts (JavaScript twin: <c>joinTiedNotes</c>).
    /// </summary>
    internal static int[] Heads(IReadOnlyList<(long Start, long End, int Pitch, bool Tied, int Channel)> pieces)
    {
        int[] heads = new int[pieces.Count];
        Dictionary<(int Channel, int Pitch), (long End, int Head)> open = [];
        for (int i = 0; i < pieces.Count; i++)
        {
            (long start, long end, int pitch, bool tied, int channel) = pieces[i];
            heads[i] = tied && open.TryGetValue((channel, pitch), out (long End, int Head) before) && Continues(before.End, start) ? before.Head : -1;
            open[(channel, pitch)] = (end, heads[i] >= 0 ? heads[i] : i);
        }

        return heads;
    }
}
