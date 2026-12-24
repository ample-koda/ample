using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text;

namespace Ample.Audio.Engine;

/// <summary>
/// The part of a take that sounds (plan D step 10b): the frames from the first to the last one that holds a sample other than zero. A mixer adds an input
/// only where it overlaps the mix, and adding zero never changes a sum (an integer sum, or a double sum that starts at +0), so a mixer that is given only this
/// part, placed at its first frame, makes the same bytes while the silence before and after it is never held in memory.
/// </summary>
public static class SoundingSpan
{
    /// <summary>
    /// The sounding part of a canonical take (a 44-byte header, 16-bit PCM or 32-bit float, mono or stereo), as a take of its own and the frame it starts at.
    /// A take that is not canonical, or that has less than a quarter of silence to drop, is returned as it is, at frame 0. A take that is silent all through
    /// keeps one silent frame.
    /// </summary>
    /// <param name="wav">The take.</param>
    /// <returns>The sounding take and the frame of the whole take where it starts.</returns>
    public static (byte[] Take, long FirstFrame) Of(byte[] wav)
    {
        ArgumentNullException.ThrowIfNull(wav);
        if (!Canonical(wav, out int frameBytes, out int frames)) return (wav, 0);
        ReadOnlySpan<byte> data = wav.AsSpan(44, frames * frameBytes);
        int firstByte = data.IndexOfAnyExcept((byte)0);
        int first = firstByte < 0 ? 0 : firstByte / frameBytes;
        int last = firstByte < 0 ? 0 : data.LastIndexOfAnyExcept((byte)0) / frameBytes;
        int kept = last - first + 1;
        if ((long)kept * 4 > (long)frames * 3) return (wav, 0);   // less than a quarter of silence: a copy would cost more than it saves
        byte[] take = new byte[44 + (kept * frameBytes)];
        wav.AsSpan(0, 44).CopyTo(take);
        BinaryPrimitives.WriteInt32LittleEndian(take.AsSpan(4), 36 + (kept * frameBytes));
        BinaryPrimitives.WriteInt32LittleEndian(take.AsSpan(40), kept * frameBytes);
        data.Slice(first * frameBytes, kept * frameBytes).CopyTo(take.AsSpan(44));
        return (take, first);
    }

    private static readonly ConditionalWeakTable<byte[], StrongBox<long>> Starts = new();

    /// <summary>
    /// The sounding part of a take, as <see cref="Of"/>, remembered with the frame it starts at, so <see cref="FirstFrameOf"/> finds that frame again
    /// for the same array (a cached input is handed out as the same array each time).
    /// </summary>
    /// <param name="wav">The take.</param>
    /// <returns>The sounding take.</returns>
    public static byte[] Trim(byte[] wav)
    {
        (byte[] take, long first) = Of(wav);
        if (first != 0) Starts.AddOrUpdate(take, new StrongBox<long>(first));
        return take;
    }

    /// <summary>The frame of the whole take where a take made by <see cref="Trim"/> starts; 0 for any other array.</summary>
    /// <param name="take">The take.</param>
    /// <returns>The first frame.</returns>
    public static long FirstFrameOf(byte[] take)
    {
        ArgumentNullException.ThrowIfNull(take);
        return Starts.TryGetValue(take, out StrongBox<long>? first) ? first.Value : 0;
    }

    // a 44-byte header with fmt 16 and the data right after it, 16-bit PCM or 32-bit float, one or two channels, its data length a whole number of frames
    private static bool Canonical(byte[] wav, out int frameBytes, out int frames)
    {
        frameBytes = frames = 0;
        if (wav.Length < 44 || Encoding.ASCII.GetString(wav, 0, 4) != "RIFF" || Encoding.ASCII.GetString(wav, 8, 8) != "WAVEfmt "
            || Encoding.ASCII.GetString(wav, 36, 4) != "data" || BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(16)) != 16)
        {
            return false;
        }

        short format = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(20)), channels = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(22));
        short bits = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(34));
        if (channels is not (1 or 2) || !((format == 1 && bits == 16) || (format == 3 && bits == 32))) return false;
        frameBytes = channels * bits / 8;
        int dataBytes = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(40));
        if (dataBytes <= 0 || dataBytes != wav.Length - 44 || dataBytes % frameBytes != 0) return false;
        frames = dataBytes / frameBytes;
        return true;
    }
}
