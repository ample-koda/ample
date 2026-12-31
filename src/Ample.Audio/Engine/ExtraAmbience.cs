using System.Globalization;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>A seamless ambience from a recording: long stretches of it are chained with equal-power crossfades, starting at random places, so a rain or a room tone fills any length without a loop that can be heard.</summary>
internal sealed class AmbienceRenderer : IBlockRenderer
{
    public string BlockType => "ambience";

    public string Id => "builtin.ambience";

    public string Version => "1";

    public string Determinism => "machine-exact";

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
    {
        IFrameSource take = AmbienceTake.Of(r, cancellationToken);
        // ample 3: the sum of the crossfaded stretches as a float, no rounding and no clip (the recording itself is read as 16 bits)
        byte[] audio = InstrumentOut.Floats(BlockType, r) && take is IFloatFrameSource floating
            ? FrameSources.EncodeFloat(floating, r.SampleRate, cancellationToken)
            : FrameSources.Encode(take, r.SampleRate, cancellationToken);
        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", audio), new RenderOutput("out", audio)]);
    }
}

/// <summary>
/// The take of an ambience block as a function of the frame (W23): the stretches are drawn once (where each starts in the take, where in the recording and
/// how long), and a frame is the sum of the one or two stretches under it, added in the order Build added them (a sum of doubles depends on its order).
/// </summary>
internal sealed class AmbienceTake : IFloatFrameSource
{
    private readonly short[] left;
    private readonly short[] right;
    private readonly long[] at;
    private readonly int[] begin;
    private readonly int[] lengths;
    private readonly int fade;
    private readonly SampleMath math;   // the maths of the fades: the block's math word (#2515)
    private readonly long offset;
    private readonly long need;

    private AmbienceTake(short[] left, short[] right, bool stereo, long[] at, int[] begin, int[] lengths, int fade, long offset, long need, long total, SampleMath math)
    {
        this.math = math;
        this.left = left;
        this.right = right;
        Channels = stereo ? 2 : 1;
        this.at = at;
        this.begin = begin;
        this.lengths = lengths;
        this.fade = fade;
        this.offset = offset;
        this.need = need;
        Length = total;
    }

    /// <inheritdoc />
    public int Channels { get; }

    /// <inheritdoc />
    public long Length { get; }

