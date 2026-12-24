using System.Collections.Immutable;

namespace Ample.Tracker.Foundations;

/// <summary>One named value of an FM patch: the word of the text form, its largest value, and a sentence.</summary>
public sealed record OplField(string Name, int Max, string Help);

/// <summary>An FM sound of two operators (12 bytes) or four (24 bytes: two pairs). Bytes per pair: modulator and carrier in turn for
/// tremolo-vibrato-multiplier, level, attack-decay, sustain-release and wave, then feedback and connection, then one spare
/// byte.</summary>
public sealed partial record OplPatch(ImmutableArray<byte> Bytes)
{
    /// <summary>The named values: <c>modulator-</c> or <c>carrier-</c> with multiplier, level, attack, decay, sustain, release, wave,
    /// key-scale, tremolo, vibrato, sustained, scale-rate; and feedback, additive. The second pair has <c>2</c> behind the word
    /// (<c>carrier2-level</c>).</summary>
    public static partial IReadOnlyList<OplField> Fields { get; }

    /// <summary>Whether it has four operators.</summary>
    public partial bool FourOperators { get; }

    /// <summary>A named value.</summary>
    /// <param name="field">A name of <see cref="Fields"/>.</param>
    /// <returns>The value.</returns>
    /// <exception cref="ArgumentException">There is no such field.</exception>
    public partial int Get(string field);

    /// <summary>The patch with another value; a field of the second pair makes four operators.</summary>
    /// <param name="field">A name of <see cref="Fields"/>.</param>
    /// <param name="value">From 0 to its largest value.</param>
    /// <returns>The new patch.</returns>
    /// <exception cref="ArgumentException">There is no such field, or the value is out of range.</exception>
    public partial OplPatch With(string field, int value);

    /// <summary>Reads a patch: an <c>.sbi</c> or <c>.s3i</c> file, or a text of 12 or 24 bytes in hex.</summary>
    /// <param name="data">The file.</param>
    /// <param name="patch">The patch.</param>
    /// <param name="name">The name in the file, or empty.</param>
    /// <returns>False when it is none of them.</returns>
    public static partial bool TryParse(ReadOnlySpan<byte> data, out OplPatch? patch, out string name);

    /// <summary>The bytes as text: <c>21 31 4F 00 ...</c>.</summary>
    /// <returns>Hex with spaces.</returns>
    public partial string ToHex();

    /// <summary>Whether two patches are the same.</summary>
    /// <param name="other">The other one.</param>
    /// <returns>True when every byte is equal.</returns>
    public bool Equals(OplPatch? other) => other is not null && Bytes.AsSpan().SequenceEqual(other.Bytes.AsSpan());

    /// <summary>A hash of the bytes.</summary>
    /// <returns>The hash.</returns>
    public override int GetHashCode()
    {
        HashCode hash = default;
        hash.AddBytes(Bytes.AsSpan());
        return hash.ToHashCode();
    }
}
