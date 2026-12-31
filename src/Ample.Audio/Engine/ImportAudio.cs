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
        r = r with { Stop = cancellationToken };
        if (FloatTake.Makes(BlockType, false, r.FloatMode) && FloatOf(r) is { } floating) return ValueTask.FromResult(floating);
        ImportTake take = TakeOf(r, WindowedReads);
        bool[] seam = new bool[take.Left.Length];
        short[] left = Placed(take.Left, seam);
        short[]? right = take.Right is { } other ? Placed(other, null) : null;
        return ValueTask.FromResult(Outputs(left, right, seam, r.SampleRate));
    }

    /// <summary>
    /// The float path (ample 3): a WAV of 24 bits or more, or a float WAV, at the song's rate, played once (no loop, no crossfade) keeps its depth as a float take; from ample 4 on a
    /// WAV at another rate too (<see cref="FileRead"/>). Other files (16 bit, a loop, an mp3) go the 16-bit way, where the loop maths are.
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
        if (Param("loop") == "on" || (AudioCut.SamplesOf(Param("crossfade"), r.SampleRate, r.BaseBar, r.BaseBeats) ?? 0) > 0) return null;
        string? path = FileOf(r.ProjectRoot, r.Block);
        if (path is null) return null;
        byte[] bytes = File.ReadAllBytes(path);
        bool exact = !FileRead.Word.IsLegacy(r.Block);
        SoundFileReader? file = exact ? SoundFileReader.TryOpen(bytes, r.SampleRate) : null;
        (float[] Left, float[]? Right, int Rate, int Bits)? whole = exact ? null : FloatWavReader.Read(bytes);
        // ample 3 kept the depth only of a file at the rate of the song; a file that is taken to another rate has more than 16 bits too; @ample:file-read
        if (exact ? file is null || (file.AtRate && file.Bits < 24) : whole is not { } old3 || old3.Rate != r.SampleRate || old3.Bits < 24) return null;
        (int Start, int End) range = AudioCut.Range(file?.Length ?? whole!.Value.Left.Length, r.SampleRate, Param("start"), Param("end"), null, null);
        int length = r.BarCount * r.SamplesPerBar;
        long shift = ShiftOf(r);
        IReadOnlyList<Stretch> stretches = StretchesOf(r, length);
        // ample 3 counted the offset and the place of the first clip the other way on this path only; @ample:file-start
        bool old = FileStart.IsLegacy(r.Block) && file?.AtRate != false, again = ClipPlaces.Of(r.Block) is not null;
        AudioCut.FadeCurve curve = AudioCut.CurveOf(Param("crossfade_curve"));
        SampleMath math = SampleMath.Of(r);

        if (!old) range = Heard(range, stretches, shift);

        float[] Place(float[] source, int first)
        {
            float[] placed = new float[length];
            for (int k = 0; k < stretches.Count; k++)
            {
                Stretch one = stretches[k];
                for (long i = Math.Max(0, one.From); i < Math.Min(length, one.From + one.Length); i++)
                {
                    long at = (old ? i + (again ? -one.Begin : one.Begin) + shift : i - one.Begin - shift) + range.Start;
                    float sound = at >= range.Start && at < range.End ? source[at - first] : 0;
                    if (i < one.FadeEnd)
                    {
                        // the clip before it is there already
                        (double In, double Out) w = AudioCut.Weights(curve, (i - one.From + 0.5) / (one.FadeEnd - one.From), math);
                        placed[i] = (float)((placed[i] * w.Out) + (sound * w.In));
                    }
                    else
                    {
                        placed[i] = sound;
                    }
                }

                // what is left of the clip before this one is not heard any more
                if (k == 0) continue;
                long end = Math.Min(length, one.From + one.Length), before = Math.Min(length, stretches[k - 1].From + stretches[k - 1].Length);
                if (before > end) Array.Clear(placed, (int)end, (int)(before - end));
            }

            return placed;
        }

        return file is null
            ? (Place(whole!.Value.Left, 0), whole.Value.Right is { } other ? Place(other, 0) : null)
            : (Place(file.Floats(0, range.Start, range.End, stop: r.Stop), range.Start), file.Channels == 2 ? Place(file.Floats(1, range.Start, range.End, stop: r.Stop), range.Start) : null);
    }

    // the part of a stretch of a file, played once, that the block has room for: the rest is not taken to the rate of the song
    private static (int Start, int End) Heard((int Start, int End) range, IReadOnlyList<Stretch> stretches, long shift)
    {
        long most = stretches.Max(s => s.From + s.Length - s.Begin) - shift;
        return (range.Start, (int)Math.Clamp(range.Start + most, range.Start, range.End));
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

    /// <summary>A stretch of the take in which the file plays from one beginning.</summary>
    /// <param name="From">The first frame of the stretch in the take.</param>
    /// <param name="Length">Its frames.</param>
    /// <param name="Begin">The frame of the take where the file begins (before its offset).</param>
    /// <param name="FadeEnd">The frame where the stretch before it has gone over into this one (<c>From</c> when they do not overlap). @ample:clip-crossfade</param>
    private readonly record struct Stretch(long From, long Length, long Begin, long FadeEnd);

    // the whole take from the first placement, or with `placements restart` one stretch for every placement; @ample:placements
    private static IReadOnlyList<Stretch> StretchesOf(RenderRequest r, int length)
    {
        if (ClipPlaces.Of(r.Block) is not { } places) return [new Stretch(0, length, r.BarStart(r.Block.Parts.Count > 0 ? r.Block.Parts[0].At : 1), 0)];
        int first = r.Block.Parts.Min(p => p.At);
        long From(int i) => r.BarStart(first + places[i].Offset);
        long End(int i) => r.BarStart(first + places[i].Offset + places[i].Bars);
        // two that overlap: the first goes over into the second for as long as both play, and at the latest when a third begins
        long FadeEnd(int i) => i == 0 ? From(i) : Math.Max(From(i), Math.Min(Math.Min(End(i - 1), End(i)), i + 1 < places.Count ? From(i + 1) : long.MaxValue));
        return [.. places.Select((_, i) => new Stretch(From(i), End(i) - From(i), From(i), FadeEnd(i)))];
    }

    // offset: where in the block the sound starts, in seconds ("1.5", "1.5s") or in beats ("2 beats"); a negative value cuts the start off
    private static long ShiftOf(RenderRequest r)
    {
        string text = (r.Block.Parameters.FirstOrDefault(p => p.Name == "offset")?.Value ?? string.Empty).Trim().Trim('"');
        bool beats = text.EndsWith("beats", StringComparison.OrdinalIgnoreCase) || text.EndsWith("beat", StringComparison.OrdinalIgnoreCase);
        string number = new([.. text.TakeWhile(c => char.IsDigit(c) || c is '.' or '-' or '+')]);
        return double.TryParse(number, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double shift)
            ? (long)Math.Round(beats ? shift * r.BaseBar / r.BaseBeats : shift * r.SampleRate) : 0;
    }

    /// <summary>
    /// One channel of the take: the file placed once, or once for every placement of the block, silent between them. Two placements that overlap flow into each other. No allocation in
    /// <see cref="At"/>.
    /// </summary>
    /// <param name="length">The frames of the take.</param>
    /// <param name="clips">Every stretch with the file in it, in order of time, and where the one before it is gone.</param>
    /// <param name="curve">The curve of the crossfade.</param>
    /// <param name="math">The maths of the block.</param>
    internal sealed class ClipPlacement(int length, (long From, long FadeEnd, AudioCut.Placement Sound)[] clips, AudioCut.FadeCurve curve, SampleMath math)
    {
        /// <summary>Gets the length in samples.</summary>
        public int Length => length;

        /// <summary>The sample at a place of the take, and whether it lies in a join of the loop.</summary>
        /// <param name="i">The place, from 0.</param>
        /// <param name="seam">Whether the place is in a join.</param>
        /// <returns>The sample.</returns>
        public short At(long i, out bool seam)
        {
            int low = 0, high = clips.Length - 1;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (clips[middle].From <= i) low = middle;
                else high = middle - 1;
            }

            short sound = clips[low].Sound.At(i - clips[low].From, out seam);
            if (i >= clips[low].FadeEnd) return sound;
            seam = false;   // the crossfade of two placements is no join of the loop
            short before = clips[low - 1].Sound.At(i - clips[low - 1].From, out _);
            return AudioCut.Blend(before, sound, AudioCut.Weights(curve, (i - clips[low].From + 0.5) / (clips[low].FadeEnd - clips[low].From), math));
        }
    }

    // Build's way of writing a placed channel: every place through the function the twin asks (W23)
    private static short[] Placed(ClipPlacement placed, bool[]? seam)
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
    /// <param name="Right">The right channel of a stereo file, or null.</param>
    internal sealed record ImportTake(ClipPlacement Left, ClipPlacement? Right) : IFrameSource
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
        (byte[] bytes, int windowStart, bool windowed) = windowedReads
            ? AudioFile.ReadWavWindow(path, r.SampleRate, Param("start"), Param("end"), r.Stop)
            : (AudioFile.ReadWav(path, r.Stop), 0, false);
        int length = r.BarCount * r.SamplesPerBar;
        bool loop = Param("loop") == "on";
        // with loop on: the join of the repeat is crossfaded (seconds, beats or bars)
        int fade = Math.Min(AudioCut.SamplesOf(Param("crossfade"), r.SampleRate, r.BaseBar, r.BaseBeats) ?? 0, 10 * r.SampleRate);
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

        long shift = ShiftOf(r);
        IReadOnlyList<Stretch> stretches = StretchesOf(r, length);
        ClipPlacement Place(short[] stretch, (int From, int To) points) => new(length,
            [.. stretches.Select(s => (s.From, s.FadeEnd, new AudioCut.Placement(stretch, s.From - s.Begin - shift, (int)s.Length, loop, fade, curve, points.From, points.To, math)))],
            curve,
            math);
        try
        {
            // ample 4: every file keeps its channels; @ample:file-read
            if (!FileRead.Word.IsLegacy(r.Block))
            {
                SoundFileReader file = SoundFileReader.Open(bytes, r.SampleRate);
                (int Start, int End) kept = AudioCut.Range(file.Length, r.SampleRate, windowed ? null : Param("start"), windowed ? null : Param("end"), null, null);
                (int From, int To) points = LoopOf(kept);
                if (!loop) kept = Heard(kept, stretches, shift);
                SoundFileReader.Loop? join = null;
                if (loop && kept.End > kept.Start)
                {
                    (int from, int to, int used) = AudioCut.LoopOf(kept.End - kept.Start, fade, points.From, points.To);
                    join = new(kept.Start + from, kept.Start + to, used);
                }

                ClipPlacement Side(int channel) => Place(file.Shorts(channel, kept.Start, kept.End, join, r.Stop), points);
                return new ImportTake(Side(0), file.Channels == 2 ? Side(1) : null);
            }

            if (ChannelAudio.IsStereo(bytes) && BitConverter.ToInt32(bytes, 24) == r.SampleRate && BitConverter.ToInt16(bytes, 34) == 16)
            {
                StereoBuffer source = StereoWav.Decode(bytes).Buffer;
                (int Start, int End) both = AudioCut.Range(source.Length, r.SampleRate, windowed ? null : Param("start"), windowed ? null : Param("end"), null, null);
                return new ImportTake(Place(AudioCut.Take(source.Left, both), LoopOf(both)), Place(AudioCut.Take(source.Right, both), LoopOf(both)));
            }

            short[] mono = SampleSet.ReadWav(bytes, r.SampleRate);
            (int Start, int End) one = AudioCut.Range(mono.Length, r.SampleRate, windowed ? null : Param("start"), windowed ? null : Param("end"), null, null);
            return new ImportTake(Place(AudioCut.Take(mono, one), LoopOf(one)), null);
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
