using System.Buffers.Binary;
using System.Text;

namespace Ample.Audio.Engine;

/// <summary>
/// The take of an <c>ample 2</c> block that keeps its samples between blocks: a 32-bit float WAV (format 3), 1.0 is full scale (32768 in a 16-bit take).
/// A block that reads 16-bit samples gets them rounded (<see cref="Round"/>), as it got them before; the master rounds once to 16 bits with TPDF dither (<see cref="Dither"/>).
/// </summary>
public static class FloatTake
{
    /// <summary>
    /// Whether a block gives a float take (ample 2 only): the mixer, the bus, volume and a synth with sections. The plan of such a block names the
    /// take format, so a take made by the 16-bit path is never reused for it; every other block, and every block of an ample 1 song, is unchanged.
    /// </summary>
    /// <param name="type">The block type.</param>
    /// <param name="sections">Whether the block has sections.</param>
    /// <param name="mode">The take mode of the song.</param>
    /// <returns>True for a float take.</returns>
    public static bool Makes(string type, bool sections, FloatMode mode) => TakePrecision.Makes(type, sections, mode);

    /// <summary>The four-block answer of ample 2 (<see cref="FloatMode.Legacy"/> when true).</summary>
    /// <param name="type">The block type.</param>
    /// <param name="sections">Whether the block has sections.</param>
    /// <param name="floatTakes">Whether the song asks for float takes.</param>
    /// <returns>True for a float take.</returns>
    public static bool Makes(string type, bool sections, bool floatTakes) =>
        TakePrecision.Makes(type, sections, floatTakes ? FloatMode.Legacy : FloatMode.None);   // the four blocks; ample 3 asks TakePrecision with FloatMode.All

    /// <summary>The WAV format tag of IEEE float samples.</summary>
    public const short FloatFormat = 3;

    /// <summary>Whether WAV bytes hold 32-bit float samples (the format tag in the canonical header).</summary>
    /// <param name="wav">The WAV bytes.</param>
    /// <returns>True for a float take.</returns>
    public static bool Is(ReadOnlySpan<byte> wav) => wav.Length >= 44 && wav[0] == 'R' && wav[1] == 'I' && wav[2] == 'F' && wav[3] == 'F'
        && BinaryPrimitives.ReadInt16LittleEndian(wav[20..]) == FloatFormat && BinaryPrimitives.ReadInt16LittleEndian(wav[34..]) == 32;