    /// <summary>The take of an ambience block (silence when it is off); the errors are Build's.</summary>
    /// <param name="r">The request.</param>
    /// <param name="cancellationToken">Stops a long draw.</param>
    /// <returns>The take.</returns>
    /// <exception cref="AmpleException">AMP5350 when the file is missing, cannot be used or is too short.</exception>
    public static IFrameSource Of(RenderRequest r, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(r);
        string Text(string name) => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v ? v : r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        double Num(string name, double fallback) => double.TryParse(new string(Text(name).TakeWhile(c => char.IsDigit(c) || c is '.' or '-').ToArray()), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;
        int total = r.BarCount * r.SamplesPerBar;
        int startBar = r.Block.Parts.Count > 0 ? r.Block.Parts[0].At : 1;
        long offset = -r.BarStart(startBar);
        string value = Text("file");
        if (Text("enabled") == "off" || string.IsNullOrEmpty(value))
        {
            if (string.IsNullOrEmpty(value) && Text("enabled") != "off")
            {
                throw new AmpleException("AMP5350", "The ambience block has no file: choose a recording of the project.");
            }

            return new SilenceTake(total);
        }

        string path = ImportAudioRenderer.FileOf(r.ProjectRoot, r.Block, r.AmpleRoot)
            ?? throw ProjectFileMessages.NotInProject($"The audio file '{value}'", value, r.ProjectRoot, ProjectFileWhere.Of(r));
        byte[] bytes = AudioFile.ReadWav(path, cancellationToken);
        short[] sl, sr;
        bool exact = !FileRead.Word.IsLegacy(r.Block);   // ample 4: every file keeps its channels; @ample:file-read
        bool stereo = !exact && ChannelAudio.IsStereo(bytes) && BitConverter.ToInt32(bytes, 24) == r.SampleRate && BitConverter.ToInt16(bytes, 34) == 16;
        try
        {
            if (exact)
            {
                SoundFileReader file = SoundFileReader.Open(bytes, r.SampleRate);
                stereo = file.Channels == 2;
                sl = file.Shorts(0, 0, file.Length, stop: cancellationToken);
                sr = stereo ? file.Shorts(1, 0, file.Length, stop: cancellationToken) : sl;
            }
            else if (stereo)
            {
                StereoBuffer b = StereoWav.Decode(bytes).Buffer;
                sl = b.Left;
                sr = b.Right;
            }
            else
            {
                sl = SampleSet.ReadWav(bytes, r.SampleRate);
                sr = sl;
            }
        }
        catch (InvalidDataException ex)
        {
            throw new AmpleException("AMP5350", $"The audio file '{value}' cannot be used: {ex.Message}");
        }

        (int from, int to) = AudioCut.Range(sl.Length, r.SampleRate, Text("start"), Text("end"), null, null);
        int available = to - from;
        if (available < 256)
        {
            throw new AmpleException("AMP5350", "The ambience block needs a recording of at least a few seconds.");
        }

        int fade = Math.Clamp((int)(Num("crossfade", 3) * r.SampleRate), 64, available / 3);
        int segment = Math.Clamp((int)(Num("segment", 12) * r.SampleRate), fade * 2, available);
        double variation = Math.Clamp(Num("variation", 40), 0, 90) / 100;
        ulong state = r.Seed == 0 ? 0x2545F4914F6CDD1DUL : r.Seed;
        double Next()
        {
            state ^= state << 13;
            state ^= state >> 7;
            state ^= state << 17;
            return (state >> 11) / (double)(1UL << 53);
        }

        // the stretches as Build draws them: each starts under the tail of the one before
        long need = offset + total;
        List<long> starts = [];
        List<int> begins = [];
        List<int> lengths = [];
        long written = 0;
        while (written < need)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int length = Math.Clamp((int)(segment * (1 + ((Next() * 2) - 1) * variation)), fade * 2, available);
            int begin = from + (int)(Next() * Math.Max(0, available - length));
            long at = starts.Count == 0 ? 0 : written - fade;
            starts.Add(at);
            begins.Add(begin);
            lengths.Add(length);
            written = at + length;
        }

        return new AmbienceTake(sl, sr, stereo, [.. starts], [.. begins], [.. lengths], fade, offset, need, total, SampleMath.Of(r));
    }

    /// <inheritdoc />
    public float FloatAt(long frame, int channel)
    {
        long g = offset + frame;
        if (frame < 0 || frame >= Length || g < 0 || g >= need) return 0;
        short[] source = channel == 0 || Channels == 1 ? left : right;
        int found = Array.BinarySearch(at, g);
        int last = found >= 0 ? found : ~found - 1;
        if (last < 0) return 0;
        double sum = 0;
        if (last > 0) sum = Add(sum, last - 1, g, source);
        sum = Add(sum, last, g, source);
        return (float)(sum / 32768.0);
    }

    /// <inheritdoc />
    public short At(long frame, int channel)
    {
        long g = offset + frame;
        if (frame < 0 || frame >= Length || g < 0 || g >= need) return 0;
        short[] source = channel == 0 || Channels == 1 ? left : right;
        int found = Array.BinarySearch(at, g);
        int last = found >= 0 ? found : ~found - 1;
        if (last < 0) return 0;
        double sum = 0;
        if (last > 0) sum = Add(sum, last - 1, g, source);
        sum = Add(sum, last, g, source);
        return FixedAudio.Clip((long)Math.Round(sum));
    }

    // the part of stretch k at take frame g, added as Build added it (a stretch after the first fades in, every stretch fades out at its end)
    private double Add(double sum, int k, long g, short[] source)
    {
        long i = g - at[k];
        int length = lengths[k];
        if (i < 0 || i >= length) return sum;
        double gain = 1;
        if (k > 0 && i < fade)
        {
            gain = math.Sin(Math.PI / 2 * i / fade);
        }

        double tail = length - i <= fade ? math.Cos(Math.PI / 2 * (fade - (length - i)) / fade) : 1;
        double g2 = gain * tail;
        return sum + (source[begin[k] + i] * g2);
    }
}
