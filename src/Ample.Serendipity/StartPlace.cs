using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// Where the song starts: the bar somebody clicked on a ruler while it stood still (issue 46). It belongs to the window and never to the song. The rules, pure; the web has the same in
/// <c>web/lib/transport-place.mjs</c>, the shared cases are spec-tests/nectar/start-place.json.
/// </summary>
public static class StartPlace
{
    /// <summary>The bar to start at, inside the song: one behind the end of a song that became shorter is its last bar.</summary>
    /// <param name="bar">The bar that was asked for.</param>
    /// <param name="songBars">The bars of the song, 0 when that is not known.</param>
    /// <returns>The bar.</returns>
    public static int In(double bar, int songBars)
    {
        int at = Math.Max(1, double.IsFinite(bar) ? (int)Math.Floor(bar + 1e-9) : 1);
        return songBars > 0 ? Math.Min(at, songBars) : at;
    }

    /// <summary>What Stop leaves: the start bar again when something played, bar 1 when it stood still already.</summary>
    /// <param name="playing">Whether something played.</param>
    /// <param name="startBar">The start bar.</param>
    /// <returns>The new start bar.</returns>
    public static int AfterStop(bool playing, int startBar) => playing ? startBar : 1;

    /// <summary>The bars of a song.</summary>
    /// <param name="document">The song, or null.</param>
    /// <returns>The last bar a block plays in, 0 when that is not known.</returns>
    public static int BarsOf(AmpleDocument? document) => document?.Blocks.SelectMany(b => b.Parts).Select(p => p.At + p.Length - 1).DefaultIfEmpty(0).Max() ?? 0;
}
