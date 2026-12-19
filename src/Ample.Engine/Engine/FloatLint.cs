using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Engine.Engine;

/// <summary>
/// The lint AMP1153: a block of a float song reads a float block and has no float path, so the chain rounds to 16 bit there. A block that says
/// <c>takes 16</c> on purpose, the master (it rounds once, with dither) and a song without float takes give no warning. With the spec, neither does a block
/// without an audio output (follow, curve, map, meter, scorer...): it makes a control, notes or text, no 16-bit take.
/// </summary>
public static class FloatLint
{
    /// <summary>The code of the warning.</summary>
    public const string Code = "AMP1153";

    /// <summary>Finds the blocks that round a float chain to 16 bit.</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="spec">The language data, so a block without an audio output is left out (null: every block of the table is looked at).</param>
    /// <returns>One note per such block.</returns>
    public static IReadOnlyList<Diagnostic> Check(AmpleDocument doc, SpecData? spec = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        FloatMode song = TakePrecision.ModeOf(doc.Project?.FloatTakes == true, doc.Project?.FloatAll == true);
        if (song == FloatMode.None) return [];
        Dictionary<string, BlockNode> byName = doc.Blocks.Where(b => !b.Skipped).GroupBy(b => b.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        List<Diagnostic> found = [];
        foreach (BlockNode block in doc.Blocks.Where(b => !b.Skipped && b.Type != "master"))
        {
            if (block.Parameters.Any(p => p.Name == "takes")) continue;   // the person chose
            if (spec is not null && spec.Templates.TryGetValue(block.Type, out TemplateSpec? template) && !template.Outputs.Any(o => o.Type == "audio")) continue;   // no audio take
            if (TakePrecision.Of(block.Type) is not { } entry || TakePrecision.Makes(block.Type, block.Sections.Count > 0, song)) continue;
            // it rounds when it reads 16 bits, or when its float path is not in the legacy four and the song says the legacy word
            if (entry.Reads != TakeFormat.Pcm16 && !(song == FloatMode.Legacy && !entry.InLegacy)) continue;
            bool fedByFloat = block.Froms.Any(f => byName.TryGetValue(f.Block, out BlockNode? source) && Floats(source, song));
            if (!fedByFloat) continue;
            string message = $"{block.Type} {block.Name} rounds to 16 bit: a float take goes in, a 16-bit take comes out.";
            found.Add(new Diagnostic(Code, Severity.Info, block.Line, 0, 0, message, "Write takes 16 on the block to keep it on purpose.", null, null));
        }

        return found;
    }

    private static bool Floats(BlockNode block, FloatMode song) =>
        TakePrecision.Makes(block.Type, block.Sections.Count > 0, TakePrecision.BlockMode(song, block.Parameters.FirstOrDefault(p => p.Name == "takes")?.Value));
}
