using Ample.Audio.Voice;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>The synth 2.0 path of the synth block (plan instrument-depth ID06): a block with sections is played by <see cref="SynthEngine"/>; one without is the 1.x synth.</summary>
internal sealed partial class SynthRenderer
{
    /// <summary>Everything a synth 2.0 block plays from, read once from the request: the build renders it, the live twin (plan instrument-depth ID15) plays it on.</summary>
    /// <param name="Patch">The patch.</param>
    /// <param name="Notes">The notes of the take.</param>
    /// <param name="Tables">Wavetables by name.</param>
    /// <param name="Samples">Recordings of sample oscillators.</param>
    /// <param name="OperatorSamples">Recordings of sample operators, or null.</param>
    /// <param name="FilterCurves">Cutoff and resonance curves per filter, per frame of the take.</param>
    /// <param name="Sidechain">The key input, or null.</param>
    /// <param name="Bpm">The tempo.</param>
    /// <param name="BeatsPerBar">Beats per bar.</param>
    /// <param name="SongStart">The frame of the song the take starts at.</param>
    /// <param name="Cc">The controller lanes of the notes, or null.</param>
    internal sealed record Setup(
        SynthPatch Patch, List<SynthNoteIn> Notes, Dictionary<string, Wavetable> Tables, Dictionary<int, SampleRecording> Samples,
        Dictionary<int, SampleRecording>? OperatorSamples, List<(double[]? Cutoff, double[]? Resonance)> FilterCurves, double[]? Sidechain, double Bpm, int BeatsPerBar,
        long SongStart, CcLanes? Cc);

    /// <summary>Reads a synth 2.0 block of a request: the patch, the notes, the files and the curves (one rule for the build and the live twin).</summary>
    internal static Setup Prepare(RenderRequest r, Func<string, string> text, int rate, int length)
    {
        double gainDb = Decibels.Hundredths(text("gain"), -600) / 100.0;
        SynthPatch patch = SynthPatchReader.Read(r.Block.Name, r.Block.Sections, r.Template.Sections, rate, gainDb, out SynthPatchReader.Files files, SampleMath.Of(r),
            allowFollow: r.Inputs.ContainsKey("key"), centredPulse: !PulseOffset.Word.IsLegacy(r.Block));
        patch = patch with { Tuning = VoiceTuning.Load(r.ProjectRoot, r.Block.Name, patch.TuningFile, patch.TuningRoot) };
        if (r.Span is not null) patch = patch with { Lfos = RenderClock.OnClock(patch.Lfos, r.Span, r.FreeOnSong) };
        (List<SynthNote> voices, Dictionary<int, List<(int Start, int End, int Pitch)>> slidePaths) = VoicesOf(
            r.Inputs.GetValueOrDefault("notes"), r.FirstBar, r.BarCount, r.SamplesPerBar, r.BeatsPerBarDecimal, rate, TieJoin.FramesOf(r), patch.StartNearest, patch.StartOffset,
            r.ExactSamplesPerBar);
        List<SynthNoteIn> notes = [.. voices.Select((n, i) => new SynthNoteIn(n.Start, n.Held, n.Pitch, n.Velocity, n.Pan, n.Fine, n.Release, n.Cut, slidePaths.GetValueOrDefault(i),
            n.X / 100.0, n.Y / 100.0, n.Pressure / 100.0, (n.Timbre - 50) / 50.0, n.Gain / 10.0, n.Curves, n.Channel))];
        Dictionary<string, Wavetable> tables = [];
        foreach (string name in files.Tables.Values.Distinct(StringComparer.Ordinal)) tables[name] = Wavetable.FromSamples(ReadSamples(r, name));
        Dictionary<int, SampleRecording> samples = files.Samples.ToDictionary(p => p.Key, p => ReadSampleRecording(r, p.Value));
        Dictionary<int, SampleRecording>? operatorSamples = files.OperatorSamples?.ToDictionary(p => p.Key, p => ReadSampleRecording(r, p.Value));
        List<(double[]?, double[]?)> filterCurves = [.. patch.Filters.Select(f => (
            f.CutoffCurve is null ? null : CurveReader.PerSample(f.CutoffCurve, r.SamplesPerBar, rate, r.FirstBar, length, 20, 20000),
            f.ResonanceCurve is null ? null : CurveReader.PerSample(f.ResonanceCurve, r.SamplesPerBar, rate, r.FirstBar, length, 0, 100)))];
        double[]? sidechain = r.Inputs.TryGetValue("key", out byte[]? key) ? KeySamples(key, length) : null;
        double bpm = rate * 60.0 * r.BeatsPerBar / r.SamplesPerBar;
        return new Setup(patch, notes, tables, samples, operatorSamples, filterCurves, sidechain, bpm, (int)r.BaseBeats, r.FreeStart((long)(r.FirstBar - 1) * r.SamplesPerBar),
            CcLanes.Read(r.Inputs.GetValueOrDefault("notes"), r.FirstBar, r.SamplesPerBar, rate, length));
    }

