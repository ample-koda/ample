using NVorbis.Contracts;

namespace Ample.Audio.IO;

/// <summary>
/// Decodes an Ogg Vorbis stream (the samples of an SF3 SoundFont) to 16-bit frames of its first channel, with NVorbis. Vorbis is a floating-point codec; the decoder is
/// the same managed code on every machine, so the same bytes decode to the same frames. It lives here, outside the integer-only instrument sources.
/// NVorbis makes its tables from the sizes in the headers and trusts them, so <see cref="VorbisHeaders"/> reads the headers first (finding 162).
/// </summary>
internal static class OggVorbis
{
    private const int LongestBlock = 8192;

    /// <summary>The frames of the first channel, rounded to 16 bits; null when the bytes are not a readable stream or longer than <paramref name="maxFrames"/>.</summary>
    public static short[]? Decode(byte[] bytes, int maxFrames)
    {
        try
        {
            return DecodeStream(bytes, maxFrames, all: false, out _);
        }
        catch (Exception)
        {
            // the bytes come from outside and NVorbis has no exception type of its own: whatever it raises (overflow, division by zero, a null, no memory for a table) means "not readable".
            // Nothing is shared with the decoder that failed, so nothing is left half done
            return null;
        }
    }

    /// <summary>
    /// All channels (one or two), interleaved and rounded as <see cref="Decode"/> does: the packed samples of an XM module. Null when the bytes are not a readable stream, have
    /// more than two channels, or are longer than <paramref name="maxFrames"/>. The headers are checked first, as for <see cref="Decode"/>: a module comes from outside too.
    /// </summary>
    /// <param name="bytes">The Ogg file.</param>
    /// <param name="maxFrames">The most frames that are made.</param>
    /// <param name="channels">1 or 2; 1 when nothing is decoded.</param>
    /// <returns>The frames, interleaved, or null.</returns>
    public static short[]? DecodeInterleaved(byte[] bytes, long maxFrames, out int channels)
    {
        channels = 1;
        try
        {
            short[]? samples = DecodeStream(bytes, maxFrames, all: true, out int found);
            if (samples is not null) channels = found;
            return samples;
        }
        catch (Exception)
        {
            return null;   // as in Decode: whatever the decoder raises means "not readable"
        }
    }

    // the first channel, or all channels interleaved (then a stream of more than two is refused)
    private static short[]? DecodeStream(byte[] bytes, long maxFrames, bool all, out int channels)
    {
        channels = 1;
        CheckedPackets? packets = null;
        using NVorbis.Ogg.ContainerReader container = new(new MemoryStream(bytes, writable: false), true);
        container.NewStreamCallback = found =>
        {
            if (packets is not null) return false;   // only the first stream is played
            packets = new CheckedPackets(found);
            return true;
        };
        if (!container.TryInit() || packets is null) return null;
        using NVorbis.StreamDecoder reader = new(packets);
        channels = reader.Channels;
        if (all && channels > 2) return null;
        int kept = all ? channels : 1;
        List<short> samples = [];
        float[] buffer = new float[4096 * channels];
        int read;
        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
        {
            for (int i = 0; i < read; i += channels / kept) samples.Add((short)Math.Clamp((int)MathF.Round(buffer[i] * 32767f), short.MinValue, short.MaxValue));
            if (samples.Count / kept > maxFrames + LongestBlock) return null;   // the last block can hold more than the sound; what is too much goes below
        }

        // the position of the last page says where the sound ends inside the last block
        long extra = packets.End is { } end ? reader.SamplePosition - end : 0;
        if (extra > 0)
        {
            int cut = (int)Math.Min(samples.Count, extra * kept);
            samples.RemoveRange(samples.Count - cut, cut);
        }

        return samples.Count / kept > maxFrames ? null : [.. samples];
    }

    /// <summary>
    /// The packets of a stream with the three headers checked before the decoder sees them. The end position of the last packet is kept from the decoder: NVorbis takes the
    /// surplus off the last block without looking how long that block is, and never comes back when the surplus is longer. The caller takes it off instead.
    /// </summary>
    private sealed class CheckedPackets(IPacketProvider packets) : IPacketProvider
    {
        private readonly VorbisHeaders _headers = new();
        private int _given;

        /// <summary>The position where the sound ends, once the last packet has been decoded.</summary>
        public long? End { get; private set; }

        public bool CanSeek => false;
        public int StreamSerial => packets.StreamSerial;

        public IPacket? PeekNextPacket() => Check(packets.PeekNextPacket(), _given);

        public IPacket? GetNextPacket() => Check(packets.GetNextPacket(), _given++);

        public long SeekTo(long granulePos, int preRoll, GetPacketGranuleCount getPacketGranuleCount) => throw new NotSupportedException();

        public long GetGranuleCount() => throw new NotSupportedException();

        private IPacket? Check(IPacket? packet, int index)
        {
            if (packet is null) return null;
            if (index < 3) _headers.Check(index, Bytes(packet));
            return packet.IsEndOfStream ? new LastPacket(packet, end => End = end) : packet;
        }

        private static byte[] Bytes(IPacket packet)
        {
            packet.Reset();   // the provider hands out one object for a packet that was peeked at and read before
            List<byte> bytes = [];
            while (true)
            {
                ulong value = packet.TryPeekBits(8, out int got);
                if (got < 8) break;
                bytes.Add((byte)value);
                packet.SkipBits(8);
            }

            packet.Reset();
            return [.. bytes];
        }
    }

    private sealed class LastPacket(IPacket packet, Action<long> ended) : IPacket
    {
        public bool IsResync => packet.IsResync;
        public bool IsShort => packet.IsShort;
        public bool IsEndOfStream => true;
        public int BitsRead => packet.BitsRead;
        public int BitsRemaining => packet.BitsRemaining;
        public int ContainerOverheadBits => packet.ContainerOverheadBits;

        /// <summary>The decoder asks for this only after it decoded the packet.</summary>
        public long? GranulePosition
        {
            get
            {
                if (packet.GranulePosition is { } end) ended(end);
                return null;
            }
        }

        public ulong TryPeekBits(int count, out int bitsRead) => packet.TryPeekBits(count, out bitsRead);
        public void SkipBits(int count) => packet.SkipBits(count);
        public ulong ReadBits(int count) => packet.ReadBits(count);
        public void Done() => packet.Done();
        public void Reset() => packet.Reset();
    }
}
