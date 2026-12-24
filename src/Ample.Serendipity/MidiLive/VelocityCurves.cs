namespace Ample.Serendipity.MidiLive;

/// <summary>
/// How hard a key or a pad sounds for how hard it is hit. Every curve keeps 1 and 127 where they are: 1 + 126 * ((v - 1) / 126) ^ exponent, with exponent 0.5 for
/// soft (a light touch is louder) and 2 for hard (it takes more force). Pure.
/// </summary>
public static class VelocityCurves
{
    /// <summary>As it is hit.</summary>
    public const string Linear = "linear";

    /// <summary>A light touch is louder.</summary>
    public const string Soft = "soft";

    /// <summary>It takes more force.</summary>
    public const string Hard = "hard";

    /// <summary>Every note at 100.</summary>
    public const string Fixed = "fixed";

    /// <summary>Gets the names, as they are kept in the settings.</summary>
    public static IReadOnlyList<string> Names { get; } = [Linear, Soft, Hard, Fixed];

    /// <summary>A name from a file, or linear when there is no such curve.</summary>
    /// <param name="name">The name.</param>
    /// <returns>A name of <see cref="Names"/>.</returns>
    public static string Known(string? name) => name is not null && Names.Contains(name) ? name : Linear;

    /// <summary>The curve as a table: the velocity that sounds for every velocity that comes in.</summary>
    /// <param name="name">The name.</param>
    /// <returns>128 values; 0 stays 0, the others are 1 to 127.</returns>
    public static byte[] Table(string name)
    {
        byte[] table = new byte[128];
        for (int v = 1; v < 128; v++)
        {
            double hit = (v - 1) / 126.0;
            double sounds = Known(name) switch
            {
                Soft => 1 + (126 * Math.Sqrt(hit)),
                Hard => 1 + (126 * hit * hit),
                Fixed => 100,
                _ => v,
            };
            table[v] = (byte)Math.Clamp((int)Math.Round(sounds, MidpointRounding.AwayFromZero), 1, 127);
        }

        return table;
    }
}
