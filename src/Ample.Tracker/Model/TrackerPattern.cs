using System.Collections.Immutable;

namespace Ample.Tracker;

/// <summary>A grid of cells, row by row.</summary>
public sealed record TrackerPattern(int Rows, int Channels, ImmutableArray<TrackerCell> Cells)
{
    /// <summary>The name.</summary>
    public string Name { get; init; } = "";
    /// <summary>0xRRGGBB, or null.</summary>
    public int? Color { get; init; }
    /// <summary>Rows of a beat; 0 is the song's.</summary>
    public int RowsPerBeat { get; init; }
    /// <summary>Rows of a measure; 0 is the song's.</summary>
    public int RowsPerMeasure { get; init; }
    /// <summary>The weight of each row of a beat (2^24 is one); empty is the song's.</summary>
    public ImmutableArray<uint> Swing { get; init; } = [];
    /// <summary>False: the file has no such pattern and it plays as empty rows.</summary>
    public bool Exists { get; init; } = true;

    /// <summary>Whether two patterns are the same.</summary>
    /// <param name="other">The other one.</param>
    /// <returns>True when every field and cell is equal.</returns>
    public bool Equals(TrackerPattern? other) => other is not null
        && (ReferenceEquals(this, other)
            || (Rows == other.Rows && Channels == other.Channels && Name == other.Name && Color == other.Color
                && RowsPerBeat == other.RowsPerBeat && RowsPerMeasure == other.RowsPerMeasure && Exists == other.Exists
                && Swing.AsSpan().SequenceEqual(other.Swing.AsSpan()) && Cells.AsSpan().SequenceEqual(other.Cells.AsSpan())));

    /// <summary>A hash of the size and the name.</summary>
    /// <returns>The hash.</returns>
    public override int GetHashCode() => HashCode.Combine(Rows, Channels, Name);
}

/// <summary>A list of patterns to play. Tempo is in 1/10000 beats per minute; Restart is an order, or -1.</summary>
public sealed record TrackerSequence(string Name, ImmutableArray<ushort> Orders, int Restart, int Tempo, int Speed)
{
    /// <summary>An order that is passed over (<c>+</c>).</summary>
    public const ushort Skip = 0xFFFE;
    /// <summary>An order that ends the song (<c>-</c>).</summary>
    public const ushort End = 0xFFFF;
}

/// <summary>A channel: pan 0 to 256 (128 is the middle), volume 0 to 64, plugin slot or 0, colour, and the raw channel byte of an S3M
/// (255 when there is none).</summary>
public sealed record TrackerChannel(
    string Name = "", int Pan = 128, int Volume = 64, bool Surround = false, bool Muted = false, int Plugin = 0, int? Color = null, byte S3mType = 255);
