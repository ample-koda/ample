using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The colour of each group of a song in AMPLE Metal: the same one on the board, in the racks, the playlist, the mixer, the Project panel and Properties. A group takes its
/// colour by its place in the song, so a song looks the same at every start. A block with a tint has that colour in place of the one of its group. The other themes give no
/// group a colour. The web Studio has the same rule in web/lib/group-colours.mjs (spec-tests/twins/group-colours.json).
/// </summary>
public sealed class GroupColours
{
    // the first six are red, red-orange, orange, yellow, green and blue, so a song that starts with its kick and its bass looks as a mixing desk is marked; the eighteenth group starts again
    private static readonly double[] Hues = [350, 8, 24, 40, 96, 196, 262, 140, 312, 170, 214, 286, 48, 238, 330, 120, 200];

    private readonly Dictionary<string, Color> blocks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Color> groups = new(StringComparer.Ordinal);

    private IReadOnlyDictionary<string, Color> tints = new Dictionary<string, Color>();

    private GroupColours()
    {
    }

    /// <summary>Gets the answer of a theme or a song without group colours.</summary>
    public static GroupColours None { get; } = new();

    /// <summary>The colours of the groups of a song in the theme in use.</summary>
    /// <param name="song">The groups, in the order of the song.</param>
    /// <param name="tints">The colours that the person gave to blocks, by the name of the block.</param>
    /// <returns>The colours, or <see cref="None"/> in a theme without them.</returns>
    public static GroupColours For(IReadOnlyList<BoardGroup> song, IReadOnlyDictionary<string, Color>? tints = null) => StudioMaterials.On ? Of(song, tints) : None;

    /// <summary>The colours of the groups of a song, whatever the theme is.</summary>
    /// <param name="song">The groups, in the order of the song.</param>
    /// <param name="tints">The colours that the person gave to blocks, by the name of the block.</param>
    /// <returns>The colours.</returns>
    public static GroupColours Of(IReadOnlyList<BoardGroup> song, IReadOnlyDictionary<string, Color>? tints = null)
    {
        ArgumentNullException.ThrowIfNull(song);
        GroupColours made = new();
        if (tints is not null) made.tints = tints;
        for (int i = 0; i < song.Count; i++)
        {
            Color colour = At(i);
            made.groups.TryAdd(song[i].Id, colour);
            foreach (string block in song[i].Members) made.blocks.TryAdd(block, colour);   // a block of two groups: the first one, as BlockGroups.Of
        }

        return made;
    }

    /// <summary>The colour of a group by its place.</summary>
    /// <param name="index">The place, from 0.</param>
    /// <returns>The colour.</returns>
    public static Color At(int index)
    {
        double hue = Hues[((index % Hues.Length) + Hues.Length) % Hues.Length];
        return Hsl(hue, 0.68, 0.62);
    }

    /// <summary>The colour that the person gave a block, or null.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The colour.</returns>
    public Color? TintOf(string? block) => block is not null && tints.TryGetValue(block, out Color c) ? c : null;

    /// <summary>The colour of a block: its tint, else that of the group it is in, else null.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The colour.</returns>
    public Color? OfBlock(string? block) => TintOf(block) ?? OfGroupOf(block);

    /// <summary>The colour of the notes of a clip: its own tint, else that of the instrument that plays it, else that of its group, or null.</summary>
    /// <param name="clip">The block of the clip.</param>
    /// <param name="instrument">The instrument, or null.</param>
    /// <returns>The colour.</returns>
    public Color? OfClip(string? clip, string? instrument) => TintOf(clip) ?? TintOf(instrument) ?? OfGroupOf(clip);

    /// <summary>The colour of the group that a block is in, whatever its own tint is, or null.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The colour.</returns>
    public Color? OfGroupOf(string? block) => block is not null && blocks.TryGetValue(block, out Color c) ? c : null;

    /// <summary>The colour of a group, or null.</summary>
    /// <param name="id">The id of the group.</param>
    /// <returns>The colour.</returns>
    public Color? OfGroup(string? id) => id is not null && groups.TryGetValue(id, out Color c) ? c : null;

    private static Color Hsl(double hue, double saturation, double light)
    {
        double chroma = (1 - Math.Abs((2 * light) - 1)) * saturation, x = chroma * (1 - Math.Abs((hue / 60 % 2) - 1)), low = light - (chroma / 2);
        (double r, double g, double b) = ((int)(hue / 60) % 6) switch
        {
            0 => (chroma, x, 0.0),
            1 => (x, chroma, 0.0),
            2 => (0.0, chroma, x),
            3 => (0.0, x, chroma),
            4 => (x, 0.0, chroma),
            _ => (chroma, 0.0, x),
        };
        return Color.FromRgb(Byte(r + low), Byte(g + low), Byte(b + low));
    }

    private static byte Byte(double part) => (byte)Math.Round(Math.Clamp(part, 0, 1) * 255);
}
