using System.Globalization;
using System.Text;
using Ample.Audio.Voice;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// The <c>drum-voice</c> block (plan note-tools NT9): each <c>voice &lt;name&gt; { ... }</c> section is a <see cref="DrumVoiceSpec"/> from its preset and its options,
/// rendered once at full velocity with the block's seed, and the pattern plays those sounds exactly as <c>drums</c> plays a kit (the same grid, swing, humanize,
/// nudge, chance, flam, roll, choke and patterns: <see cref="SampledInstruments.Drums"/> with a set made in memory).
/// </summary>
public sealed partial class DrumVoiceRenderer : IBlockRenderer
{
    /// <inheritdoc/>
    public string BlockType => "drum-voice";

    /// <inheritdoc/>
    public string Id => "builtin.drum-voice";

    /// <inheritdoc/>
    public string Version => "2";   // 2: the notes are summed before the one clip; 1 clipped after every hit

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        (IReadOnlyDictionary<string, DrumVoiceSpec> voices, IReadOnlyList<string> kitWarnings) = DrumKitSources.VoicesOfBlock(request.Block, request.ProjectRoot, request.Blocks);
        IReadOnlyList<RenderOutput> made = await RenderVoicesAsync(request, voices, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<string> said = [.. kitWarnings, .. SilentNotes(request, voices)];
        return said.Count == 0 ? made : await WithWarnings(ValueTask.FromResult(made), said).ConfigureAwait(false);
    }

