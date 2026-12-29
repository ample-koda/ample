using System.Globalization;
using System.Security.Cryptography;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine.Sfz;

/// <summary>
/// Builds an <see cref="Engine.Instrument"/> straight from an <c>.sfz</c> file's own opcodes, instead of AMPLE's
/// <c>name_v&lt;L&gt;_r&lt;R&gt;.wav</c> filename convention (<see cref="Engine.Instrument.FromFiles"/>). Phase 1 scope
/// (see <c>plan/sfz-import/README.md</c>, SFZ02): pitched regions only (<c>lokey</c>/<c>hikey</c>/<c>key</c> and
/// <c>pitch_keycenter</c>), played the same way a <c>set</c> folder of note-named WAVs is today, through the existing
/// <see cref="RegionResolver.Pick"/> — this type only ever produces another <c>Instrument</c>, never a second
/// playback path. Drum-kit (unpitched, voice-named) regions are not read yet; see <c>docs/samples.md</c> "SFZ sets".
/// </summary>
public static partial class SfzReader
{
    /// <summary>The result of reading an <c>.sfz</c> file: the instrument, the files that must be hashed into the take's plan, any warnings, and
    /// (SFZ03, drum kits only) the choke rules derived from <c>group</c>/<c>off_by</c>, in the same <c>voice:closer1,closer2</c> text form a
    /// <c>drums</c> block's own <c>choke</c> parameter uses, so both feed the one existing choke-and-fade mixing pass. <c>ChokeFadeMs</c> (SFZ
    /// <c>off_time</c>) overrides that pass's fixed ~7 ms fade for the whole kit when any closer region specifies one (the longest value found,
    /// since the mixing pass has one fade for the whole block, not per rule); null keeps the existing fixed fade.</summary>
    public sealed record Result(
        Instrument Instrument, IReadOnlyList<(string RelativePath, string Hash)> UsedFiles, IReadOnlyList<string> Warnings, IReadOnlyList<string> ChokeRules,
        int? ChokeFadeMs = null, bool Stereo = false)
    {
        /// <summary>Gets the warnings about the <c>&lt;control&gt;</c> alone, which are in <see cref="Warnings"/> too: the sampler 2.0 says these and no others.</summary>
        public IReadOnlyList<string> ControlWarnings { get; init; } = [];
    }

    // Opcodes SFZ02 gives meaning to. Anything else found on a region is kept (never dropped) and reported as a
    // warning instead, per plan/sfz-import/README.md SFZ05's "unknown opcode" principle, brought forward to SFZ02
    // so the very first cut is already honest about what it does not read.
    private static readonly HashSet<string> KnownOpcodes = new(StringComparer.Ordinal)
    {
        "sample", "default_path", "lokey", "hikey", "key", "pitch_keycenter", "pitch_keytrack",
        "lorand", "hirand", "pan", "lovel", "hivel", "tune", "transpose", "volume", "gain", "seq_position", "seq_length", "group", "off_by", "off_time", "off_mode",
        "cutoff", "fil_type", "resonance", "fil_veltrack",
        "loop_mode", "loop_start", "loop_end", "loopstart", "loopend", "loop_crossfade",
        "ampeg_attack", "ampeg_decay", "ampeg_sustain", "ampeg_release", "ampeg_hold",
        "lfo01_freq", "lfo01_pitch", "lfo01_delay", "lfo01_wave",
        "fileg_attack", "fileg_decay", "fileg_sustain", "fileg_release", "fileg_hold", "fileg_depth",
        "trigger",
        "xfin_lovel", "xfin_hivel", "xfout_lovel", "xfout_hivel",
        "polyphony", "note_polyphony",
    };

    // SFZ08's two reused one-pole stages, see docs/samples.md "SFZ sets".
    private static readonly HashSet<string> SupportedFilterTypes = new(StringComparer.OrdinalIgnoreCase) { "lpf_1p", "lpf_2p" };

    /// <summary>
    /// Reads <paramref name="sfzPath"/> (an absolute path). <c>#include</c> and <c>sample=</c> paths may not escape the
    /// file's own folder tree. <paramref name="asDrumKit"/> (SFZ05) is true for a <c>drums</c> block's <c>kit</c>: each
    /// region's key is mapped to a voice name through <see cref="GmDrumMap"/> instead of becoming a pitched region, and
    /// the whole file is a General-MIDI-keyed drum rack, not a melodic instrument. Default (false) keeps SFZ02's
    /// original pitched-region behaviour, for a guitar/bass/piano <c>set</c>. <paramref name="jailRoot"/> is the
    /// furthest-out folder a <c>#include</c>/<c>sample=</c> path may resolve into (default: the <c>.sfz</c> file's own
    /// folder); pass a pack or project root to allow a real-world pack layout where samples live in a sibling folder
    /// of the <c>.sfz</c> file (confirmed against the real Karoryfer "Frankensnare" pack, SFZ06: its programs live in
    /// <c>Programs/</c> and reach samples via <c>../Samples/...</c>) without opening the whole filesystem.
    /// </summary>
    /// <remarks><c>projectJail</c> says that <paramref name="jailRoot"/> is the project folder: then every path also goes through
    /// <see cref="EngineFiles.Resolve"/> (no link out of the project, nothing of .ample, also through a link). A pack keeps its own rule.</remarks>
    /// <param name="sfzPath">The file.</param>
    /// <param name="sampleRate">The rate of the samples.</param>
    /// <param name="channel">The channel of the samples (0: both mixed).</param>
    /// <param name="asDrumKit">Whether a drums block reads it as its kit.</param>
    /// <param name="jailRoot">The furthest-out folder.</param>
    /// <param name="projectJail">Whether that is the project folder.</param>
    /// <param name="keys">What the <c>note_offset</c> and <c>octave_offset</c> of a <c>&lt;control&gt;</c> do with the keys (<see cref="Ample.Language.SfzKeys"/>); without a word of
    /// the caller it is the reading of ample 3, which left them where they are written.</param>
    /// <returns>The instrument.</returns>
    /// <exception cref="AmpleException">AMP5395 when the file or one of its includes/samples cannot be read or used.</exception>
    public static Result Read(
        string sfzPath, int sampleRate, int channel = 0, bool asDrumKit = false, string? jailRoot = null, bool projectJail = false,
        SfzKeyReading keys = SfzKeyReading.Written)
    {
        ArgumentNullException.ThrowIfNull(sfzPath);
        // a load is kept while every file it read has the same hash (FileHashCache: same size and time); any error takes the full read below,
        // so a refusal says what it always said
        string key = string.Join('|', Path.GetFullPath(sfzPath), sampleRate, channel, asDrumKit, jailRoot is null ? string.Empty : Path.GetFullPath(jailRoot), projectJail, keys);
        IReadOnlyList<(string RelativePath, string Hash)>? files = null;
        try
        {
            files = UsedFiles(sfzPath, jailRoot, asDrumKit, projectJail);
            lock (Loaded)
            {
                if (Loaded.TryGetValue(key, out Result? kept) && kept.UsedFiles.SequenceEqual(files)) return kept;
            }
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            files = null;
        }

        Result result = ReadFiles(sfzPath, sampleRate, channel, asDrumKit, jailRoot, projectJail, keys);
        if (files is not null && result.UsedFiles.SequenceEqual(files)) Keep(key, result);
        return result;
    }

