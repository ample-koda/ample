using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// The import-audio block: plays a WAV file of the project (for example a take made with the microphone recorder) from the start of the block. The file is part of the plan of the
/// take (its hash), so replacing the file makes a new take. A 16-bit stereo file at the rate of the song keeps its stereo image; anything else is mixed to mono and resampled.
/// </summary>
internal sealed class ImportAudioRenderer : IBlockRenderer
{
    /// <summary>Whether a short excerpt of a WAV file is read without the rest of the file (on by default; the tests turn it off to compare with reading the whole file).</summary>
    internal bool WindowedReads { get; init; } = true;
    public string BlockType => "import-audio";

    public string Id => "builtin.import-audio";

    public string Version => "4";

    /// <summary>Resolves the project file a block names in its <c>file</c> parameter, or null when it names none.</summary>
    internal static string? FileOf(string? projectRoot, BlockNode block, string? ampleRoot = null)
    {
        string? value = block.Parameters.FirstOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"');
        // a convolution block can pick one of the impulse responses of the installed pack by name (ir room, hall, plate, church, street; real-stairwell, garage, car, basement, microverb come from the impulse-responses-real pack)
        if (block.Type == "convolution" && block.Parameters.FirstOrDefault(p => p.Name == "ir")?.Value.Trim().Trim('"') is { Length: > 0 } preset && preset != "file")
        {
            value = preset.StartsWith("real-", StringComparison.Ordinal) ? "pack:impulse-responses-real/" + preset[5..] : "pack:impulse-responses/" + preset;
        }

        if (projectRoot is null || string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (value.StartsWith("pack:", StringComparison.Ordinal))
        {
            // pack:impulse-responses/hall: a WAV of an installed audio pack (free/ or licensed/), see 'ample packs list'
            string name = value[5..].Replace('\\', '/');
            if (name.Contains("..", StringComparison.Ordinal) || !name.Contains('/', StringComparison.Ordinal)) return null;
            if (!name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) name += ".wav";
            foreach (string tier in new[] { "free", "licensed" })
            {
                string? found = Ample.Audio.IO.AmpleHome.LookupPackFile(Ample.Audio.IO.AmpleHome.DefaultPath(), ampleRoot, projectRoot, tier + "/" + name).Path;
                if (found is not null && File.Exists(found)) return found;
            }

            return null;
        }

        string full = EngineFiles.Resolve(projectRoot, value);
        return File.Exists(full) ? full : null;
    }

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
    {
        if (FloatTake.Makes(BlockType, false, r.FloatMode) && FloatOf(r) is { } floating) return ValueTask.FromResult(floating);
        ImportTake take = TakeOf(r, WindowedReads);
        bool[] seam = new bool[take.Left.Length];
        short[] left = Placed(take.Left, seam);
        short[]? right = take.Right is { } other ? Placed(other, null) : null;
        return ValueTask.FromResult(Outputs(left, right, seam, r.SampleRate));
    }

    /// <summary>
    /// The float path (ample 3): a WAV of 24 bits or more, or a float WAV, at the song's rate, played once (no loop, no crossfade) keeps its depth as a float take.
    /// Other files (16 bit, another rate, a loop) go the 16-bit way, where the reading, the resampling and the loop maths are.
    /// </summary>
    private static IReadOnlyList<RenderOutput>? FloatOf(RenderRequest r)
    {
        if (FloatPlaced(r) is not { } placed) return null;
        int length = r.BarCount * r.SamplesPerBar;
        byte[] audio = FloatTake.Encode(placed.Left, placed.Right, r.SampleRate);
        byte[] silent = FloatTake.Encode(new float[length], placed.Right is null ? null : new float[length], r.SampleRate);
        return [new RenderOutput("audio", audio), new RenderOutput("body", audio), new RenderOutput("loop-region", silent)];
    }

    /// <summary>
    /// The placed floats of the float path (<see cref="FloatOf"/>): what Build encodes as the float take, and what the live twin plays. Null when the file takes the 16-bit way.
    /// The file is read here, so a twin makes it off the audio thread.
    /// </summary>
    /// <param name="r">The request.</param>
    /// <returns>The left (or only) channel and the right one of a stereo file, or null.</returns>
    internal static (float[] Left, float[]? Right)? FloatPlaced(RenderRequest r)
    {
        string Param(string name) => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value ?? string.Empty;
        if (Param("loop") == "on" || (AudioCut.SamplesOf(Param("crossfade"), r.SampleRate, r.SamplesPerBar, r.BeatsPerBar) ?? 0) > 0) return null;
        string? path = FileOf(r.ProjectRoot, r.Block);
        if (path is null) return null;
        (float[] Left, float[]? Right, int Rate, int Bits)? file = FloatWavReader.Read(File.ReadAllBytes(path));
        if (file is not { } read || read.Rate != r.SampleRate || read.Bits < 24) return null;
        (int Start, int End) range = AudioCut.Range(read.Left.Length, r.SampleRate, Param("start"), Param("end"), null, null);
        int length = r.BarCount * r.SamplesPerBar;
        int startBar = r.Block.Parts.Count > 0 ? r.Block.Parts[0].At : 1;
        long offset = (long)(r.FirstBar - startBar) * r.SamplesPerBar;
        string shiftText = Param("offset").Trim().Trim('"');
        if (shiftText.Length > 0)
        {
            bool beats = shiftText.EndsWith("beats", StringComparison.OrdinalIgnoreCase) || shiftText.EndsWith("beat", StringComparison.OrdinalIgnoreCase);
            string number = new([.. shiftText.TakeWhile(c => char.IsDigit(c) || c is '.' or '-' or '+')]);
            if (double.TryParse(number, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double shift))
            {
                offset -= (long)Math.Round(beats ? shift * r.SamplesPerBar / r.BeatsPerBar : shift * r.SampleRate);
            }
        }

        float[] Place(float[] source)
        {
            float[] placed = new float[length];
            for (int i = 0; i < length; i++)
            {
                long at = i - offset + range.Start;
                if (at >= range.Start && at < range.End) placed[i] = source[at];
            }

            return placed;
        }

        float[] left = Place(read.Left);
        float[]? right = read.Right is null ? null : Place(read.Right);
        return (left, right);
    }

    /// <summary>The float take of an import-audio block as a function of the place (ample 3): the floats of <see cref="FloatPlaced"/>, read once.</summary>
    /// <param name="Left">The left (or only) channel.</param>
    /// <param name="Right">The right channel, or null for a mono file.</param>
    internal sealed record FloatImportTake(float[] Left, float[]? Right) : IFloatFrameSource
    {
        /// <inheritdoc />
        public int Channels => Right is null ? 1 : 2;

        /// <inheritdoc />
        public long Length => Left.Length;

        /// <inheritdoc />
        public short At(long frame, int channel) => FloatTake.Round(FloatAt(frame, channel));

        /// <inheritdoc />
        public float FloatAt(long frame, int channel) => (channel == 0 || Right is null ? Left : Right)[frame];
    }

    // Build's way of writing a placed channel: every place through the function the twin asks (W23)
    private static short[] Placed(AudioCut.Placement placed, bool[]? seam)
    {
        short[] result = new short[placed.Length];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = placed.At(i, out bool join);
            if (seam is not null && join) seam[i] = true;
        }

        return result;
    }

