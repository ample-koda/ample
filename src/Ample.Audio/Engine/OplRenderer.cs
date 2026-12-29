using System.Globalization;
using Ample.Audio.Voice;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Speech;
using Ample.Tracker.Foundations;

namespace Ample.Audio.Engine;

/// <summary>
/// The opl block: an OPL3 chip (the FM chip of a Sound Blaster) as an instrument. Its sound comes from a preset, from an instrument file (<c>.sbi</c>, <c>.s3i</c>,
/// or the bytes as text) or from its own <c>op</c> sections; every option the block writes goes over what it starts from. Played by <see cref="OplEngine"/>, which
/// is also its streaming twin.
/// </summary>
internal sealed class OplRenderer : IBlockRenderer
{
    /// <summary>The block type, in one place.</summary>
    public const string Type = "opl";

    /// <summary>What the chip's sound is multiplied by at gain 0 dB: a note of the chip is about 20 dB softer than one of the other instruments.</summary>
    internal const double Level = 10;

    /// <summary>The largest instrument file that is read; a real one has at most a few hundred bytes.</summary>
    private const int MaxFileBytes = 64 * 1024;

    /// <inheritdoc/>
    public string BlockType => Type;

    /// <inheritdoc/>
    public string Id => "builtin.opl";

    /// <inheritdoc/>
    public string Version => "1";

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
    {
        int length = r.BarCount * r.SamplesPerBar;
        float[] left = new float[length], right = new float[length];
        double gain = 32768;
        if (SetUp(r, length) is ({ } engine, double found))
        {
            gain = found;
            for (int frame = 0; frame < length; frame += 4096)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int n = Math.Min(4096, length - frame);
                engine.Render(left.AsSpan(frame, n), right.AsSpan(frame, n));
            }
        }