    // the loads kept, oldest first, and their size in samples: at most MaxKeptSamples in all (a big set is read again, not kept)
    private static readonly Dictionary<string, Result> Loaded = new(StringComparer.Ordinal);
    private static readonly List<string> LoadedOrder = [];
    private static long loadedSamples;
    private const long MaxKeptSamples = 64L * 1024 * 1024;

    private static long SamplesOf(Result result) => result.Instrument.Regions.Select(r => r.Sample.Samples).Distinct().Sum(s => (long)s.Length);

    private static void Keep(string key, Result result)
    {
        long size = SamplesOf(result);
        if (size > MaxKeptSamples) return;
        lock (Loaded)
        {
            if (Loaded.Remove(key, out Result? old))
            {
                LoadedOrder.Remove(key);
                loadedSamples -= SamplesOf(old);
            }

            while (LoadedOrder.Count > 0 && loadedSamples + size > MaxKeptSamples)
            {
                string first = LoadedOrder[0];
                LoadedOrder.RemoveAt(0);
                if (Loaded.Remove(first, out Result? gone)) loadedSamples -= SamplesOf(gone);
            }

            Loaded[key] = result;
            LoadedOrder.Add(key);
            loadedSamples += size;
        }
    }

    /// <summary>
    /// The files a <see cref="Read"/> of the same file uses (the <c>.sfz</c>, its <c>#include</c>s and the samples of its regions), as
    /// (path relative to the <c>.sfz</c> folder, <c>sha256:</c> hash), sorted by path: the same list as <see cref="Result.UsedFiles"/>, without
    /// decoding a sample. The samples are hashed through <see cref="FileHashCache"/>. A sample the decoder would refuse is still listed here, and so is one whose keys a
    /// <c>&lt;control&gt;</c> moves off the keyboard: the files are the same whether the keys move or not.
    /// </summary>
    /// <exception cref="AmpleException">AMP5395 for a missing file, an include or sample outside the allowed folder, or no usable region, as Read.</exception>
    public static IReadOnlyList<(string RelativePath, string Hash)> UsedFiles(string sfzPath, string? jailRoot = null, bool asDrumKit = false, bool projectJail = false)
    {
        ArgumentNullException.ThrowIfNull(sfzPath);
        string fullSfzPath = Path.GetFullPath(sfzPath);
        if (!File.Exists(fullSfzPath))
        {
            throw new AmpleException("AMP5395", $"The SFZ file '{sfzPath}' does not exist.");
        }

        string rootDir = Path.GetDirectoryName(fullSfzPath) ?? throw new AmpleException("AMP5395", $"The SFZ file '{sfzPath}' has no folder.");
        string boundary = jailRoot is null ? rootDir : Path.GetFullPath(jailRoot);
        Dictionary<string, string> usedFiles = [];
        AddUsedFile(usedFiles, rootDir, fullSfzPath);
        IReadOnlyList<SfzDocument.SfzRegion> regions;
        try
        {
            regions = SfzDocument.Parse(File.ReadAllText(fullSfzPath), path => AsText(ReadUnder(rootDir, boundary, projectJail, path, usedFiles)));
        }
        catch (IOException ex)
        {
            throw new AmpleException("AMP5395", $"The SFZ file '{sfzPath}' cannot be read: {ex.Message}");
        }

        bool usable = false;
        foreach ((SfzDocument.SfzRegion region, string? samplePath) in regions.Zip(SfzDocument.SamplePaths(regions, path => IsThere(rootDir, boundary, projectJail, path))))
        {
            if (samplePath is null) continue;
            AddUsedFile(usedFiles, rootDir, Locate(rootDir, boundary, projectJail, samplePath));
            // the rule of Read for a region it keeps: a drum region needs a key, a pitched one a low key and a root
            int? key = Int(region, "key");
            int lokey = Int(region, "lokey") ?? key ?? -1;
            int root = Int(region, "pitch_keycenter") ?? key ?? lokey;
            usable |= asDrumKit ? (Int(region, "key") ?? Int(region, "pitch_keycenter") ?? Int(region, "lokey")) is not null : lokey >= 0 && root >= 0;
        }

        if (!usable)
        {
            throw new AmpleException("AMP5395", asDrumKit
                ? $"The SFZ file '{sfzPath}' defines no usable region (every region needs a key to map to a voice name)."
                : $"The SFZ file '{sfzPath}' defines no usable (pitched) region.");
        }

        return [.. usedFiles.Select(kv => (kv.Key, kv.Value)).OrderBy(x => x.Item1, StringComparer.Ordinal)];
    }

    /// <summary>
    /// The most samples the sounds of one instrument may take in memory, every file counted once: 2^30 (2 GB of 16 bit, over six hours of one channel at 44.1 kHz). The largest
    /// sets that people play from one SFZ file, a grand piano with 16 layers a key, need about a third of it.
    /// </summary>
    internal const long MaxDecodedSamples = 1L << 30;

    private static AmpleException TooMuchSound() =>
        new("AMP5395", $"The samples of the SFZ file are more than {MaxDecodedSamples} samples of sound together; that is too much for one instrument.");