    // the notes that no voice plays, once for each pitch; from ample 4 on, so nothing new is said about an older song
    private static IEnumerable<string> SilentNotes(RenderRequest r, IReadOnlyDictionary<string, DrumVoiceSpec> voices)
    {
        if (r.AmpleVersion < 4 || !r.Inputs.TryGetValue("notes", out byte[]? data) || data.Length == 0) yield break;
        if (!DrumNoteMap.TryParse(r.Block.Parameters.LastOrDefault(p => p.Name == "map")?.Value, out IReadOnlyDictionary<int, string> map, out _)) yield break;
        using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(data);
        List<string> silent = [.. doc.RootElement.GetProperty("notes").EnumerateArray().Select(n => n.GetProperty("pitch").GetInt32()).Distinct().Order()
            .Select(p => (Pitch: p, Voice: DrumNoteMap.VoiceOf(p, map))).Where(n => !voices.ContainsKey(n.Voice))
            .Select(n => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{n.Pitch} ({n.Voice})"))];
        if (silent.Count == 0) yield break;
        string which = (silent.Count == 1 ? "the note " : "the notes ") + string.Join(", ", silent);
        yield return $"AMP5355: {r.Block.Name} has no voice for {which}: silent. The map line gives a note a voice.";
    }

    private static async ValueTask<IReadOnlyList<RenderOutput>> RenderVoicesAsync(RenderRequest request, IReadOnlyDictionary<string, DrumVoiceSpec> voices, CancellationToken cancellationToken)
    {
        RenderRequest r = request with { Stop = cancellationToken };
        Dictionary<string, VoiceSound> sounds = SoundsOf(r, voices, cancellationToken);
        // at the gain of the kit the block starts from, as a drums block plays that kit (a lane that takes a synth block has none)
        SampleSet set = SampleSet.FromSounds("drum-voice " + r.Block.Name, sounds, DrumKitSources.GainDbOf(DrumKitSources.KitOf(r.Block), r.Blocks));
        // the map of this block is the map of its notes, not the sample map of drums
        RenderRequest patternRequest = r.Block.Parameters.Any(p => p.Name == "map") ? r with { Block = WithoutMap(r.Block) } : r;
        bool hasNotes = r.Inputs.TryGetValue("notes", out byte[]? noteData) && noteData.Length > 0;
        // a block with a notes input and no pattern line plays only its notes; with a pattern line it plays both
        if (!hasNotes) return await SampledInstruments.Drums(patternRequest, set.Folder, set).ConfigureAwait(false);
        if (Ample.Language.ChokeGroup.Voices(r.Block).Count > 0)
        {
            throw new AmpleException("AMP5351", $"{r.Block.Name}: choke sections of the voices work with the pattern only, not with the notes input.");
        }

        if (!DrumNoteMap.TryParse(r.Block.Parameters.LastOrDefault(p => p.Name == "map")?.Value, out IReadOnlyDictionary<int, string> map, out string? problem))
        {
            throw new AmpleException("AMP5351", $"{r.Block.Name}: the map {problem}");
        }

        bool patternWritten = r.Block.Parameters.Any(p => p.Name is "pattern" or "patterns");
        if (InstrumentOut.Floats(r.Block.Type, r))
        {
            return await FloatNotesAsync(r, patternRequest, set, noteData!, map, sounds, patternWritten).ConfigureAwait(false);
        }

        short[] mixed = new short[r.BarCount * r.SamplesPerBar];
        byte[] patternWarnings = [];   // what the pattern says (AMP5256 and the like) stays in the output with notes too
        short[]? right = null;   // a panned voice of the pattern makes the pattern stereo: the notes (centred) go into both channels
        if (patternWritten)
        {
            IReadOnlyList<RenderOutput> played = await SampledInstruments.Drums(patternRequest, set.Folder, set).ConfigureAwait(false);
            byte[] playedAudio = played.First(o => o.Role == "audio").Data;
            patternWarnings = played.FirstOrDefault(o => o.Role == "warnings")?.Data ?? [];
            (StereoBuffer both, _) = ChannelAudio.Decode(playedAudio);
            Array.Copy(both.Left, mixed, Math.Min(both.Left.Length, mixed.Length));
            if (ChannelAudio.IsStereo(playedAudio))
            {
                right = new short[mixed.Length];
                Array.Copy(both.Right, right, Math.Min(both.Right.Length, right.Length));
            }
        }

        if (right is null)
        {
            AddNotes(r, noteData!, map, sounds, mixed);
            return [new RenderOutput("audio", Wav.Encode(mixed, r.SampleRate, cancellationToken)), new RenderOutput("warnings", patternWarnings)];
        }

        AddNotes(r, noteData!, map, sounds, mixed, right);
        return [new RenderOutput("audio", StereoWav.Encode(new StereoBuffer(mixed, right), r.SampleRate)), new RenderOutput("warnings", patternWarnings)];

    }
    /// <summary>
    /// The pattern and the notes of a drum-voice block in a float song (ample 3): the pattern take (float) and the notes are summed in double, without the clip of
    /// the 16-bit take, and written as a float take. The voices are 16-bit samples with
    /// their own headroom (<see cref="VoiceSound"/>), so a loud one is not cut.
    /// </summary>
    private static async ValueTask<IReadOnlyList<RenderOutput>> FloatNotesAsync(
        RenderRequest r, RenderRequest patternRequest, SampleSet set, byte[] noteData, IReadOnlyDictionary<int, string> map, Dictionary<string, VoiceSound> sounds, bool patternWritten)
    {
        int length = r.BarCount * r.SamplesPerBar;
        double[] left = new double[length];
        double[]? right = null;
        byte[] patternWarnings = [];
        if (patternWritten)
        {
            IReadOnlyList<RenderOutput> played = await SampledInstruments.Drums(patternRequest, set.Folder, set).ConfigureAwait(false);
            patternWarnings = played.FirstOrDefault(o => o.Role == "warnings")?.Data ?? [];
            (float[] pl, float[] pr, bool stereo, _) = FloatTake.Decode(played.First(o => o.Role == "audio").Data);
            for (int i = 0; i < Math.Min(left.Length, pl.Length); i++) left[i] = pl[i] * 32768.0;
            if (stereo)
            {
                right = new double[length];
                for (int i = 0; i < Math.Min(right.Length, pr.Length); i++) right[i] = pr[i] * 32768.0;
            }
        }

        AddNotes(r, noteData, map, sounds, left, right);
        return [new RenderOutput("audio", InstrumentOut.Float(left, right, length, r.SampleRate)), new RenderOutput("warnings", patternWarnings)];
    }

    /// <summary>The notes of a float song: summed first like the 16-bit overload, without the rounding of each hit and without the clip.</summary>
    internal static void AddNotes(
        RenderRequest r, byte[] noteData, IReadOnlyDictionary<int, string> map, Dictionary<string, VoiceSound> sounds, double[] into, double[]? also = null)
    {
        double[] sum = WideNoteSum(r, noteData, map, sounds, into.Length);
        for (int at = 0; at < sum.Length; at++)
        {
            if (sum[at] == 0) continue;
            into[at] += sum[at];
            if (also is not null) also[at] += sum[at];
        }
    }

    // the notes of a float song summed in double, one value per frame of the take (the twin plays this very sum)
    internal static double[] WideNoteSum(RenderRequest r, byte[] noteData, IReadOnlyDictionary<int, string> map, Dictionary<string, VoiceSound> sounds, int length)
    {
        double[] sum = new double[length];
        using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(noteData);
        double samplesPerBeat = r.SamplesPerBar / r.BeatsPerBar;
        foreach (System.Text.Json.JsonElement n in doc.RootElement.GetProperty("notes").EnumerateArray())
        {
            r.Stop.ThrowIfCancellationRequested();
            string voice = DrumNoteMap.VoiceOf(n.GetProperty("pitch").GetInt32(), map);
            if (!sounds.TryGetValue(voice, out VoiceSound made)) continue;
            short[] sound = made.Samples;
            double velocity = (n.TryGetProperty("velocity", out System.Text.Json.JsonElement v) ? Math.Clamp(v.GetDouble(), 0, 127) / 127 : 1) * NoteLevel * made.Scale;
            double beat = n.TryGetProperty("beat", out System.Text.Json.JsonElement b) ? b.GetDouble() : 0;
            long start = (long)Math.Round((((n.GetProperty("bar").GetInt32() - r.FirstBar) * r.BeatsPerBar) + beat) * samplesPerBeat);
            for (int i = 0; i < sound.Length; i++)
            {
                long at = start + i;
                if (at < 0 || at >= sum.Length) continue;
                sum[at] += sound[i] * velocity;
            }
        }

        return sum;
    }

    internal static async ValueTask<IReadOnlyList<RenderOutput>> WithWarnings(ValueTask<IReadOnlyList<RenderOutput>> played, IReadOnlyList<string> warnings)
    {
        IReadOnlyList<RenderOutput> outputs = await played.ConfigureAwait(false);
        IEnumerable<string> earlier = outputs.Where(o => o.Role == "warnings").Select(o => Encoding.UTF8.GetString(o.Data));
        string text = string.Join((char)10, earlier.Concat(warnings).Where(w => w.Length > 0));
        return [.. outputs.Where(o => o.Role != "warnings"), new RenderOutput("warnings", Encoding.UTF8.GetBytes(text))];
    }

    private static BlockNode WithoutMap(BlockNode block)
    {
        BlockNode copy = block.CopyHeader();
        copy.Parts.AddRange(block.Parts);
        copy.Flags.AddRange(block.Flags);
        copy.Froms.AddRange(block.Froms);
        copy.ControlRefs.AddRange(block.ControlRefs);
        copy.Parameters.AddRange(block.Parameters.Where(p => p.Name != "map"));
        return copy;
    }

    /// <summary>The level of a note of velocity 127: that of an <c>x</c> step of a pattern (26000 of 32768), so a hit with a note and a hit with a pattern are as loud.</summary>
    public const double NoteLevel = 26000.0 / 32768.0;

    // the notes of the input: each plays its voice at the place of the note, as loud as its velocity says (127 is the voice at full level)
    // All the hits are summed first and the sum is added to what is there and clipped once, so the level does not depend on the order of the notes.
    internal static void AddNotes(
        RenderRequest r, byte[] noteData, IReadOnlyDictionary<int, string> map, Dictionary<string, VoiceSound> sounds, short[] into, short[]? also = null)
    {
        int[] sum = NoteSum(r, noteData, map, sounds, into.Length);
        for (int at = 0; at < sum.Length; at++)
        {
            if (sum[at] == 0) continue;
            into[at] = FixedAudio.Clip(into[at] + sum[at]);
            if (also is not null) also[at] = FixedAudio.Clip(also[at] + sum[at]);
        }
    }

    // the notes summed as integers (each hit rounded), one value per frame of the take (the twin plays this very sum)
    internal static int[] NoteSum(RenderRequest r, byte[] noteData, IReadOnlyDictionary<int, string> map, Dictionary<string, VoiceSound> sounds, int length)
    {
        int[] sum = new int[length];
        using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(noteData);
        double samplesPerBeat = r.SamplesPerBar / r.BeatsPerBar;
        foreach (System.Text.Json.JsonElement n in doc.RootElement.GetProperty("notes").EnumerateArray())
        {
            r.Stop.ThrowIfCancellationRequested();
            string voice = DrumNoteMap.VoiceOf(n.GetProperty("pitch").GetInt32(), map);
            if (!sounds.TryGetValue(voice, out VoiceSound made)) continue;
            short[] sound = made.Samples;
            double velocity = (n.TryGetProperty("velocity", out System.Text.Json.JsonElement v) ? Math.Clamp(v.GetDouble(), 0, 127) / 127 : 1) * NoteLevel * made.Scale;
            double beat = n.TryGetProperty("beat", out System.Text.Json.JsonElement b) ? b.GetDouble() : 0;
            long start = (long)Math.Round((((n.GetProperty("bar").GetInt32() - r.FirstBar) * r.BeatsPerBar) + beat) * samplesPerBeat);
            for (int i = 0; i < sound.Length; i++)
            {
                long at = start + i;
                if (at < 0 || at >= sum.Length) continue;
                sum[at] += (int)Math.Round(sound[i] * velocity);
            }
        }

        return sum;
    }

    /// <summary>The kit of a <c>.ampledrum</c> file used as the <c>kit</c> of a drums block: the voices of the file, made with the seeds a drum-voice block gives the same voices.</summary>
    /// <param name="r">The request of the block.</param>
    /// <param name="path">The project path of the file (as written in the song).</param>
    /// <returns>The set.</returns>
    /// <exception cref="AmpleException">AMP5351 or AMP5201 when the file is not usable or the path leaves the project.</exception>
    public static SampleSet SetOfFile(RenderRequest r, string path)
    {
        ArgumentNullException.ThrowIfNull(r);
        Dictionary<string, DrumVoiceSpec> voices = new(StringComparer.Ordinal);
        foreach (SectionNode s in ReadFile(r.Block.Name, path, r.ProjectRoot)) voices[s.Label!.ToLowerInvariant()] = Of(s);
        return SetOf(r, voices, CancellationToken.None);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"(?<![\w-])([A-Za-z][\w-]*):")]
    private static partial System.Text.RegularExpressions.Regex LaneNames();

    /// <summary>A built-in kit of the drums block as a set made in memory: its voices, and a voice for every other lane name of the pattern (the words the old built-in sound understood).</summary>
    /// <param name="r">The request of the drums block.</param>
    /// <param name="kit">A kit of <see cref="DrumKits.VoiceKits"/>, with or without a name and version.</param>
    /// <returns>The set.</returns>
    public static SampleSet SetOfKit(RenderRequest r, string kit)
    {
        ArgumentNullException.ThrowIfNull(r);
        IReadOnlyDictionary<string, DrumVoiceSpec> voices = DrumKits.VoicesOf(kit);
        // a lane the kit does not name shares the sound of the voice it means
        Dictionary<string, VoiceSound> sounds = SoundsOf(r, voices, CancellationToken.None);
        foreach (string text in r.Block.Parameters.Where(p => p.Name is "pattern" or "patterns").Select(p => p.Value))
        {
            foreach (System.Text.RegularExpressions.Match lane in LaneNames().Matches(text))
            {
                string name = lane.Groups[1].Value.ToLowerInvariant();
                if (!sounds.ContainsKey(name) && sounds.TryGetValue(DrumKits.Classify(name), out VoiceSound shared)) sounds[name] = shared;
            }
        }

        return SampleSet.FromSounds("drum-voice " + r.Block.Name, sounds, DrumKits.GainOf(kit));
    }

    /// <summary>The voices of a file of the project, made as a set of voices of a drum-voice block.</summary>
    /// <param name="owner">The block that asks.</param>
    /// <param name="path">The project path.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The voices by name.</returns>
    internal static Dictionary<string, DrumVoiceSpec> FileVoicesOf(string owner, string path, string projectRoot)
    {
        Dictionary<string, DrumVoiceSpec> voices = new(StringComparer.Ordinal);
        foreach (SectionNode s in ReadFile(owner, path, projectRoot)) voices[s.Label!.ToLowerInvariant()] = Of(s);
        return voices;
    }

    /// <summary>A set made in memory of voices from any source (a drums block with a kit of synth: voices).</summary>
    /// <param name="r">The request of the block that plays them.</param>
    /// <param name="voices">The voices.</param>
    /// <returns>The set.</returns>
    internal static SampleSet SetOfVoices(RenderRequest r, IReadOnlyDictionary<string, DrumVoiceSpec> voices) => SetOf(r, voices, CancellationToken.None);

    /// <summary>A set made in memory of the voices of a kit source, at the gain of the built-in kit the source starts from.</summary>
    /// <param name="r">The request of the block that plays them.</param>
    /// <param name="source">The source (synth:name, a file or a built-in kit).</param>
    /// <param name="voices">The voices.</param>
    /// <returns>The set.</returns>
    internal static SampleSet SetOfSource(RenderRequest r, string source, IReadOnlyDictionary<string, DrumVoiceSpec> voices) =>
        SampleSet.FromSounds("drum-voice " + r.Block.Name, SoundsOf(r, voices, CancellationToken.None), DrumKitSources.GainDbOf(source, r.Blocks));

    private static SampleSet SetOf(RenderRequest r, IReadOnlyDictionary<string, DrumVoiceSpec> voices, CancellationToken cancellationToken) =>
        SampleSet.FromSounds("drum-voice " + r.Block.Name, SoundsOf(r, voices, cancellationToken));

    private static Dictionary<string, VoiceSound> SoundsOf(RenderRequest r, IReadOnlyDictionary<string, DrumVoiceSpec> voices, CancellationToken cancellationToken)
    {
        bool keep = !VoicePeaks.Word.IsLegacy(r.Block);   // the block that plays the voices decides, wherever they come from
        Dictionary<string, VoiceSound> sounds = new(StringComparer.Ordinal);
        foreach ((string name, DrumVoiceSpec voice) in voices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ulong seed = DrumGrid.VoiceKey(null, r.Seed, "drum-voice:" + name);
            int rate = r.SampleRate;
            sounds[name] = DrumVoiceSounds.Shared.Get(voice, rate, seed, keep, () => VoiceSound.Of(DrumVoice.Render(voice, 127, rate, seed), keep));
        }

        return sounds;
    }

    /// <summary>The voices of a block: every <c>voice</c> section, its preset changed by its options.</summary>
    /// <param name="block">The block.</param>
    /// <param name="projectRoot">The folder of the project (to read the <c>file</c> of the block), or null.</param>
    /// <returns>The voices by name (lower case, as the pattern names them): those of its file, then those of the song (a song voice wins).</returns>
    public static IReadOnlyDictionary<string, DrumVoiceSpec> Voices(BlockNode block, string? projectRoot = null) => DrumKitSources.VoicesOfBlock(block, projectRoot, null).Voices;

    /// <summary>The voices a block writes itself: those of its file, then its own sections (a song voice wins). The kit it starts from is added by <see cref="DrumKitSources"/>.</summary>
    /// <param name="block">The block.</param>
    /// <param name="projectRoot">The project folder, or null.</param>
    /// <returns>The voices by name.</returns>
    internal static IReadOnlyDictionary<string, DrumVoiceSpec> OwnVoices(BlockNode block, string? projectRoot)
    {
        ArgumentNullException.ThrowIfNull(block);
        Dictionary<string, DrumVoiceSpec> voices = new(StringComparer.Ordinal);
        foreach (SectionNode s in FileVoices(block, projectRoot)) voices[s.Label!.ToLowerInvariant()] = Of(s);
        foreach (SectionNode s in block.Sections.Where(s => s.Kind == "voice" && s.Label is not null))
        {
            voices[s.Label!.ToLowerInvariant()] = Of(s);
        }

        return voices;
    }

    // the voices of the .ampledrum file of a block: the path from the song resolved inside the project (a link that leads out is refused), the file read as untrusted
    private static IReadOnlyList<SectionNode> FileVoices(BlockNode block, string? projectRoot)
    {
        string path = block.Parameters.LastOrDefault(p => p.Name == "file")?.Value.Trim().Trim((char)34) ?? string.Empty;
        if (path.Length == 0 || projectRoot is null) return [];
        return ReadFile(block.Name, path, projectRoot);
    }

    private static IReadOnlyList<SectionNode> ReadFile(string blockName, string path, string projectRoot)
    {
        if (!DrumVoiceFile.IsPath(path)) throw new AmpleException("AMP5351", $"{blockName}: file {path} is not a .ampledrum file of the project.");
        string full = EngineFiles.Resolve(projectRoot, path);   // the engine helper: inside the project, no link that leads out
        FileInfo info = new(full);
        if (!info.Exists) throw new AmpleException("AMP5351", $"{blockName}: the file {path} is not there.");
        if (info.Length > DrumVoiceFile.MaxBytes) throw new AmpleException("AMP5351", $"{blockName}: the file {path} is larger than {DrumVoiceFile.MaxBytes / 1024} KB.");
        (IReadOnlyList<SectionNode> read, IReadOnlyList<string> problems) = DrumVoiceFile.Read(File.ReadAllText(full));
        return problems.Count == 0 ? read : throw new AmpleException("AMP5351", $"{blockName}: {path}, {problems[0]}.");
    }

    /// <summary>The units of the options of a voice, as the template lists them (a test compares the two).</summary>
    public static readonly IReadOnlyDictionary<string, string> Units = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["tone"] = "%",
        ["pitch-decay"] = "ms",
        ["tone-decay"] = "ms",
        ["noise"] = "%",
        ["cutoff"] = "Hz",
        ["resonance"] = "%",
        ["noise-decay"] = "ms",
        ["click"] = "%",
        ["click-length"] = "ms",
        ["attack"] = "ms",
        ["decay"] = "ms",
        ["drive"] = "%",
        ["level"] = "dB",
        ["gain"] = "dB",
        ["spread"] = "ms",
        ["cutoff-decay"] = "ms",
    };