        if (FloatTake.Makes(Type, r.Block.Sections.Count > 0, r.FloatMode)) return ValueTask.FromResult(InstrumentFloat.Out(left, right, gain, r.SampleRate));
        short[] l = new short[length], rr = new short[length];
        for (int i = 0; i < length; i++)
        {
            l[i] = FixedAudio.Clip((int)Math.Round(left[i] * gain, MidpointRounding.AwayFromZero));
            rr[i] = FixedAudio.Clip((int)Math.Round(right[i] * gain, MidpointRounding.AwayFromZero));
        }

        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", StereoWav.Encode(new StereoBuffer(l, rr), r.SampleRate))]);
    }

    /// <summary>The streaming twin of a block: the engine of the build, so its frames are the take's. Null (the take plays) for what the build works out before the
    /// render: a control on a value, or notes that carry a bend.</summary>
    /// <param name="r">The request the build would render the take with.</param>
    /// <param name="notes">The notes the block gets.</param>
    /// <param name="length">The frames of the take.</param>
    /// <returns>The twin, or null.</returns>
    internal static Streaming.MdaStream? StreamOf(RenderRequest r, byte[]? notes, long length)
    {
        if (r.Block.ControlRefs.Count > 0 || r.Block.Froms.Any(f => !f.Disabled && f.Input != "notes")) return null;
        if (r.Block.Parameters.Any(p => p.Value.TrimStart().TrimStart('"').StartsWith(ControlBinding.Prefix, StringComparison.Ordinal))) return null;
        if (notes is not null && notes.AsSpan().IndexOf("\"bend\""u8) >= 0) return null;
        (OplEngine? engine, double gain) = SetUp(r, length) is ({ } e, double g) ? (e, g) : (null, 32768);
        return new Streaming.MdaStream(Type, engine, gain, length, stereo: true, TextOf(r.Block), InstrumentOut.Floats(Type, r));
    }

    // every value of the block and of its sections, for the key of a bar
    private static string TextOf(BlockNode block)
    {
        static string Values(IEnumerable<Parameter> values) => string.Join(';', values.Select(p => p.Name + "=" + p.Value));
        return Values(block.Parameters) + "|" + string.Join('|', block.Sections.SelectMany(s => s.All().Prepend(s)).Select(s => s.Path + "{" + Values(s.Parameters) + "}"));
    }

    // the engine and the gain of a block as the build reads them; null for a block that is off
    private static (OplEngine Engine, double Gain)? SetUp(RenderRequest r, long length)
    {
        string Text(string name) => ValueOf(r.Block, name) is { Length: > 0 } v ? v : r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        if (Text("enabled") == "off") return null;
        OplSound sound = SoundOf(r.ProjectRoot, r.Block, r.Template);
        VoiceTuning? tuning = VoiceTuning.Load(r.ProjectRoot, r.Block.Name, sound.Tuning, sound.TuningRoot);
        (List<SynthRenderer.SynthNote> voices, Dictionary<int, List<(int Start, int End, int Pitch)>> paths) = SynthRenderer.VoicesOf(
            r.Inputs.GetValueOrDefault("notes"), r.FirstBar, r.BarCount, r.SamplesPerBar, r.BeatsPerBarDecimal, r.SampleRate, TieJoin.FramesOf(r));
        OplNote[] notes =
        [
            .. voices.Select((n, i) => new OplNote(n.Start, n.Held, n.Pitch, n.Velocity, n.Pan, n.Fine, n.Gain, paths.GetValueOrDefault(i), n.Curves?.Pitch)),
        ];
        double bpm = r.SampleRate * 60.0 * r.BeatsPerBar / r.SamplesPerBar;
        double gain = DeterministicMath.Exp10(Math.Clamp(MdaPianoRenderer.Number(Text("gain"), 0), -36, 24) / 20) * 32768 * Level;
        return (new OplEngine(sound, tuning, notes, r.SampleRate, bpm, length), gain);
    }

    private static string ValueOf(BlockNode block, string name) =>
        Comments.WithoutTrailing(block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? string.Empty).Trim().Trim('"').Trim();

    /// <summary>The sound of a block: the file or the preset, with what its sections write over it.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="block">The block.</param>
    /// <param name="template">Its template.</param>
    /// <returns>The sound.</returns>
    /// <exception cref="AmpleException">A file, a preset or a section cannot be used.</exception>
    internal static OplSound SoundOf(string projectRoot, BlockNode block, TemplateSpec template)
    {
        string file = ValueOf(block, "file"), preset = ValueOf(block, "preset");
        OplPatch basis;
        if (file.Length > 0)
        {
            if (preset is not ("" or OplPresets.None)) throw new AmpleException("AMP5810", $"{block.Name}: the sound is given twice, by a file and by a preset (AMP7134)");
            if (block.Sections.Any(s => s.Kind == "op")) throw new AmpleException("AMP5810", $"{block.Name}: the sound is given twice, by a file and by op sections (AMP7134)");
            basis = OplPresets.FromHex(file) ?? ReadFile(projectRoot, block.Name, file);
        }
        else
        {
            if (preset.Length == 0) preset = template.Parameters.GetValueOrDefault("preset") ?? OplPresets.None;
            basis = OplPresets.Find(preset) ?? throw new AmpleException("AMP5351", $"{block.Name}: there is no preset {preset}");
        }

        return SynthPatchReader.ReadOpl(block.Name, block.Sections, template.Sections, basis);
    }

    /// <summary>Reads the instrument file of a block.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="block">The name of the block (for the message).</param>
    /// <param name="name">The path in the project.</param>
    /// <returns>The sound.</returns>
    /// <exception cref="AmpleException">The file is not there or is no FM instrument.</exception>
    internal static OplPatch ReadFile(string projectRoot, string block, string name)
    {
        string path = EngineFiles.Resolve(projectRoot, name);
        if (!File.Exists(path)) throw new AmpleException("AMP5351", $"{block}: the file {name} was not found in the project");
        long size = new FileInfo(path).Length;
        if (size > MaxFileBytes) throw new AmpleException("AMP5351", string.Create(CultureInfo.InvariantCulture, $"{block}: {name} is not an FM instrument ({size} bytes)"));
        return OplPatch.TryParse(File.ReadAllBytes(path), out OplPatch? patch, out _) && patch is not null
            ? patch
            : throw new AmpleException("AMP5351", $"{block}: {name} is not an FM instrument: an .sbi or .s3i file, or a text of 12 bytes such as 21 31 4F 00 F2 D2 52 73 00 00 0C 00");
    }
}