    private static IReadOnlyList<RenderOutput> RenderTwo(RenderRequest r, Func<string, string> text, int rate, int length, CancellationToken cancellationToken)
    {
        Setup s = Prepare(r, text, rate, length);
        (double[] left, double[] right) = SynthEngine.Render(
            s.Patch, s.Notes, length, rate, r.Seed, s.Bpm, s.BeatsPerBar, s.SongStart, s.Sidechain, s.Tables, s.Samples, s.OperatorSamples, s.FilterCurves, s.Cc);
        if (FloatTake.Makes("synth", true, r.FloatMode))
        {
            // ample 2: the voices stay float (no 16-bit step here); the master rounds once
            float[] fl = new float[length], fr = new float[length];
            for (int i = 0; i < length; i++)
            {
                fl[i] = (float)left[i];
                fr[i] = (float)right[i];
            }

            return [new RenderOutput("audio", FloatTake.Encode(fl, fr, rate))];
        }

        short[] l = new short[length], rr = new short[length];
        for (int i = 0; i < length; i++)
        {
            l[i] = Pcm(left[i]);
            rr[i] = Pcm(right[i]);
        }

        byte[] audio = StereoWav.Encode(new StereoBuffer(l, rr), rate);
        return [new RenderOutput("audio", audio)];
    }

    private const long MaxFileBytes = 64L * 1024 * 1024;

    private static double[] KeySamples(byte[] key, int length)
    {
        short[] samples = Wav.Decode(key).Samples;
        double[] result = new double[length];
        for (int i = 0; i < Math.Min(length, samples.Length); i++) result[i] = samples[i] / 32768.0;
        return result;
    }

    private static short Pcm(double x) => (short)Math.Clamp(Math.Round(x * 32768.0), short.MinValue, short.MaxValue);

    private static double[] ReadSamples(RenderRequest r, string name) => ReadSampleRecording(r, name).Frames;

    private static SampleRecording ReadSampleRecording(RenderRequest r, string name)
    {
        string path = EngineFiles.Resolve(r.ProjectRoot, name);
        if (!File.Exists(path)) throw new AmpleException("AMP5351", $"{r.Block.Name}: the file {name} was not found in the project");
        if (new FileInfo(path).Length > MaxFileBytes) throw new AmpleException("AMP5351", $"{r.Block.Name}: the file {name} is larger than 64 MiB");
        return DecodeSampleRecording(File.ReadAllBytes(path), r.Block.Name, name);
    }

    /// <summary>The samples of a WAV file of a synth 2.0 (a wavetable or a sample): 16-bit PCM, mono or stereo (the integer mean of both channels),
    /// the data chunk found by walking the chunks (a LIST chunk in front of it is skipped). Anything else is refused with AMP5351.
    /// The twin is web/lib/voice-files.mjs; spec-tests/synth-files/cases.json is the table both read.</summary>
    internal static double[] DecodeFile(byte[] bytes, string block, string name) => DecodeSampleRecording(bytes, block, name).Frames;

    /// <summary>As <see cref="DecodeFile"/>, with the sample rate of the fmt chunk: a sample plays at the rate it was recorded at (#1839).</summary>
    internal static SampleRecording DecodeSampleRecording(byte[] bytes, string block, string name)
    {
        AmpleException Refuse(string why) => new("AMP5351", $"{block}: the file {name} {why}");
        if (bytes.Length > MaxFileBytes) throw Refuse("is larger than 64 MiB");
        if (bytes.Length < 12 || bytes[0] != 'R' || bytes[1] != 'I' || bytes[2] != 'F' || bytes[3] != 'F' || bytes[8] != 'W' || bytes[9] != 'A' || bytes[10] != 'V' || bytes[11] != 'E')
        {
            throw Refuse("is not a WAV file");
        }

        int channels = 0, dataAt = -1, dataLength = 0;
        uint rate = 0;
        for (int pos = 12; pos + 8 <= bytes.Length;)
        {
            long size = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(pos + 4));
            string id = System.Text.Encoding.ASCII.GetString(bytes, pos, 4);
            if (id == "fmt ")
            {
                if (size < 16 || pos + 8 + 16 > bytes.Length) throw Refuse("has a damaged fmt chunk");
                int format = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(pos + 8));
                channels = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(pos + 10));
                rate = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(pos + 12));
                int bits = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(pos + 22));
                if (format != 1 || bits != 16) throw Refuse($"is not 16-bit PCM (format {format}, {bits} bits)");
                if (channels is not (1 or 2)) throw Refuse($"has {channels} channels; mono or stereo is read");
            }
            else if (id == "data")
            {
                dataAt = pos + 8;
                dataLength = (int)Math.Min(size, bytes.Length - dataAt);
                break;
            }

            long next = pos + 8 + size + (size & 1);
            if (next > bytes.Length) break;
            pos = (int)next;
        }

        if (channels == 0) throw Refuse("has no fmt chunk before its data");
        if (dataAt < 0) throw Refuse("has no data chunk");
        int frames = dataLength / (2 * channels);
        double[] result = new double[frames];
        for (int i = 0; i < frames; i++)
        {
            int left = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(dataAt + (i * 2 * channels)));
            int right = channels == 2 ? System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(dataAt + (i * 4) + 2)) : left;
            result[i] = (channels == 2 ? (left + right) >> 1 : left) / 32768.0;
        }

        return new SampleRecording(result, rate > int.MaxValue ? 0 : (int)rate);
    }
}
