using System.Text;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// What the mixer shows of a song, as one text (Z125): the strips come from the mixer and bus blocks (their parameters),
/// from how every block is wired (the instrument behind an effect chain) and from the tint of every block.
/// A check that finds the song unchanged in all of that has nothing to show again, so the mixer keeps its strips
/// (a big song took 44 ms on the UI thread to make the same strips again at every check).
/// </summary>
public static class MixerShowKey
{
    /// <summary>The text of what the mixer shows of a song.</summary>
    /// <param name="doc">The song, or null.</param>
    /// <returns>The text; empty for no song.</returns>
    public static string Of(AmpleDocument? doc)
    {
        if (doc is null) return string.Empty;
        StringBuilder key = new();
        foreach (BlockNode block in doc.Blocks)
        {
            key.Append(block.Name).Append('\u0001').Append(block.Type).Append('\u0001').Append(block.Skipped ? '1' : '0');
            foreach (FromLine from in block.Froms) key.Append('\u0002').Append(from.Block).Append('.').Append(from.Output).Append('>').Append(from.Input).Append(from.Disabled ? "!" : string.Empty);
            bool strip = block.Type is "mixer" or "bus";
            foreach (Parameter p in block.Parameters)
            {
                if (strip || p.Name == "tint") key.Append('\u0003').Append(p.Name).Append('=').Append(p.Value);
            }

            key.Append('\n');
        }

        return key.ToString();
    }
}
