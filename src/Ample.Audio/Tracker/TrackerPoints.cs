using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using Ample.Audio.Engine;

namespace Ample.Audio.Tracker;

/// <summary>
/// The points of a control on a value of a tracker block. The text of such a value is only the name of the points (<c>ctl:gain</c>), and the points hold while the block is
/// rendered or its twin is made; the players of a block make their readers later and on other threads, and two blocks may only share a player when their points are the same.
/// So the points are kept with the text.
/// </summary>
public sealed class TrackerPoints
{
    private readonly Dictionary<string, IReadOnlyList<(long Sample, int Value)>> points;
    private readonly string print;

    private TrackerPoints(string text, IReadOnlyList<(long Sample, int Value)> found)
    {
        points = new(StringComparer.Ordinal) { [text] = found };
        byte[] bytes = new byte[found.Count * 12];
        for (int i = 0; i < found.Count; i++)
        {
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(i * 12), found[i].Sample);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan((i * 12) + 8), found[i].Value);
        }

        print = found.Count.ToString(CultureInfo.InvariantCulture) + ":" + Convert.ToHexString(SHA256.HashData(bytes));
    }

    /// <summary>The points of a text that stands for a control, or null for any other text.</summary>
    /// <param name="text">The text of the value.</param>
    /// <returns>The points.</returns>
    public static TrackerPoints? Of(string? text) => text is not null && ControlBinding.Is(text) ? new TrackerPoints(text.Trim(), ControlBinding.Points(text)) : null;

    /// <summary>Lets a reader that is made in this flow find the points (dispose to end it).</summary>
    /// <returns>The scope.</returns>
    internal IDisposable Use() => ControlBinding.Use(points);

    /// <summary>Gives a text that is the same for the same points.</summary>
    /// <returns>The text.</returns>
    public override string ToString() => print;
}