    /// <summary>The units of the options of a mode section (<c>mode 2 { ratio 1.59  level 60 %  decay 160 ms }</c>).</summary>
    public static readonly IReadOnlyDictionary<string, string> ModeUnits = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["level"] = "%",
        ["decay"] = "ms",
    };

    /// <summary>The units of the options of a metal section.</summary>
    public static readonly IReadOnlyDictionary<string, string> MetalUnits = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["base"] = "Hz",
        ["level"] = "%",
        ["attack"] = "ms",
        ["decay"] = "ms",
        ["highpass"] = "Hz",
        ["highpass-resonance"] = "%",
        ["bandpass"] = "Hz",
        ["bandpass-resonance"] = "%",
        ["punch"] = "%",
        ["punch-decay"] = "ms",
    };

    // a number option under the unit rule of flat parameters (UnitValues): 2.5 kHz is 2500 Hz, 1 s is 1000 ms, and the declared unit may be left out
    private static double ParseNumber(string label, string name, string text, string? unit)
    {
        string plain = UnitValues.Bare(UnitValues.Normalize(text, unit), unit).Trim();
        return double.TryParse(plain, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)
            ? value
            : throw new AmpleException("AMP5351", $"voice {label}: {name} {text} is not a number of {unit ?? "its unit"}.");
    }

    private static double? OptionOf(SectionNode section, string label, string name, IReadOnlyDictionary<string, string> units)
    {
        string t = section.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? string.Empty;
        return t.Length == 0 ? null : ParseNumber(label, section.Kind + " " + name, t, units.GetValueOrDefault(name));
    }

    private static IReadOnlyList<double> RatiosOf(string label, string text)
    {
        string[] words = text.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length is < 1 or > DrumVoice.MaxMetalOscillators) throw new AmpleException("AMP5351", $"voice {label}: metal ratios take 1 to {DrumVoice.MaxMetalOscillators} numbers.");
        return [.. words.Select(w => ParseNumber(label, "metal ratios", w, null) is var r && r is >= 0.1 and <= 64
            ? r : throw new AmpleException("AMP5351", $"voice {label}: the metal ratio {w} is not 0.1 to 64."))];
    }

    private static IReadOnlyList<DrumMode>? ModesOf(SectionNode section, DrumVoiceSpec v)
    {
        SectionNode[] written = [.. section.Sections.Where(s => s.Kind == "mode")];
        if (written.Length == 0) return v.Modes;
        SortedDictionary<int, DrumMode> modes = [];
        int at = 1;
        foreach (DrumMode m in v.Modes ?? []) modes[at++] = m;
        foreach (SectionNode s in written)
        {
            if (!int.TryParse(s.Label, NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index < 1 || index > DrumVoice.MaxModes)
            {
                throw new AmpleException("AMP5351", $"voice {section.Label}: a mode is numbered 1 to {DrumVoice.MaxModes} (mode 2 {{ ratio 1.59 }}).");
            }

            DrumMode m = modes.GetValueOrDefault(index) ?? new DrumMode();
            modes[index] = m with
            {
                Ratio = OptionOf(s, section.Label!, "ratio", ModeUnits) is double ratio ? Math.Clamp(ratio, 0.1, 16) : m.Ratio,
                Level = OptionOf(s, section.Label!, "level", ModeUnits) is double level ? Math.Clamp(level, 0, 100) / 100 : m.Level,
                DecayMs = OptionOf(s, section.Label!, "decay", ModeUnits) is double ms ? Math.Clamp(ms, 0, DrumVoice.MaxSeconds * 1000) : m.DecayMs,
            };
        }

        return [.. modes.Values];
    }

    private static DrumMetal? MetalOf(SectionNode section, DrumVoiceSpec v)
    {
        SectionNode? s = section.Sections.FirstOrDefault(x => x.Kind == "metal");
        if (s is null) return v.Metal;
        string label = section.Label!;
        DrumMetal m = v.Metal ?? new DrumMetal();
        double Hz(string name, double current, double low) => OptionOf(s, label, name, MetalUnits) is double hz ? (hz <= 0 ? 0 : Math.Clamp(hz, low, 20000)) : current;
        double Ms(string name, double current) => OptionOf(s, label, name, MetalUnits) is double ms ? Math.Clamp(ms, 0, DrumVoice.MaxSeconds * 1000) : current;
        double Percent(string name, double current, double max) => OptionOf(s, label, name, MetalUnits) is double p ? Math.Clamp(p, 0, max) / 100 : current;
        string ratios = s.Parameters.LastOrDefault(p => p.Name == "ratios")?.Value.Trim().Trim('"') ?? string.Empty;
        return m with
        {
            BaseHz = Hz("base", m.BaseHz, 20),
            Ratios = ratios.Length > 0 ? RatiosOf(label, ratios) : m.Ratios,
            Level = Percent("level", m.Level, 100),
            AttackMs = Ms("attack", m.AttackMs),
            DecayMs = Ms("decay", m.DecayMs),
            HighpassHz = Hz("highpass", m.HighpassHz, 10),
            HighpassResonance = OptionOf(s, label, "highpass-resonance", MetalUnits) is double hr ? Math.Clamp(hr, 0, 100) : m.HighpassResonance,
            BandpassHz = Hz("bandpass", m.BandpassHz, 10),
            BandpassResonance = OptionOf(s, label, "bandpass-resonance", MetalUnits) is double br ? Math.Clamp(br, 0, 100) : m.BandpassResonance,
            Punch = Percent("punch", m.Punch, 500),
            PunchDecayMs = Ms("punch-decay", m.PunchDecayMs),
        };
    }

    /// <summary>One voice section as a drum voice.</summary>
    /// <param name="section">The section.</param>
    /// <returns>The voice.</returns>
    public static DrumVoiceSpec Of(SectionNode section)
    {
        ArgumentNullException.ThrowIfNull(section);
        string Text(string name) => section.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? string.Empty;
        string presetName = Text("preset");
        DrumVoiceSpec v = presetName.Length == 0 ? new DrumVoiceSpec() : DrumVoice.Presets.TryGetValue(presetName, out DrumVoiceSpec? preset) ? preset
            : throw new AmpleException("AMP5351", $"voice {section.Label}: there is no preset \"{presetName}\".");
        double? Number(string name)
        {
            string t = Text(name);
            if (t.Length == 0) return null;
            // the unit rule of flat parameters (UnitValues): 2.5 kHz is 2500 Hz, 1 s is 1000 ms, and the declared unit may be left out
            string? unit = Units.GetValueOrDefault(name);
            string plain = UnitValues.Bare(UnitValues.Normalize(t, unit), unit).Trim();
            return double.TryParse(plain, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)
                ? value
                : throw new AmpleException("AMP5351", $"voice {section.Label}: {name} {t} is not a number of {unit ?? "its unit"}.");
        }

        double Part(string name, double current) => Number(name) is double percent ? Math.Clamp(percent, 0, 100) / 100 : current;
        double Ms(string name, double current) => Number(name) is double ms ? Math.Clamp(ms, 0, DrumVoice.MaxSeconds * 1000) : current;
        string Pick(string name, string current) => Text(name) is { Length: > 0 } word ? word : current;
        (double cutoff, double? cutoffEnd) = (v.NoiseCutoff, v.NoiseCutoffEnd);
        if (Text("cutoff") is { Length: > 0 } cutoffText)
        {
            // a start and an end (2200Hz..190Hz): the cutoff moves with its own decay; one value is a fixed cutoff
            string[] cuts = cutoffText.Split("..", StringSplitOptions.TrimEntries);
            if (cuts.Length > 2 || cuts.Any(c => c.Length == 0)) throw new AmpleException("AMP5351", $"voice {section.Label}: cutoff {cutoffText} is a cutoff or a range (2200Hz..190Hz).");
            cutoff = Math.Clamp(ParseNumber(section.Label!, "cutoff", cuts[0], "Hz"), 10, 20000);
            cutoffEnd = cuts.Length == 2 ? Math.Clamp(ParseNumber(section.Label!, "cutoff", cuts[1], "Hz"), 10, 20000) : null;
        }

        (double start, double end) = (v.PitchStart, v.PitchEnd);
        if (Text("pitch") is { Length: > 0 } pitch)
        {
            string[] ends = pitch.Split("..", StringSplitOptions.TrimEntries);
            static double Hz(string text, string label)
            {
                double factor = text.EndsWith("kHz", StringComparison.OrdinalIgnoreCase) ? 1000 : 1;   // 2.5kHz is 2500 Hz (a text replace made it 2.5000)
                string plain = text.Replace("kHz", string.Empty, StringComparison.OrdinalIgnoreCase).Replace("Hz", string.Empty, StringComparison.OrdinalIgnoreCase);
                return double.TryParse(plain, NumberStyles.Float, CultureInfo.InvariantCulture, out double hz) && hz * factor > 0 && hz * factor <= 20000
                    ? hz * factor
                    : throw new AmpleException("AMP5351", $"voice {label}: pitch {text} is not 1 to 20000 Hz.");
            }
            start = Hz(ends[0], section.Label!);
            end = ends.Length > 1 ? Hz(ends[1], section.Label!) : start;
        }

        return v with
        {
            ToneWave = Pick("wave", v.ToneWave),
            ToneLevel = Part("tone", v.ToneLevel),
            PitchStart = start,
            PitchEnd = end,
            PitchDecayMs = Ms("pitch-decay", v.PitchDecayMs),
            ToneDecayMs = Ms("tone-decay", v.ToneDecayMs),
            NoiseLevel = Part("noise", v.NoiseLevel),
            NoiseColor = Pick("noise-color", v.NoiseColor),
            NoiseFilter = Pick("noise-filter", v.NoiseFilter),
            NoiseCutoff = cutoff,
            NoiseCutoffEnd = cutoffEnd,
            NoiseCutoffDecayMs = Ms("cutoff-decay", v.NoiseCutoffDecayMs),
            NoiseResonance = Number("resonance") is double res ? Math.Clamp(res, 0, 100) : v.NoiseResonance,
            NoiseDecayMs = Ms("noise-decay", v.NoiseDecayMs),
            ClickLevel = Part("click", v.ClickLevel),
            ClickMs = Ms("click-length", v.ClickMs),
            AttackMs = Ms("attack", v.AttackMs),
            DecayMs = Ms("decay", v.DecayMs),
            Drive = Number("drive") is double drive ? Math.Clamp(drive, 0, 100) : v.Drive,
            LevelDb = Number("level") is double db ? Math.Clamp(db, -60, 12) : v.LevelDb,
            GainDb = Number("gain") is double more ? Math.Clamp(more, -60, 24) : v.GainDb,
            Bursts = Number("bursts") is double b ? (int)Math.Clamp(Math.Round(b, MidpointRounding.AwayFromZero), 1, 8) : v.Bursts,
            SpreadMs = Ms("spread", v.SpreadMs),
            Modes = ModesOf(section, v),
            Metal = MetalOf(section, v),
        };
    }
}