    // a sample file as the regions use it
    private sealed record DecodedSample(short[] Samples, string Hash, bool Stereo, int NativeRate);

    private static DecodedSample Decode(byte[] bytes, int sampleRate, int channel, string samplePath, string sfzPath)
    {
        try
        {
            short[] samples = SampleSet.ReadWav(bytes, sampleRate, channel);
            return new(samples, "sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes)), ChannelAudio.IsStereo(bytes), SampleSet.NativeRateOf(bytes));
        }
        catch (InvalidDataException ex)
        {
            throw new AmpleException("AMP5395", $"The sample '{samplePath}' of '{sfzPath}' cannot be used: {ex.Message}");
        }
    }

    // what a <control> asks and does not get. label_ and hint_ opcodes only name things in the window of a player: nobody hears that they are skipped
    private static List<string> ControlWarningsOf(IReadOnlyList<SfzDocument.SfzRegion> regions, Func<string, bool> isThere, SfzKeyReading keys)
    {
        List<string> warnings = [];
        IEnumerable<string> skipped = regions.Select(r => r.ControlSkipped).Distinct(ReferenceEqualityComparer.Instance).Cast<IReadOnlyList<string>>().SelectMany(names => names)
            .Where(name => !name.StartsWith("label_", StringComparison.Ordinal) && !name.StartsWith("hint_", StringComparison.Ordinal))
            .Select(name => ControllerNumber().Replace(name, "ccN")).Distinct(StringComparer.Ordinal);
        foreach (string name in skipped.Where(name => keys == SfzKeyReading.Written || name is not ("note_offset" or "octave_offset")))
        {
            warnings.Add(name is "note_offset" or "octave_offset"
                ? $"AMP5394: '{name}' in <control> is not read yet: the regions keep the keys that are written in them, another player moves them."
                : $"AMP5394: the opcode '{name}' in <control> is not read yet; its value is kept in the SFZ file but has no effect.");
        }

        foreach (string name in regions.SelectMany(r => r.ShiftIn(keys).Bad).Distinct(StringComparer.Ordinal))
        {
            warnings.Add($"AMP5394: '{name}' in <control> is not a whole number, so it moves no key.");
        }

        if (SfzDocument.HiddenByOldPlace(regions, isThere) is { } hidden)
        {
            warnings.Add($"AMP5394: the samples are found without the default_path of <control>, and '{hidden}' is there too. The ones without it play, as before; "
                + "to play the others, take the first ones away.");
        }

        return warnings;
    }

    /// <summary>Whether the <c>note_offset</c> and <c>octave_offset</c> of the file move a key of a region in one of the new readings:
    /// then a song of ample 3 may sound different. Reads no sample.</summary>
    /// <param name="sfzPath">The file.</param>
    /// <param name="jailRoot">The furthest-out folder an include may come from.</param>
    /// <param name="projectJail">Whether that is the project folder.</param>
    /// <returns>True when they do.</returns>
    /// <exception cref="AmpleException">AMP5395 when the file or an include cannot be read.</exception>
    internal static bool MovesKeys(string sfzPath, string jailRoot, bool projectJail)
    {
        string full = Path.GetFullPath(sfzPath), rootDir = Path.GetDirectoryName(full)!, boundary = Path.GetFullPath(jailRoot);
        Dictionary<string, string> used = [];
        return SfzDocument.Parse(File.ReadAllText(full), path => AsText(ReadUnder(rootDir, boundary, projectJail, path, used)))
            .Any(r => r.KeptShift.Semitones != 0 || r.OwnShift.Semitones != 0);
    }

    // The key a region writes, moved by its <control> (the offset is added, as in sfizz and LinuxSampler). Below 0 is no key and stays that; a moved key may lie off the keyboard.
    private static int Moved(int key, int offset) => key < 0 || offset == 0 ? key : (int)Math.Clamp((long)key + offset, int.MinValue, int.MaxValue);

    // Moves the keys of a pitched region and keeps them on the keyboard; false when no key is left
    private static bool MoveKeys(int offset, ref int lokey, ref int hikey, ref int root)
    {
        if (offset == 0) return true;
        int lo = Moved(lokey, offset), hi = Moved(hikey, offset);
        if (lo > 127 || (hikey >= 0 && hi < 0)) return false;
        (lokey, hikey, root) = (Math.Max(lo, 0), Math.Min(hi, 127), Math.Clamp(Moved(root, offset), 0, 127));
        return true;
    }

    [System.Text.RegularExpressions.GeneratedRegex("cc[0-9]+\\z")]
    private static partial System.Text.RegularExpressions.Regex ControllerNumber();

    // the read itself: every file decoded and hashed from its bytes
    private static Result ReadFiles(string sfzPath, int sampleRate, int channel, bool asDrumKit, string? jailRoot, bool projectJail, SfzKeyReading keys)
    {
        string fullSfzPath = Path.GetFullPath(sfzPath);
        if (!File.Exists(fullSfzPath))
        {
            throw new AmpleException("AMP5395", $"The SFZ file '{sfzPath}' does not exist.");
        }

        string rootDir = Path.GetDirectoryName(fullSfzPath) ?? throw new AmpleException("AMP5395", $"The SFZ file '{sfzPath}' has no folder.");
        string boundary = jailRoot is null ? rootDir : Path.GetFullPath(jailRoot);
        Dictionary<string, string> usedFiles = []; // relative path -> hash, de-duplicated
        bool stereo = false;   // a sample has two channels (ample 2 plays such a set per side)
        AddUsed(usedFiles, rootDir, fullSfzPath);

        IReadOnlyList<SfzDocument.SfzRegion> regions;
        try
        {
            regions = SfzDocument.Parse(File.ReadAllText(fullSfzPath), path => AsText(ReadUnder(rootDir, boundary, projectJail, path, usedFiles)));
        }
        catch (IOException ex)
        {
            throw new AmpleException("AMP5395", $"The SFZ file '{sfzPath}' cannot be read: {ex.Message}");
        }

        List<string> warnings = [];
        HashSet<string> warnedOpcodes = [];
        List<Region> built = [];
        Dictionary<string, DecodedSample> decoded = new(StringComparer.Ordinal);   // by full path
        long decodedSamples = 0;
        // SFZ03: group -> the voice names that belong to it; offBy -> the voice names whose hit should choke that group.
        Dictionary<int, HashSet<string>> groupVoices = [];
        Dictionary<int, HashSet<string>> offByClosers = [];
        int? maxOffTimeMs = null;
        List<string> controlWarnings = ControlWarningsOf(regions, path => IsThere(rootDir, boundary, projectJail, path), keys);
        warnings.AddRange(controlWarnings);
        int offKeyboard = 0;   // the regions a <control> moves off the keyboard
        foreach ((SfzDocument.SfzRegion region, string? samplePath) in regions.Zip(SfzDocument.SamplePaths(regions, path => IsThere(rootDir, boundary, projectJail, path))))
        {
            foreach (string opcode in region.Opcodes.Keys)
            {
                if (!KnownOpcodes.Contains(opcode) && VelCurveIndex(opcode) is null && !SfzVoice.ReadsController(opcode) && warnedOpcodes.Add(opcode))
                {
                    warnings.Add($"AMP5394: the opcode '{opcode}' is not read yet; its value is kept in the SFZ file but has no effect.");
                }
            }

            if (samplePath is null)
            {
                warnings.Add("AMP5394: a <region> with no 'sample' opcode was skipped.");
                continue;
            }

            // one file is read and decoded once, however many regions play it (security finding 206: 3,000 regions of one file of 512 KB took 2 GB)
            string fullSample = Locate(rootDir, boundary, projectJail, samplePath);
            if (!decoded.TryGetValue(fullSample, out DecodedSample? sound))
            {
                sound = Decode(ReadUnder(rootDir, boundary, projectJail, samplePath, usedFiles), sampleRate, channel, samplePath, sfzPath);
                if ((decodedSamples += sound.Samples.Length) > MaxDecodedSamples) throw TooMuchSound();
                decoded[fullSample] = sound;
            }

            stereo |= sound.Stereo;
            short[] samples = sound.Samples;
            string sampleName = Path.GetFileNameWithoutExtension(samplePath).ToLowerInvariant();
            string sampleHash = sound.Hash;
            SampleFile sampleFile = new(sampleName, sampleHash, samples);

            int? key = Int(region, "key");
            int lokey = Int(region, "lokey") ?? key ?? -1;
            int hikey = Int(region, "hikey") ?? key ?? lokey;
            int root = Int(region, "pitch_keycenter") ?? key ?? lokey;
            int offset = region.ShiftIn(keys).Semitones;
            string regionName;
            if (asDrumKit)
            {
                int? midiKey = Int(region, "key") ?? Int(region, "pitch_keycenter") ?? Int(region, "lokey");
                if (midiKey is null)
                {
                    warnings.Add($"AMP5394: a <region> for sample '{sampleName}' has no key/pitch_keycenter/lokey and was skipped (a drum-kit SFZ region needs one to pick a voice name).");
                    continue;
                }

                midiKey = Moved(midiKey.Value, offset);
                if (offset != 0 && midiKey is < 0 or > 127)
                {
                    offKeyboard++;
                    continue;
                }

                regionName = GmDrumMap.NameOf(midiKey.Value) ?? $"key{midiKey.Value}";
                if (GmDrumMap.NameOf(midiKey.Value) is null)
                {
                    warnings.Add($"AMP5394: key {midiKey.Value} has no standard General MIDI drum-map voice name; using '{regionName}' (sample '{sampleName}').");
                }

                root = -1; // unpitched: PickVoice matches by name, not by key range
                lokey = midiKey.Value;
                hikey = midiKey.Value;
            }
            else
            {
                if (lokey < 0 || root < 0)
                {
                    warnings.Add($"AMP5394: a <region> for sample '{sampleName}' has no key/lokey/pitch_keycenter and was skipped.");
                    continue;
                }

                if (!MoveKeys(offset, ref lokey, ref hikey, ref root))
                {
                    offKeyboard++;
                    continue;
                }

                regionName = sampleName;
            }

            int lovel = Int(region, "lovel") ?? 0;
            int hivel = Int(region, "hivel") ?? 127;
            int velLo = Math.Clamp(lovel, 0, 127) * 32768 / 127;
            int velHi = Math.Clamp(hivel, 0, 127) * 32768 / 127;

            if (!asDrumKit && region.Opcodes.ContainsKey("pitch_keytrack") && Int(region, "pitch_keytrack") != 100)
            {
                // Only meaningful for a pitched region: a drum-kit region is already unpitched (Root -1, no shifting at all),
                // so pitch_keytrack=0 (confirmed in real packs, e.g. Karoryfer's Frankensnare) is already honoured as-is.
                warnings.Add($"AMP5394: 'pitch_keytrack' other than 100 is not read yet (sample '{sampleName}'); the region keeps nearest-note pitch-shifting.");
            }

            int tuneCents = Ample.Language.Decibels.Hundredths(region.Opcodes.GetValueOrDefault("tune"), 0) / 100;
            int transposeCents = Ample.Language.Decibels.Hundredths(region.Opcodes.GetValueOrDefault("transpose"), 0);
            int tune = Math.Clamp(tuneCents + transposeCents, -2400, 2400);   // cents

            string volume = region.Opcodes.GetValueOrDefault("volume") ?? region.Opcodes.GetValueOrDefault("gain") ?? "0";
            int gainQ15 = FixedAudio.GainFromCentiDb(Ample.Language.Decibels.Hundredths(volume, 0));

            int sequence = Int(region, "seq_position") ?? 1;
            int group = Int(region, "group") ?? 0;
            int[]? velCurve = BuildVelCurve(region);
            (int cutoffHz, int poles, int velTrackCents, int resonanceDb) = ReadFilter(region, sampleName, warnings);
            (string loopMode, int loopStart, int loopEnd, int loopCrossfade) = ReadLoop(region, sound.NativeRate, sampleRate, samples.Length);
            IntegerEnvelope? envelope = ReadEnvelope(region, sampleName, sampleRate, warnings);
            (int lfoFreqMilliHz, int lfoDepthCents, int lfoDelaySamples) = ReadLfo(region, sampleName, sampleRate, warnings);
            (IntegerEnvelope? filterEnvelope, int filterEnvelopeDepthCents) = ReadFilterEnvelope(region, sampleRate);
            // S08/SFZ12: trigger=release makes this a release-triggered companion, played at note-off instead of
            // note-on (RegionResolver.PickRelease, never Pick/PickVoice). first/legato are SFZ12 territory, not read yet.
            string triggerValue = region.Opcodes.GetValueOrDefault("trigger", "attack");
            bool isRelease = triggerValue == "release";
            if (isRelease) WarnReleaseIgnored(region, sampleName, warnings);
            // SFZ12: "first"/"legato" are honoured for a pitched piano ("Keys") set only - the only renderer whose notes carry a real
            // held duration (not a synthesized decay tail); passed through as-is, TriggerMatches in Instrument.cs does the filtering.
            string regionTrigger = triggerValue is "first" or "legato" ? triggerValue : "attack";
            // SFZ12: a one-sided gain taper (see XfadeGainQ15 in SamplerRenderers.cs for the real-vs-spec note).
            int Vel127(string opcode) => Int(region, opcode) is { } v ? Math.Clamp(v, 0, 127) * 32768 / 127 : -1;
            int xfinLoVel = Vel127("xfin_lovel");
            int xfinHiVel = Vel127("xfin_hivel");
            int xfoutLoVel = Vel127("xfout_lovel");
            int xfoutHiVel = Vel127("xfout_hivel");
            // SFZ12: polyphony/note_polyphony (first wins if both are set), 0 = unlimited.
            int polyphony = Math.Max(0, Int(region, "polyphony") ?? Int(region, "note_polyphony") ?? 0);

            int offBy = 0;
            if (asDrumKit)
            {
                if (group != 0)
                {
                    (groupVoices.TryGetValue(group, out HashSet<string>? gv) ? gv : groupVoices[group] = []).Add(regionName);
                }

                if (Int(region, "off_by") is { } parsedOffBy and not 0)
                {
                    offBy = parsedOffBy;
                    (offByClosers.TryGetValue(offBy, out HashSet<string>? oc) ? oc : offByClosers[offBy] = []).Add(regionName);
                    // off_mode=normal asks for a natural decay instead of a fast cut, which the existing fade-only choke
                    // mixing pass cannot model - kept-and-warned rather than silently always using the fast cut.
                    if (region.Opcodes.GetValueOrDefault("off_mode", "fast") == "normal")
                    {
                        warnings.Add($"AMP5394: 'off_mode=normal' is not read yet (sample '{sampleName}'); the choke still cuts with a short fade.");
                    }

                    if (region.Opcodes.TryGetValue("off_time", out string? otv) && double.TryParse(otv, NumberStyles.Float, CultureInfo.InvariantCulture, out double ot) && ot > 0)
                    {
                        int ms = (int)Math.Round(ot * 1000, MidpointRounding.AwayFromZero);
                        maxOffTimeMs = Math.Max(maxOffTimeMs ?? 0, ms);
                    }
                }
            }

            built.Add(new Region(regionName, root, lokey, hikey, velLo, velHi, tune, gainQ15, loopMode, loopStart, loopEnd,
                group, Math.Max(1, sequence), sampleFile, velCurve, cutoffHz, poles, loopCrossfade, envelope, velTrackCents, lfoFreqMilliHz,
                lfoDepthCents, lfoDelaySamples, filterEnvelope, filterEnvelopeDepthCents, isRelease, xfinLoVel, xfinHiVel, xfoutLoVel,
                xfoutHiVel, regionTrigger, resonanceDb, polyphony, offBy,
                Math.Max(1, Int(region, "seq_length") ?? 1), Real(region, "lorand") ?? 0, Real(region, "hirand") ?? 1, Int(region, "off_by") ?? 0,
                region.Opcodes.GetValueOrDefault("loop_mode", string.Empty) == "one_shot", region.Opcodes.GetValueOrDefault("loop_mode", string.Empty) == "loop_continuous",
                Math.Clamp((Real(region, "pan") ?? 0) / 100, -1, 1), SfzVoice.Of(region.Opcodes, velCurve, warnings, region.Curves)));
        }

        if (offKeyboard > 0)
        {
            string said = $"AMP5394: the note_offset or octave_offset in <control> moves the keys of {offKeyboard} <region>(s) outside 0-127; they are skipped.";
            controlWarnings.Add(said);
            warnings.Add(said);
        }

        if (built.Count == 0)
        {
            throw new AmpleException("AMP5395", asDrumKit
                ? $"The SFZ file '{sfzPath}' defines no usable region (every region needs a key to map to a voice name)."
                : $"The SFZ file '{sfzPath}' defines no usable (pitched) region.");
        }

        List<string> chokeRules = [];
        foreach ((int group, HashSet<string> closers) in offByClosers)
        {
            if (groupVoices.TryGetValue(group, out HashSet<string>? closed))
            {
                foreach (string voice in closed.Except(closers, StringComparer.Ordinal))
                {
                    chokeRules.Add($"{voice}:{string.Join(',', closers.OrderBy(c => c, StringComparer.Ordinal))}");
                }
            }
        }

        return new Result(new Instrument(built), [.. usedFiles.Select(kv => (kv.Key, kv.Value)).OrderBy(x => x.Item1, StringComparer.Ordinal)], warnings, chokeRules, maxOffTimeMs, stereo)
        {
            ControlWarnings = controlWarnings,
        };
    }

    private static double? Real(SfzDocument.SfzRegion region, string opcode) =>
        region.Opcodes.TryGetValue(opcode, out string? v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : null;

    private static int? Int(SfzDocument.SfzRegion region, string opcode) =>
        region.Opcodes.TryGetValue(opcode, out string? v) && int.TryParse(v, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n) ? n : null;

    /// <summary>
    /// SFZ08: a static cutoff (no <c>fileg_*</c> envelope - see <see cref="ReadFilterEnvelope"/>). <c>fil_type</c> defaults to
    /// <c>lpf_2p</c> (the SFZ default) when <c>cutoff</c> is given without it; a type outside <c>lpf_1p</c>/<c>lpf_2p</c> is
    /// warned and the cutoff is not applied (reporting it as unsupported is more honest than silently low-passing a patch
    /// that asked for a high-pass or band-pass). <c>resonance</c> (dB) is read as an approximation, not a true resonant
    /// pole - see <c>SamplerRenderers.ApplyFilter</c>'s own doc comment.
    /// </summary>
    private static (int CutoffHz, int Poles, int VelTrackCents, int ResonanceDb) ReadFilter(SfzDocument.SfzRegion region, string sampleName, List<string> warnings)
    {
        int resonanceDb = region.Opcodes.TryGetValue("resonance", out string? rv) && double.TryParse(rv, NumberStyles.Float, CultureInfo.InvariantCulture, out double rd) ? Math.Clamp((int)Math.Round(rd, MidpointRounding.AwayFromZero), 0, 24) : 0;

        if (!region.Opcodes.TryGetValue("cutoff", out string? cutoffValue) || !double.TryParse(cutoffValue, NumberStyles.Float, CultureInfo.InvariantCulture, out double cutoffHz) || cutoffHz <= 0)
        {
            return (0, 1, 0, 0);
        }

        string filType = region.Opcodes.GetValueOrDefault("fil_type", "lpf_2p");
        if (!SupportedFilterTypes.Contains(filType))
        {
            warnings.Add($"AMP5394: fil_type '{filType}' is not read yet (sample '{sampleName}'; only lpf_1p and lpf_2p are supported today); no filter was applied.");
            return (0, 1, 0, 0);
        }

        int velTrack = Math.Clamp(Int(region, "fil_veltrack") ?? 0, -9600, 9600);
        return ((int)Math.Round(cutoffHz, MidpointRounding.AwayFromZero), string.Equals(filType, "lpf_2p", StringComparison.OrdinalIgnoreCase) ? 2 : 1, velTrack, resonanceDb);
    }

    /// <summary>
    /// SFZ04: <c>loop_mode</c>/<c>loop_start</c>/<c>loop_end</c> (or the alias-without-underscore spelling some dialects
    /// use), now that <c>S08</c> plays a <c>Region</c> with <c>LoopMode == "sustain"</c>. AMPLE's loop model does not
    /// distinguish <c>loop_sustain</c> (loops only while the key is held) from <c>loop_continuous</c> (loops regardless)
    /// — both map to the same <c>"sustain"</c>, a documented simplification (see docs/samples.md). Loop points are given
    /// in the sample's own native frames; they are rescaled here to the build rate <see cref="SampleSet.ReadWav"/>
    /// already resampled the audio to, so a point from a 48 kHz file is still correct once AMPLE builds at 44.1 kHz.
    /// </summary>
    private static (string LoopMode, int LoopStart, int LoopEnd, int LoopCrossfade) ReadLoop(SfzDocument.SfzRegion region, int nativeRate, int targetRate, int decodedLength)
    {
        string loopMode = region.Opcodes.GetValueOrDefault("loop_mode", "no_loop");
        if (loopMode is not ("loop_continuous" or "loop_sustain"))
        {
            return ("none", 0, 0, 0);
        }

        double ratio = nativeRate > 0 ? (double)targetRate / nativeRate : 1.0;
        int Rescale(int nativeFrame) => Math.Clamp((int)Math.Round(nativeFrame * ratio, MidpointRounding.AwayFromZero), 0, decodedLength);

        int start = Rescale(Int(region, "loop_start") ?? Int(region, "loopstart") ?? 0);
        int? nativeEnd = Int(region, "loop_end") ?? Int(region, "loopend");
        int end = nativeEnd is { } frame ? Rescale(frame) : decodedLength;
        double crossfadeSeconds = region.Opcodes.TryGetValue("loop_crossfade", out string? cf) && double.TryParse(cf, NumberStyles.Float, CultureInfo.InvariantCulture, out double cfs) ? cfs : 0.0;
        int crossfade = Math.Max(0, (int)Math.Round(crossfadeSeconds * targetRate, MidpointRounding.AwayFromZero));
        return ("sustain", start, end, crossfade);
    }

    /// <summary>A <c>trigger=release</c> region plays through the release path, which reads only the key and velocity ranges, the sample and its tune: the opcodes below have no effect on it.</summary>
    private static void WarnReleaseIgnored(SfzDocument.SfzRegion region, string sampleName, List<string> warnings)
    {
        static bool Ignored(string o) => o.StartsWith("seq_", StringComparison.Ordinal) || o is "lorand" or "hirand" or "pan" or "amp_veltrack" ||
            o.StartsWith("amp_velcurve_", StringComparison.Ordinal) || o.StartsWith("ampeg_", StringComparison.Ordinal) || o.StartsWith("fileg_", StringComparison.Ordinal) ||
            o.StartsWith("fil_", StringComparison.Ordinal) || o.StartsWith("fil1_", StringComparison.Ordinal) || o is "cutoff" or "resonance" ||
            o.Contains("lfo", StringComparison.Ordinal) || o.StartsWith("eg", StringComparison.Ordinal) && char.IsDigit(o.Length > 2 ? o[2] : ' ') || o.Contains("_oncc", StringComparison.Ordinal);
        string[] found = [.. region.Opcodes.Keys.Where(Ignored).Order(StringComparer.Ordinal)];
        if (found.Length > 0)
            warnings.Add($"AMP5394: the release region for sample '{sampleName}' ignores {string.Join(", ", found)}; release regions do not read round robin, random, filter, modulation, pan, their own envelope or velocity gain yet.");
    }

    /// <summary>
    /// SFZ07: <c>ampeg_attack</c>/<c>decay</c>/<c>sustain</c>/<c>release</c>/<c>hold</c> (seconds/percent) become the
    /// same integer <see cref="Engine.IntegerEnvelope"/> <c>S08</c> wired into the renderer, so an SFZ-authored
    /// envelope plays exactly like a <c>set.json</c> <c>"envelope"</c> one does. Returns null (today's fixed fade,
    /// unchanged) when the region has none of these opcodes.
    /// </summary>
    private static IntegerEnvelope? ReadEnvelope(SfzDocument.SfzRegion region, string sampleName, int sampleRate, List<string> warnings)
    {
        bool any = region.Opcodes.ContainsKey("ampeg_attack") || region.Opcodes.ContainsKey("ampeg_decay") ||
                   region.Opcodes.ContainsKey("ampeg_sustain") || region.Opcodes.ContainsKey("ampeg_release") ||
                   region.Opcodes.ContainsKey("ampeg_hold");
        if (!any)
        {
            return null;
        }

        int Ticks(string opcode) => region.Opcodes.TryGetValue(opcode, out string? v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
            ? Math.Max(0, (int)Math.Round(seconds * sampleRate, MidpointRounding.AwayFromZero))
            : 0;

        double sustainPercent = region.Opcodes.TryGetValue("ampeg_sustain", out string? sv) && double.TryParse(sv, NumberStyles.Float, CultureInfo.InvariantCulture, out double sp) ? Math.Clamp(sp, 0, 100) : 100;
        return new IntegerEnvelope(Ticks("ampeg_attack"), Ticks("ampeg_decay"), (int)Math.Round(sustainPercent * IntegerEnvelope.One / 100.0), Ticks("ampeg_release"), Ticks("ampeg_hold"));
    }

    /// <summary>
    /// SFZ09: <c>lfo01_freq</c> (Hz)/<c>lfo01_pitch</c> (cents depth)/<c>lfo01_delay</c> (seconds) become a pitch LFO on the
    /// region (<c>PlayExpressiveNote</c> is the only path that can play a time-varying pitch, so a region with an LFO
    /// forces its whole block through that path — see <see cref="Instrument.NeedsPerFrameModulation"/>). Only LFO 1 (pitch) is read;
    /// further-numbered LFOs and pan/volume depth are not. <c>lfo01_wave</c> other than triangle (SFZ's own default) is
    /// kept-and-warned and still renders as a triangle rather than silently using the wrong shape.
    /// </summary>
    private static (int FreqMilliHz, int DepthCents, int DelaySamples) ReadLfo(SfzDocument.SfzRegion region, string sampleName, int sampleRate, List<string> warnings)
    {
        bool any = region.Opcodes.ContainsKey("lfo01_freq") || region.Opcodes.ContainsKey("lfo01_pitch");
        if (!any)
        {
            return (0, 0, 0);
        }

        if (region.Opcodes.TryGetValue("lfo01_wave", out string? wave) && wave != "0")
        {
            warnings.Add($"AMP5394: 'lfo01_wave' other than triangle is not read yet (sample '{sampleName}'); the LFO still renders as a triangle wave.");
        }

        double freqHz = region.Opcodes.TryGetValue("lfo01_freq", out string? fv) && double.TryParse(fv, NumberStyles.Float, CultureInfo.InvariantCulture, out double f) ? Math.Max(0, f) : 0;
        int depthCents = region.Opcodes.TryGetValue("lfo01_pitch", out string? dv) && double.TryParse(dv, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? (int)Math.Round(d, MidpointRounding.AwayFromZero) : 0;
        double delaySeconds = region.Opcodes.TryGetValue("lfo01_delay", out string? lv) && double.TryParse(lv, NumberStyles.Float, CultureInfo.InvariantCulture, out double l) ? Math.Max(0, l) : 0;
        if (freqHz <= 0 || depthCents == 0)
        {
            return (0, 0, 0);
        }

        return ((int)Math.Round(freqHz * 1000, MidpointRounding.AwayFromZero), depthCents, (int)Math.Round(delaySeconds * sampleRate, MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// SFZ08: <c>fileg_attack</c>/<c>decay</c>/<c>sustain</c>/<c>release</c>/<c>hold</c> build the same <see cref="Engine.IntegerEnvelope"/>
    /// shape <c>ampeg_*</c> does, applied to the cutoff instead of the amplitude: <c>fileg_depth</c> (cents, may be negative to close the
    /// filter instead of opening it) is how far the envelope moves the cutoff at its peak. Returns a null envelope (today's static-or-veltracked
    /// cutoff, unchanged) when the region has none of the <c>fileg_*</c> opcodes or <c>fileg_depth</c> is 0 (an envelope with no depth does
    /// nothing, same principle as <c>fil_veltrack</c> doing nothing at 0).
    /// </summary>
    private static (IntegerEnvelope? Envelope, int DepthCents) ReadFilterEnvelope(SfzDocument.SfzRegion region, int sampleRate)
    {
        bool any = region.Opcodes.ContainsKey("fileg_attack") || region.Opcodes.ContainsKey("fileg_decay") ||
                   region.Opcodes.ContainsKey("fileg_sustain") || region.Opcodes.ContainsKey("fileg_release") ||
                   region.Opcodes.ContainsKey("fileg_hold");
        int depthCents = region.Opcodes.TryGetValue("fileg_depth", out string? dv) && double.TryParse(dv, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? (int)Math.Round(d, MidpointRounding.AwayFromZero) : 0;
        if (!any || depthCents == 0)
        {
            return (null, 0);
        }

        int Ticks(string opcode) => region.Opcodes.TryGetValue(opcode, out string? v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
            ? Math.Max(0, (int)Math.Round(seconds * sampleRate, MidpointRounding.AwayFromZero))
            : 0;

        double sustainPercent = region.Opcodes.TryGetValue("fileg_sustain", out string? sv) && double.TryParse(sv, NumberStyles.Float, CultureInfo.InvariantCulture, out double sp) ? Math.Clamp(sp, 0, 100) : 100;
        return (new IntegerEnvelope(Ticks("fileg_attack"), Ticks("fileg_decay"), (int)Math.Round(sustainPercent * IntegerEnvelope.One / 100.0), Ticks("fileg_release"), Ticks("fileg_hold")), depthCents);
    }

    private const string VelCurvePrefix = "amp_velcurve_";

    /// <summary>The MIDI velocity index (0-127) of an <c>amp_velcurve_NNN</c> opcode name, or null when it is not one (including a malformed one, which should still warn as unknown).</summary>
    private static int? VelCurveIndex(string opcode) =>
        opcode.StartsWith(VelCurvePrefix, StringComparison.Ordinal) &&
        int.TryParse(opcode.AsSpan(VelCurvePrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n is >= 0 and <= 127
            ? n : null;

    /// <summary>
    /// SFZ10a: a static, per-region velocity-to-amplitude curve (<c>&lt;curve&gt;</c>-block <c>vNNN</c> points are Phase 2's other
    /// use of the same idea and are not read here, only the inline <c>amp_velcurve_NNN</c> region opcode is). Points not given are
    /// linearly interpolated between the nearest ones that are; velocities below the lowest or above the highest given point hold
    /// that point's level. Returns null (the existing, unchanged linear response) when the region has no such opcode at all.
    /// </summary>
    private static int[]? BuildVelCurve(SfzDocument.SfzRegion region) => VelCurveOf(region.Opcodes);

    /// <summary>The 128 levels (Q15) of the <c>amp_velcurve_NNN</c> opcodes of a set of opcodes, or null when there are none.</summary>
    /// <param name="opcodes">The opcodes.</param>
    /// <returns>The table, or null.</returns>
    internal static int[]? VelCurveOf(IReadOnlyDictionary<string, string> opcodes)
    {
        SortedDictionary<int, double> points = [];
        foreach ((string opcode, string value) in opcodes)
        {
            if (VelCurveIndex(opcode) is { } index && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double level))
            {
                points[index] = Math.Clamp(level, 0.0, 1.0);
            }
        }

        if (points.Count == 0)
        {
            return null;
        }

        int[] table = new int[128];
        (int Index, double Level)[] known = [.. points.Select(p => (p.Key, p.Value))];
        for (int v = 0; v < 128; v++)
        {
            (int Index, double Level) before = known.Where(p => p.Index <= v).DefaultIfEmpty(known[0]).Last();
            (int Index, double Level) after = known.Where(p => p.Index >= v).DefaultIfEmpty(known[^1]).First();
            double level = before.Index == after.Index ? before.Level : before.Level + ((after.Level - before.Level) * (v - before.Index) / (after.Index - before.Index));
            table[v] = (int)Math.Round(level * 32768.0, MidpointRounding.AwayFromZero);
        }

        return table;
    }

    /// <summary>Resolves <paramref name="relativeToRoot"/> under <paramref name="rootDir"/>, refusing any path that escapes it (no <c>..</c> trick, no rooted path), reads it and records its hash for the plan.</summary>
    /// <summary>Resolves <paramref name="relativeToRoot"/> against <paramref name="rootDir"/> (the including file's own folder, or the root <c>.sfz</c>'s
    /// folder for a <c>sample=</c> path — see <see cref="Read"/>), refusing a result outside <paramref name="boundary"/> (no escaping via <c>..</c> or a
    /// rooted path), reads it and records its hash for the plan.</summary>
    private static byte[] ReadUnder(string rootDir, string boundary, bool projectJail, string relativeToRoot, Dictionary<string, string> usedFiles)
    {
        string full = Locate(rootDir, boundary, projectJail, relativeToRoot);
        byte[] bytes = File.ReadAllBytes(full);
        AddUsed(usedFiles, rootDir, full, bytes);
        return bytes;
    }

    // where a path of the SFZ file points: refused outside the boundary or when the file is not there (one rule for Read and UsedFiles)
    private static string Locate(string rootDir, string boundary, bool projectJail, string relativeToRoot)
    {
        string normalized = relativeToRoot.Replace('\\', '/');
        string full;
        try
        {
            full = Path.GetFullPath(Path.Combine(rootDir, normalized.Replace('/', Path.DirectorySeparatorChar)));
        }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException)
        {
            // a name of thousands of characters or with characters no file name has: an error of the SFZ file, not an exception that ends the build
            throw new AmpleException("AMP5395", $"'{Shown(relativeToRoot)}' is not a usable file name.");
        }

        string boundaryWithSep = boundary.EndsWith(Path.DirectorySeparatorChar) ? boundary : boundary + Path.DirectorySeparatorChar;
        if (!full.StartsWith(boundaryWithSep, StringComparison.OrdinalIgnoreCase))
        {
            throw new AmpleException("AMP5395", $"'{Shown(relativeToRoot)}' is outside the allowed folder; this is not allowed.");
        }

        // inside the jail but in the private folder of the project (.ample: takes, history, settings): the one rule for it
        if (Ample.Audio.IO.ProjectPath.IsPrivate(Path.GetRelativePath(boundary, full)))
        {
            throw new AmpleException("AMP5395", $"'{Shown(relativeToRoot)}' is in the private folder of the project (.ample); this is not allowed.");
        }

        if (projectJail)
        {
            // the checks of every other file a block reads: no link out of the project, nothing of .ample through a link
            try
            {
                full = EngineFiles.Resolve(boundary, Path.GetRelativePath(boundary, full));
            }
            catch (AmpleException ex)
            {
                throw new AmpleException("AMP5395", $"'{Shown(relativeToRoot)}' cannot be used: {ex.Message}");
            }
        }

        if (!File.Exists(full))
        {
            throw new AmpleException("AMP5395", $"'{Shown(relativeToRoot)}' (referenced from the SFZ file) does not exist.");
        }

        return full;
    }

    private static bool IsThere(string rootDir, string boundary, bool projectJail, string relativeToRoot)
    {
        try
        {
            _ = Locate(rootDir, boundary, projectJail, relativeToRoot);
            return true;
        }
        catch (AmpleException)
        {
            return false;   // not there, or a place it may not read
        }
    }

    private static string AsText(byte[] bytes) => System.Text.Encoding.UTF8.GetString(bytes);

    /// <summary>A name from the file in a message: at most 80 characters, and no control characters (the name can be as long as the file).</summary>
    private static string Shown(string name)
    {
        string clean = new([.. name.Select(c => char.IsControl(c) ? '?' : c)]);
        return clean.Length <= 80 ? clean : clean[..80] + "...";
    }

    private static void AddUsed(Dictionary<string, string> usedFiles, string rootDir, string fullPath, byte[]? bytes = null)
    {
        string rel = Path.GetRelativePath(rootDir, fullPath).Replace('\\', '/');
        bytes ??= File.ReadAllBytes(fullPath);
        usedFiles[rel] = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    // the same entry as AddUsed, hashed through FileHashCache (the same sha256 of the bytes, remembered while size and time stay)
    private static void AddUsedFile(Dictionary<string, string> usedFiles, string rootDir, string fullPath) =>
        usedFiles[Path.GetRelativePath(rootDir, fullPath).Replace('\\', '/')] = "sha256:" + FileHashCache.Sha256Hex(fullPath);
}