    /// <summary>Encodes one channel (mono) or two (stereo) as a 32-bit float WAV with the canonical 44-byte header.</summary>
    /// <param name="left">The left channel, or the only one.</param>
    /// <param name="right">The right channel, or null for mono.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <returns>The WAV bytes.</returns>
    public static byte[] Encode(float[] left, float[]? right, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(left);
        if (right is not null && right.Length != left.Length) throw new ArgumentException("The two channels differ in length.", nameof(right));
        short channels = right is null ? (short)1 : (short)2;
        int dataBytes = checked(left.Length * channels * sizeof(float));
        byte[] bytes = new byte[checked(44 + dataBytes)];
        Encoding.ASCII.GetBytes("RIFF").CopyTo(bytes, 0);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), checked(36 + dataBytes));
        Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(bytes, 8);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(20), FloatFormat);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(22), channels);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(24), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28), sampleRate * channels * sizeof(float));
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(32), (short)(channels * sizeof(float)));
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(34), 32);
        Encoding.ASCII.GetBytes("data").CopyTo(bytes, 36);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(40), dataBytes);
        Span<byte> data = bytes.AsSpan(44);
        for (int i = 0; i < left.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(data[(i * channels * 4)..], left[i]);
            if (right is not null) BinaryPrimitives.WriteSingleLittleEndian(data[((i * 8) + 4)..], right[i]);
        }

        return bytes;
    }

    /// <summary>Reads a take as float samples: a float take as it is, a 16-bit take divided by 32768. A mono take gives the same array twice.</summary>
    /// <param name="wav">The WAV bytes (canonical header, data at byte 44 or found by its chunk).</param>
    /// <returns>The channels, whether the take is stereo, and the sample rate.</returns>
    public static (float[] Left, float[] Right, bool Stereo, int SampleRate) Decode(ReadOnlySpan<byte> wav)
    {
        if (wav.Length < 44 || Encoding.ASCII.GetString(wav[..4]) != "RIFF") throw new InvalidDataException("Not a WAV file.");
        int rate = BinaryPrimitives.ReadInt32LittleEndian(wav[24..]);
        bool stereo = BinaryPrimitives.ReadInt16LittleEndian(wav[22..]) == 2;
        if (!Is(wav))
        {
            (StereoBuffer both, _) = stereo ? StereoWav.Decode(wav) : (StereoBuffer.FromMono(Wav.Decode(wav).Samples), rate);
            float[] l = new float[both.Length], r = stereo ? new float[both.Length] : l;
            for (int i = 0; i < l.Length; i++)
            {
                l[i] = both.Left[i] / 32768f;
                if (stereo) r[i] = both.Right[i] / 32768f;
            }

            return (l, r, stereo, rate);
        }

        (int start, int length) = Data(wav);
        int channels = stereo ? 2 : 1;
        int frames = length / (4 * channels);
        float[] left = new float[frames], right = stereo ? new float[frames] : left;
        for (int i = 0; i < frames; i++)
        {
            left[i] = BinaryPrimitives.ReadSingleLittleEndian(wav[(start + (i * 4 * channels))..]);
            if (stereo) right[i] = BinaryPrimitives.ReadSingleLittleEndian(wav[(start + (i * 8) + 4)..]);
        }

        return (left, right, stereo, rate);
    }

    /// <summary>
    /// Reads a take as samples times 32768 in double, the scale the float effects work in: each value is the float <see cref="Decode"/> gives, times 32768.0,
    /// so the result is that of <c>Decode</c> followed by a scaled copy, without the float arrays in between (plan D step 10). A mono take gives the same array twice.
    /// </summary>
    /// <param name="wav">The WAV bytes.</param>
    /// <returns>The channels, whether the take is stereo, and the sample rate.</returns>
    public static (double[] Left, double[] Right, bool Stereo, int SampleRate) DecodeScaled(byte[] wav)
    {
        FloatView view = new(wav);
        double[] left = new double[view.Frames], right = view.Stereo ? new double[view.Frames] : left;
        for (int i = 0; i < left.Length; i++)
        {
            left[i] = view.Left(i) * 32768.0;
            if (view.Stereo) right[i] = view.Right(i) * 32768.0;
        }

        return (left, right, view.Stereo, view.SampleRate);
    }

    /// <summary>
    /// Writes channels kept as samples times 32768 (the scale of the float effects) as a float take: each sample is <c>(float)(v / 32768.0)</c>, the same as
    /// scaling into float arrays and calling <see cref="Encode"/>, without those arrays (plan D step 10).
    /// </summary>
    /// <param name="left">The left channel, or the only one.</param>
    /// <param name="right">The right channel, or null for mono.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <returns>The WAV bytes.</returns>
    public static byte[] EncodeScaled(double[] left, double[]? right, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(left);
        if (right is not null && right.Length != left.Length) throw new ArgumentException("The two channels differ in length.", nameof(right));
        byte[] bytes = Header(left.Length, right is not null, sampleRate);
        for (int i = 0; i < left.Length; i++)
        {
            Write(bytes, i, 0, right is not null, (float)(left[i] / 32768.0));
            if (right is not null) Write(bytes, i, 1, true, (float)(right[i] / 32768.0));
        }

        return bytes;
    }

    /// <summary>A float take of the given length with its canonical header and silent samples, to be filled with <see cref="Write"/>.</summary>
    /// <param name="frames">The frames.</param>
    /// <param name="stereo">Whether it has two channels.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <returns>The WAV bytes.</returns>
    public static byte[] Header(int frames, bool stereo, int sampleRate)
    {
        short channels = stereo ? (short)2 : (short)1;
        int dataBytes = checked(frames * channels * sizeof(float));
        byte[] bytes = new byte[checked(44 + dataBytes)];
        Encoding.ASCII.GetBytes("RIFF").CopyTo(bytes, 0);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), checked(36 + dataBytes));
        Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(bytes, 8);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(20), FloatFormat);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(22), channels);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(24), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28), sampleRate * channels * sizeof(float));
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(32), (short)(channels * sizeof(float)));
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(34), 32);
        Encoding.ASCII.GetBytes("data").CopyTo(bytes, 36);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(40), dataBytes);
        return bytes;
    }

    /// <summary>Writes one sample into a float take made by <see cref="Header"/>.</summary>
    /// <param name="take">The take.</param>
    /// <param name="frame">The frame.</param>
    /// <param name="channel">The channel (0 left, 1 right).</param>
    /// <param name="stereo">Whether the take has two channels.</param>
    /// <param name="value">The sample.</param>
    public static void Write(byte[] take, int frame, int channel, bool stereo, float value) =>
        BinaryPrimitives.WriteSingleLittleEndian(take.AsSpan(44 + (((frame * (stereo ? 2 : 1)) + channel) * 4)), value);

    /// <summary>Reads one sample back from a float take made by <see cref="Header"/> (a sum built in place).</summary>
    /// <param name="take">The take.</param>
    /// <param name="frame">The frame.</param>
    /// <param name="channel">The channel (0 left, 1 right).</param>
    /// <param name="stereo">Whether the take has two channels.</param>
    /// <returns>The sample.</returns>
    public static float Read(byte[] take, int frame, int channel, bool stereo) =>
        BinaryPrimitives.ReadSingleLittleEndian(take.AsSpan(44 + (((frame * (stereo ? 2 : 1)) + channel) * 4)));

    /// <summary>
    /// A take read where it lies, without a copy of its samples (plan D step 10): <see cref="Left"/> and <see cref="Right"/> give exactly what
    /// <see cref="Decode"/> gives at that frame (a float take as it is, a mono take the same value on both sides). A 16-bit take is decoded by
    /// <see cref="Decode"/> once (only float takes are read in place).
    /// </summary>
    public readonly struct FloatView
    {
        private readonly byte[] wav;
        private readonly int start;
        private readonly float[]? left;
        private readonly float[]? right;

        /// <summary>Initializes a new instance of the <see cref="FloatView"/> struct.</summary>
        /// <param name="wav">The WAV bytes.</param>
        public FloatView(byte[] wav)
        {
            ArgumentNullException.ThrowIfNull(wav);
            if (wav.Length < 44 || Encoding.ASCII.GetString(wav, 0, 4) != "RIFF") throw new InvalidDataException("Not a WAV file.");
            this.wav = wav;
            SampleRate = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24));
            Stereo = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(22)) == 2;
            if (Is(wav))
            {
                (start, int length) = Data(wav);
                Frames = length / (4 * (Stereo ? 2 : 1));
                return;
            }

            // a 16-bit take is decoded as Decode does it (it is not read in place)
            (left, right, _, _) = Decode(wav);
            Frames = left.Length;
        }

        /// <summary>Gets the frames.</summary>
        public int Frames { get; }

        /// <summary>Gets a value indicating whether the take has two channels.</summary>
        public bool Stereo { get; }

        /// <summary>Gets the sample rate.</summary>
        public int SampleRate { get; }

        /// <summary>The left channel (or the only one) at a frame.</summary>
        /// <param name="frame">The frame.</param>
        /// <returns>The sample.</returns>
        public float Left(int frame) => At(frame, 0);

        /// <summary>The right channel at a frame (the only one of a mono take).</summary>
        /// <param name="frame">The frame.</param>
        /// <returns>The sample.</returns>
        public float Right(int frame) => At(frame, Stereo ? 1 : 0);

        private float At(int frame, int channel)
        {
            if (left is not null) return channel == 0 ? left[frame] : right![frame];
            return BinaryPrimitives.ReadSingleLittleEndian(wav.AsSpan(start + (((frame * (Stereo ? 2 : 1)) + channel) * 4)));
        }
    }

    /// <summary>
    /// A take as 16-bit WAV bytes for a reader that only reads 16 bits (a meter, a slice): a 16-bit take is returned as it is, a float take is rounded
    /// with <see cref="Round"/>, the same step every 16-bit block of the build reads.
    /// </summary>
    /// <param name="wav">The take.</param>
    /// <returns>16-bit WAV bytes.</returns>
    public static byte[] AsPcm16(byte[] wav)
    {
        ArgumentNullException.ThrowIfNull(wav);
        if (!Is(wav)) return wav;
        bool stereo = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(22)) == 2;
        StereoBuffer rounded = Rounded(wav);
        int rate = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24));
        return stereo ? StereoWav.Encode(rounded, rate) : Wav.Encode(rounded.Left, rate);
    }

    /// <summary>The interleaved sample bytes of a WAV data chunk as 16-bit channels: 16-bit PCM as it is, 32-bit float rounded with <see cref="Round"/>.</summary>
    /// <param name="data">The sample bytes (no header).</param>
    /// <param name="channels">The number of channels.</param>
    /// <param name="isFloat">Whether the samples are 32-bit float.</param>
    /// <returns>One array per channel.</returns>
    public static short[][] Channels16(ReadOnlySpan<byte> data, int channels, bool isFloat)
    {
        int width = isFloat ? 4 : 2, frames = data.Length / (width * channels);
        short[][] result = [.. Enumerable.Range(0, channels).Select(_ => new short[frames])];
        for (int f = 0; f < frames; f++)
        {
            for (int c = 0; c < channels; c++)
            {
                ReadOnlySpan<byte> at = data[(((f * channels) + c) * width)..];
                result[c][f] = isFloat ? Round(BinaryPrimitives.ReadSingleLittleEndian(at)) : BinaryPrimitives.ReadInt16LittleEndian(at);
            }
        }

        return result;
    }

    /// <summary>The interleaved sample bytes of a WAV data chunk as float channels (1.0 is full scale): 16-bit PCM divided by 32768, 32-bit float as it is.</summary>
    /// <param name="data">The sample bytes (no header).</param>
    /// <param name="channels">The number of channels.</param>
    /// <param name="isFloat">Whether the samples are 32-bit float.</param>
    /// <returns>One array per channel.</returns>
    public static float[][] Channels(ReadOnlySpan<byte> data, int channels, bool isFloat)
    {
        int width = isFloat ? 4 : 2, frames = data.Length / (width * channels);
        float[][] result = [.. Enumerable.Range(0, channels).Select(_ => new float[frames])];
        for (int f = 0; f < frames; f++)
        {
            for (int c = 0; c < channels; c++)
            {
                ReadOnlySpan<byte> at = data[(((f * channels) + c) * width)..];
                result[c][f] = isFloat ? BinaryPrimitives.ReadSingleLittleEndian(at) : BinaryPrimitives.ReadInt16LittleEndian(at) / 32768f;
            }
        }

        return result;
    }

    /// <summary>A float take as 16-bit samples for a block that reads 16 bits (<see cref="Round"/> per sample); a mono take gives the same samples on both sides.</summary>
    /// <param name="wav">The float take.</param>
    /// <returns>The rounded channels.</returns>
    internal static StereoBuffer Rounded(ReadOnlySpan<byte> wav)
    {
        (float[] left, float[] right, bool stereo, _) = Decode(wav);
        short[] l = new short[left.Length], r = stereo ? new short[left.Length] : l;
        for (int i = 0; i < l.Length; i++)
        {
            l[i] = Round(left[i]);
            if (stereo) r[i] = Round(right[i]);
        }

        return stereo ? new StereoBuffer(l, r) : StereoBuffer.FromMono(l);
    }

    /// <summary>The 16-bit sample a reader of 16-bit takes gets from a float sample: the nearest step (halves away from zero), within the 16-bit range. No dither.</summary>
    /// <param name="x">The float sample (1.0 is full scale).</param>
    /// <returns>The 16-bit sample.</returns>
    public static short Round(float x)
    {
        double v = Math.Round(x * 32768.0, MidpointRounding.AwayFromZero);
        return v >= short.MaxValue ? short.MaxValue : v <= short.MinValue ? short.MinValue : (short)v;
    }

    /// <summary>Rounds a float channel to 16 bits with TPDF dither (the sum of two uniform values, plus or minus one step), the same noise for the same seed, channel and frame.
    /// A sample that is exactly 0 stays 0, so digital silence stays silent.</summary>
    /// <param name="samples">The float samples (1.0 is full scale).</param>
    /// <param name="seed">The seed (the master seed of the song).</param>
    /// <param name="channel">0 for the left (or only) channel, 1 for the right.</param>
    /// <param name="firstFrame">The frame of the song where the samples start, so a range gets the noise of the same frames of the whole song.</param>
    /// <returns>The 16-bit samples.</returns>
    public static short[] Dither(ReadOnlySpan<float> samples, ulong seed, int channel, long firstFrame)
    {
        uint key = DitherKey(seed);
        short[] result = new short[samples.Length];
        for (int i = 0; i < samples.Length; i++) result[i] = DitherSample(samples[i], key, channel, firstFrame + i);
        return result;
    }

    /// <summary>The key of the dither noise for a seed (<see cref="Dither"/>).</summary>
    /// <param name="seed">The seed.</param>
    /// <returns>The key.</returns>
    public static uint DitherKey(ulong seed) => Hash((uint)seed ^ (uint)(seed >> 32));

    /// <summary>One sample of <see cref="Dither"/>: the noise of a channel at a frame of the song; digital silence stays 0.</summary>
    /// <param name="x">The float sample.</param>
    /// <param name="key">The key (<see cref="DitherKey"/>).</param>
    /// <param name="channel">The channel.</param>
    /// <param name="frame">The frame of the song.</param>
    /// <returns>The 16-bit sample.</returns>
    public static short DitherSample(float x, uint key, int channel, long frame)
    {
        if (x == 0) return 0;
        uint at = unchecked((uint)(frame * 4) + (uint)(channel * 2));
        double d = ((Hash(unchecked(key + at)) + (double)Hash(unchecked(key + at + 1))) / 4294967296.0) - 1;
        double v = Math.Floor((x * 32768.0) + d + 0.5);
        return v >= short.MaxValue ? short.MaxValue : v <= short.MinValue ? short.MinValue : (short)v;
    }

    /// <summary>
    /// Both sides of a stereo float mix rounded with dither: a frame whose two sides are equal gets the noise of the left side on both, so a centred sound
    /// stays the same on both sides (and a mono mix carried on two sides, as the live chain does, rounds as the mono mix).
    /// </summary>
    /// <param name="left">The left side.</param>
    /// <param name="right">The right side.</param>
    /// <param name="seed">The seed.</param>
    /// <param name="firstFrame">The frame of the song of the first sample.</param>
    /// <returns>The 16-bit sides.</returns>
    public static (short[] Left, short[] Right) DitherPair(ReadOnlySpan<float> left, ReadOnlySpan<float> right, ulong seed, long firstFrame)
    {
        uint key = DitherKey(seed);
        short[] l = new short[left.Length], r = new short[right.Length];
        for (int i = 0; i < left.Length; i++)
        {
            l[i] = DitherSample(left[i], key, 0, firstFrame + i);
            r[i] = right[i] == left[i] ? l[i] : DitherSample(right[i], key, 1, firstFrame + i);
        }

        return (l, r);
    }

    /// <summary>A 32-bit integer hash (lowbias32): the dither noise of a frame needs no state, so a range and the whole song agree.</summary>
    /// <param name="x">The value.</param>
    /// <returns>The hash.</returns>
    internal static uint Hash(uint x)
    {
        unchecked
        {
            x ^= x >> 16;
            x *= 0x7feb352d;
            x ^= x >> 15;
            x *= 0x846ca68b;
            x ^= x >> 16;
            return x;
        }
    }

    /// <summary>Where the samples are: after the data chunk (found by its name; encoders may put other chunks before it), at most to the end of the bytes.</summary>
    internal static (int Start, int Length) Data(ReadOnlySpan<byte> wav)
    {
        int dataAt = 36, dataLength = BinaryPrimitives.ReadInt32LittleEndian(wav[40..]);
        for (int pos = 12; pos + 8 <= wav.Length;)
        {
            int size = BinaryPrimitives.ReadInt32LittleEndian(wav[(pos + 4)..]);
            if (wav[pos] == 'd' && wav[pos + 1] == 'a' && wav[pos + 2] == 't' && wav[pos + 3] == 'a')
            {
                dataAt = pos;
                dataLength = Math.Min(size < 0 ? int.MaxValue : size, wav.Length - pos - 8);
                break;
            }

            long next = (long)pos + 8 + size + (size & 1);
            if (size < 0 || next > wav.Length) break;
            pos = (int)next;
        }

        int start = dataAt + 8;
        return (start, Math.Max(0, Math.Min(dataLength, wav.Length - start)));
    }
}
