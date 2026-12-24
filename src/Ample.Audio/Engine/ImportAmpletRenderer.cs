using Ample.Core.Abstractions;

namespace Ample.Audio.Engine;

/// <summary>
/// The import-amplet block: plays the take of another song's output that the build made first (BuildEngine, input "song"), from the block's first bar for
/// its bars. A song shorter than the block ends in silence; a longer one is cut at the end of the block.
/// </summary>
internal sealed class ImportAmpletRenderer : IBlockRenderer
{
    public string BlockType => "import-amplet";
    public string Id => "builtin.import-amplet";
    public string Version => "1";

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Inputs.TryGetValue("song", out byte[]? song) || song.Length == 0)
        {
            throw new AmpleException("AMP5401", $"'{request.Block.Name}' has no take of the song it imports.");
        }

        if (FloatTake.Makes(BlockType, false, request.FloatMode)) return ValueTask.FromResult<IReadOnlyList<RenderOutput>>(FloatOf(request, song));
        (StereoBuffer buffer, int rate) = ChannelAudio.Decode(song);
        // a pair: the left side is the (left or mono) channel of the first output, the right side that of the second
        bool pair = request.Inputs.TryGetValue("right", out byte[]? second) && second.Length > 0;
        short[]? sideRight = null;
        if (pair)
        {
            (StereoBuffer other, int otherRate) = ChannelAudio.Decode(second!);
            if (otherRate != rate) throw new AmpleException("AMP5401", $"The two sides of '{request.Block.Name}' were built at {rate} and {otherRate} Hz.");
            // the two sides are two chosen outputs: each keeps its own length (the shorter one is zero-padded on its own)
            sideRight = other.Left;
        }

        if (rate != request.SampleRate) throw new AmpleException("AMP5401", $"The imported song was built at {rate} Hz, this build runs at {request.SampleRate} Hz.");
        // a part (bars a..b or a section) starts at its first bar of the song and stops at its end: no tail after the cut
        short[] sourceRight = sideRight ?? buffer.Right;
        (int from, int available) = Part(request, buffer.Left.Length);
        (int fromRight, int availableRight) = Part(request, sourceRight.Length);
        int length = request.BarCount * request.SamplesPerBar;
        short[] left = new short[length], right = new short[length];
        Array.Copy(buffer.Left, from, left, 0, Math.Min(length, available));
        Array.Copy(sourceRight, fromRight, right, 0, Math.Min(length, availableRight));
        // a mono song stays mono (the same samples, half the take)
        byte[] audio = pair || ChannelAudio.IsStereo(song) ? StereoWav.Encode(new StereoBuffer(left, right), rate) : Wav.Encode(left, rate, cancellationToken);
        // the provenance of the imported song (file, text hash, ample N, steps, seed, tempo, output, inner take) stays with the take
        string? provenance = request.Inputs.TryGetValue("provenance", out byte[]? p) ? System.Text.Encoding.UTF8.GetString(p) : null;
        List<RenderOutput> outputs = [new RenderOutput("audio", audio) { MetadataJson = provenance }];
        // an older ample N: the info line of the block, also when the take comes from the cache
        if (request.Inputs.TryGetValue("note", out byte[]? note)) outputs.Add(new RenderOutput("report", note));
        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>(outputs);
    }

    // ample 3: the take as it is (a float take stays float, a 16-bit take of an older inner song divides by 32768, exactly), cut and placed like the 16-bit path
    private static List<RenderOutput> FloatOf(RenderRequest request, byte[] song)
    {
        (float[] firstLeft, float[] firstRight, bool stereo, int rate) = FloatTake.Decode(song);
        float[] left = firstLeft, right = stereo ? firstRight : firstLeft;
        bool pair = request.Inputs.TryGetValue("right", out byte[]? second) && second.Length > 0;
        if (pair)
        {
            (float[] otherLeft, _, _, int otherRate) = FloatTake.Decode(second!);
            if (otherRate != rate) throw new AmpleException("AMP5401", $"The two sides of '{request.Block.Name}' were built at {rate} and {otherRate} Hz.");
            right = otherLeft;   // each side keeps its own length
        }

        if (rate != request.SampleRate) throw new AmpleException("AMP5401", $"The imported song was built at {rate} Hz, this build runs at {request.SampleRate} Hz.");
        (int from, int available) = Part(request, left.Length);
        (int fromRight, int availableRight) = Part(request, right.Length);
        int length = request.BarCount * request.SamplesPerBar;
        float[] outLeft = new float[length], outRight = new float[length];
        Array.Copy(left, from, outLeft, 0, Math.Min(length, available));
        Array.Copy(right, fromRight, outRight, 0, Math.Min(length, availableRight));
        byte[] audio = FloatTake.Encode(outLeft, pair || stereo ? outRight : null, rate);
        string? provenance = request.Inputs.TryGetValue("provenance", out byte[]? p) ? System.Text.Encoding.UTF8.GetString(p) : null;
        List<RenderOutput> outputs = [new RenderOutput("audio", audio) { MetadataJson = provenance }];
        if (request.Inputs.TryGetValue("note", out byte[]? note)) outputs.Add(new RenderOutput("report", note));
        return outputs;
    }

    /// <summary>The first sample of the part in the song and how many samples of it there are (the whole song when there is no part).</summary>
    private static (int From, int Count) Part(RenderRequest request, int songLength)
    {
        if (!request.Inputs.TryGetValue("part", out byte[]? part)) return (0, songLength);
        string text = System.Text.Encoding.UTF8.GetString(part);
        bool frames = text.StartsWith("frames ", StringComparison.Ordinal);   // an imported song with later tempos or meters: its clock has done the counting
        long[] p = [.. (frames ? text["frames ".Length..] : text).Split(' ').Select(v => long.Parse(v, System.Globalization.CultureInfo.InvariantCulture))];
        if (frames) return ((int)Math.Min(songLength, p[0]), (int)(Math.Min(songLength, p[1]) - Math.Min(songLength, p[0])));
        // the bar of the imported song: its own tempo and meter, at this build's rate (the take was built at it)
        long bar = FixedAudio.SamplesPerBar(request.SampleRate, p[2], (int)p[3], (int)p[4]);
        long from = Math.Min(songLength, (p[0] - 1) * bar), end = Math.Min(songLength, (p[1] - 1) * bar);
        return ((int)from, (int)(end - from));
    }
}