    /// <summary>The take of an import-audio block as a function of the place (W23): the file read once (as Build reads it), placed per channel.</summary>
    /// <param name="Left">The left (or only) channel.</param>
    /// <param name="Right">The right channel of a stereo file at the song's rate, or null.</param>
    internal sealed record ImportTake(AudioCut.Placement Left, AudioCut.Placement? Right) : IFrameSource
    {
        /// <inheritdoc />
        public int Channels => Right is null ? 1 : 2;

        /// <inheritdoc />
        public long Length => Left.Length;

        /// <inheritdoc />
        public short At(long frame, int channel) => (channel == 0 || Right is null ? Left : Right).At(frame, out _);
    }

    /// <summary>Reads the file of an import-audio block and places it (the errors are Build's).</summary>
    /// <param name="r">The request.</param>
    /// <param name="windowedReads">Whether a short excerpt is read without the rest of the file.</param>
    /// <returns>The take.</returns>
    /// <exception cref="AmpleException">AMP5350 when the file is missing or cannot be used.</exception>
    internal static ImportTake TakeOf(RenderRequest r, bool windowedReads = true)
    {
        string? value = r.Block.Parameters.FirstOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"');
        if (string.IsNullOrEmpty(value))
        {
            throw new AmpleException("AMP5350", "The import-audio block has no file: choose a WAV file of the project.");
        }

        string? path = FileOf(r.ProjectRoot, r.Block) ?? throw ProjectFileMessages.NotInProject($"The audio file '{value}'", value, r.ProjectRoot, ProjectFileWhere.Of(r));
        // only a stretch of the file can be used (start and end in seconds), and it can repeat to fill the block
        string Param(string name) => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value ?? string.Empty;
        // a short excerpt of a long WAV file reads only its own frames; what is measured from the start of the file (the loop points) is moved by where the excerpt begins (issue 293)
        (byte[] bytes, int windowStart, bool windowed) = windowedReads ? AudioFile.ReadWavWindow(path, r.SampleRate, Param("start"), Param("end")) : (AudioFile.ReadWav(path), 0, false);
        int length = r.BarCount * r.SamplesPerBar;
        int startBar = r.Block.Parts.Count > 0 ? r.Block.Parts[0].At : 1;
        long offset = (long)(r.FirstBar - startBar) * r.SamplesPerBar;
        bool loop = Param("loop") == "on";
        int fade = Math.Min(AudioCut.SamplesOf(Param("crossfade"), r.SampleRate, r.SamplesPerBar, r.BeatsPerBar) ?? 0, 10 * r.SampleRate);   // with loop on: the join of the repeat is crossfaded (seconds, beats or bars)
        AudioCut.FadeCurve curve = AudioCut.CurveOf(Param("crossfade_curve"));
        SampleMath math = SampleMath.Of(r);
        // loop_start and loop_end (seconds in the file): what lies before repeats never (an intro), what lies after plays once at the end of the block
        (int From, int To) LoopOf((int Start, int End) kept)
        {
            double? a = AudioCut.Seconds(Param("loop_start")), b = AudioCut.Seconds(Param("loop_end"));
            int from = a is double x ? Math.Clamp((int)Math.Round(x * r.SampleRate) - kept.Start - windowStart, 0, kept.End - kept.Start) : 0;
            int to = b is double y && y > 0 ? Math.Clamp((int)Math.Round(y * r.SampleRate) - kept.Start - windowStart, 0, kept.End - kept.Start) : -1;
            return (from, to > from ? to : -1);
        }

        // offset: where in the block the sound starts, in seconds ("1.5", "1.5s") or in beats ("2 beats"); a negative value cuts the start off
        string shiftText = Param("offset").Trim().Trim('"');
        if (shiftText.Length > 0)
        {
            bool beats = shiftText.EndsWith("beats", StringComparison.OrdinalIgnoreCase) || shiftText.EndsWith("beat", StringComparison.OrdinalIgnoreCase);
            string number = new([.. shiftText.TakeWhile(c => char.IsDigit(c) || c is '.' or '-' or '+')]);
            if (double.TryParse(number, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double shift))
            {
                offset -= (long)Math.Round(beats ? shift * r.SamplesPerBar / r.BeatsPerBar : shift * r.SampleRate);
            }
        }
        try
        {
            if (ChannelAudio.IsStereo(bytes) && BitConverter.ToInt32(bytes, 24) == r.SampleRate && BitConverter.ToInt16(bytes, 34) == 16)
            {
                StereoBuffer source = StereoWav.Decode(bytes).Buffer;
                (int Start, int End) both = AudioCut.Range(source.Length, r.SampleRate, windowed ? null : Param("start"), windowed ? null : Param("end"), null, null);
                AudioCut.Placement left = new(AudioCut.Take(source.Left, both), offset, length, loop, fade, curve, LoopOf(both).From, LoopOf(both).To, math);
                AudioCut.Placement right = new(AudioCut.Take(source.Right, both), offset, length, loop, fade, curve, LoopOf(both).From, LoopOf(both).To, math);
                return new ImportTake(left, right);
            }

            short[] mono = SampleSet.ReadWav(bytes, r.SampleRate);
            (int Start, int End) one = AudioCut.Range(mono.Length, r.SampleRate, windowed ? null : Param("start"), windowed ? null : Param("end"), null, null);
            return new ImportTake(new AudioCut.Placement(AudioCut.Take(mono, one), offset, length, loop, fade, curve, LoopOf(one).From, LoopOf(one).To, math), null);
        }
        catch (InvalidDataException ex)
        {
            throw new AmpleException("AMP5350", $"The audio file '{value}' cannot be used: {ex.Message}");
        }
    }

    /// <summary>The three outputs of a loop: audio (the whole loop), body (the loop with its joins silent) and loop-region (only the joins, silent elsewhere); body plus loop-region is audio, sample for sample.</summary>
    private static IReadOnlyList<RenderOutput> Outputs(short[] left, short[]? right, bool[] seam, int rate)
    {
        byte[] Encode(short[] l, short[]? r) => r is null ? Wav.Encode(l, rate) : StereoWav.Encode(new StereoBuffer(l, r), rate);
        short[] Mask(short[] x, bool joins) => [.. x.Select((v, i) => seam[i] == joins ? v : (short)0)];
        return [new RenderOutput("audio", Encode(left, right)), new RenderOutput("body", Encode(Mask(left, false), right is null ? null : Mask(right, false))), new RenderOutput("loop-region", Encode(Mask(left, true), right is null ? null : Mask(right, true)))];
    }
}
