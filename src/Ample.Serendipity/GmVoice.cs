using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The General MIDI instrument a block of the piano roll sounds with: the soundfont, bank and program of the <c>gm</c> block that plays its notes (or of the block itself), and
/// whether it is the drum channel (10, a drum kit). The roll uses it to let a key or a drawn note sound with the real instrument (as the AMPLE Jam of the web does).
/// </summary>
/// <param name="File">The soundfont (a project path or a pack, for example <c>pack:musescore-general</c>).</param>
/// <param name="Bank">The bank.</param>
/// <param name="Program">The program (0-127).</param>
/// <param name="Drum">Whether the notes are drum hits (channel 10).</param>
public sealed record GmVoice(string File, int Bank, int Program, bool Drum)
{
    /// <summary>The soundfont a gm block uses when it names none in the song (its template default is a project path; the pack is what a new project has).</summary>
    public const string DefaultFile = "pack:musescore-general";

    /// <summary>Gets the key of the voice and a pitch in the cache of rendered notes.</summary>
    /// <param name="pitch">The pitch.</param>
    /// <returns>The key.</returns>
    public string KeyOf(int pitch) => string.Create(CultureInfo.InvariantCulture, $"{File}|{(Drum ? "kit" : $"{Bank}:{Program}")}|{pitch}");

    /// <summary>Finds the voice of a block: the block itself when it is a gm block, else the first gm (or midi-render) block that reads its notes.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block of the roll.</param>
    /// <returns>The voice, or null when no General MIDI instrument plays the block.</returns>
    public static GmVoice? For(AmpleDocument? doc, string? block)
    {
        if (doc is null || block is null) return null;
        BlockNode? own = doc.Blocks.FirstOrDefault(b => b.Name == block);
        if (own is null) return null;
        if (own.Type == "gm") return Of(own);
        BlockNode? player = doc.Blocks.FirstOrDefault(b => b.Type is "gm" or "midi-render" && b.Froms.Any(f => f.Block == block));
        return player is null ? null : Of(player);
    }

    private static GmVoice Of(BlockNode gm)
    {
        string Value(string name) => gm.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? string.Empty;
        string file = Value("file");
        int Number(string name, int fallback, int max) => int.TryParse(Value(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= 0 && n <= max ? n : fallback;
        bool drum = Number("channel", -1, 15) == 9;
        bool render = gm.Type == "midi-render";   // a MIDI file block chooses its programs per track: the piano of the soundfont is the voice of the roll
        return new GmVoice(file.Length > 0 ? file : DefaultFile, render || drum ? 0 : Number("bank", 0, 16383), render || drum ? 0 : Number("program", 0, 127), drum);
    }
}
