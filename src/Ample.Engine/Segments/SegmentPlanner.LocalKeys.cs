using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Engine.Segments;

internal sealed partial class SegmentPlanner
{
    /// <summary>Gets the number of keys that were worked out (not found in this planner's memory).</summary>
    /// <summary>Gets how often an instrument went on from where its last range ended.</summary>
    public long ReusedInstruments => shared.Running.Reused;

    public int KeyEvaluations => shared.Stats.KeyEvaluations;

    /// <summary>Gets the bars whose transition had to be computed by this planner, as (block, bar the transition starts at).</summary>
    public SafeList<(string Block, int Bar)> AdvancedBars => shared.Stats.AdvancedBars;

    /// <summary>Gets the segments this planner made (not found in the store), as (block, bar).</summary>
    public SafeList<(string Block, int Bar)> MadeSegments => shared.Stats.MadeSegments;

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32];

    private bool IsInstrument(string name) => InstrumentLike(Block(name));

    // a plugin instrument is one in a program without plugins too: how long an effect after it lasts is asked of it
    // an instrument, or a speech or sequencer block that has no twin and plays the take PulseSession rendered when the song opened (like an instrument that has no twin)
    private bool InstrumentLike(BlockNode block) =>
        StreamingInstruments.Types.Contains(block.Type) || block.Type == "plugin-instrument" || (StreamingInstruments.RendersOnOpen(block.Type) && Takes is not null && Takes.ContainsKey(block.Name));

    /// <summary>What a block is, apart from what it reads: type, values, rate, song bars, length, and for an instrument its bars and seed; for the master where its input sits.</summary>
    private string Fingerprint(string name)
    {
        return shared.Fingerprints.GetOrCompute(name, () => FingerprintOf(name));
    }

    private string FingerprintOf(string name)
    {
        BlockNode block = Block(name);
        Func<string, string> text = Text(block);
        StringBuilder key = new(block.Type);
        string? music = MusicIdentity(block);
        if (spec.Templates.TryGetValue(block.Type, out TemplateSpec? template))
        {
            foreach (string p in template.Parameters.Keys.Order(StringComparer.Ordinal))
            {
                if (music is null || p is not ("file" or "source" or "samples")) key.Append('\n').Append(p).Append('=').Append(text(p));
            }
        }

        key.Append(music);
        if (LaneOutputOf(block) is { } output) key.Append(";out=").Append(output);   // two lanes of one block are two sounds
        key.Append(CultureInfo.InvariantCulture, $"\nrate={Rate};songBars={songBars};len={Length(name)}");
        // a talkbox with level matched brings its voice to the level of the WHOLE modulator: what changes it anywhere changes every bar
        if (block.Type == "talkbox" && TalkBoxMatched(block) && KeyOf(block) is { } voice) key.Append(";voice=").Append(ChainIdentity(voice.Block));
        // a normalize's gain and a denoise's noise floor are measured over the WHOLE input: what changes it anywhere changes every bar
        if (IsMeasuredEffect(block) && !IsOff(block)) key.Append(";whole=").Append(ChainIdentity(Input(block).Block));
        if (IsInstrument(name))
        {
            // the channels of the twin come from all the notes (a panned note makes a synth stereo), so a change anywhere changes how every bar is made
            key.Append(CultureInfo.InvariantCulture, $";bars={BuiltBars(block)};seed={BuildEngine.RenderSeed(doc, block)}");
            // the sample files a set or kit plays (path, size, write time and content): a round robin or a layer is picked over the whole take, so a file anywhere changes every bar
            if (music is null && SampleFiles(block) is { Length: > 0 } files) key.Append(";files=").Append(Hash(files));
            // a built-in kit is a table of voices in the code (its fingerprint is in Build's plan too): a changed voice is a new key
            if (block.Type == "drums" && DrumKits.NameOf(block) is { } kit && DrumKits.IsVoiceKit(kit))
            {
                key.Append(";kit=").Append(DrumKits.Fingerprint(kit));
            }

            // the voices of a drums block that come from drum-voice blocks of the song or from a file are made from their text: it is part of the key, whatever take it plays
            if (block.Type is "drums" or "drum-voice") key.Append(DrumVoiceIdentity(block));

            // what cuts a sampler 2.0 or a voice of a drum block reaches every hit before it: any of them is a change of the whole take
            if (block.Type is "sampler" or "drums" or "drum-voice") key.Append(ChokeIdentity(block));

            // a free LFO or oscillator counts from the song: where the block starts decides its sound (and only then, so the key of an older song stays)
            if (FreePhase.OriginIn(block, doc.Blocks) is int freeFrom) key.Append(CultureInfo.InvariantCulture, $";freePhaseFrom={freeFrom}");

            key.Append(CultureInfo.InvariantCulture, $";channels={Facts(name).Channels}");
            // the volume, expression and pan of the clip change every bar: a kept segment of the old level must not play again (#3152)
            if (LevelsOf(block) is { } levels) key.Append(";levels=").Append(Hash(levels.Key));
        }
        else if (block.Type == "master") key.Append(CultureInfo.InvariantCulture, $";shift={Shift(block)}");
        else
        {
            // where an effect is placed (in the key; its sound depends on it only when it reads its input from another bar: the shift)
            foreach (Part part in block.Parts) key.Append(CultureInfo.InvariantCulture, $";part={part.At}:{part.Length}");
            if (EffectShift(block) is long moved and not 0) key.Append(CultureInfo.InvariantCulture, $";shift={moved}");
            if (Window(block) is { } window) key.Append(CultureInfo.InvariantCulture, $";window={window.At}+{window.Bars}");
        }

        key.Append(ImpulseIdentity(block));   // T6: the impulse response file of a convolution
        key.Append(SourceIdentity(block));

        return Hash(key.ToString());
    }

    // the parameters of a synth whose curve is read at every sample of the song
    private static readonly string[] SongTimeCurves = ["gain", "cutoff", "detune"];

    // the levels of the clip an instrument plays; none for a block that plays its take, which has them in it
    private ClipLevelCurve? LevelsOf(BlockNode block) => shared.Levels.GetOrCompute(block.Name, () =>
        !ClipLevelCurve.AppliesTo(block.Type) || (Takes is not null && Takes.ContainsKey(block.Name)) || NotesBytes(block) is not { } own ? null
            : ClipLevelCurve.Read(own, Bar, Rate));

    // The cuts of a block in a choke group (its choke input, the notes of the samplers and the hits of the drum blocks that cut it), by input name and content
    private string ChokeIdentity(BlockNode block)
    {
        StringBuilder s = new();
        foreach (FromLine feed in StreamingInstruments.ChokeFeeds(block, doc.Blocks).OrderBy(f => f.Input, StringComparer.Ordinal))
        {
            byte[]? bytes = CutBytes(feed);
            s.Append(";cut.").Append(feed.Input).Append('=').Append(bytes is not null ? Hash(Convert.ToHexString(SHA256.HashData(bytes))) : feed.Block + "." + feed.Output);
        }

        return s.ToString();
    }

    // What the voices of a drums block are made from when they come from the song or a file: the text of every drum-voice block and file the kit and the voice
    // sections name, and the kit a block starts from (the twin makes the voices from them, so they decide its audio; with a take, the take's hash is in the key too)
    private string DrumVoiceIdentity(BlockNode block)
    {
        IReadOnlyDictionary<string, BlockNode> voices = DrumKitSources.VoiceBlocks(doc.Blocks);
        StringBuilder s = new();
        // a built-in kit is in the key by its fingerprint already (and the kit a drum-voice block starts from comes with that block)
        // (a drum-voice block names no kit in its key elsewhere, so its built-in kit and its .ampledrum file are here)
        string kit = DrumKitSources.KitOf(block);
        bool voiceBlock = block.Type == "drum-voice";
        IEnumerable<(string Label, string Hash)> own = DrumKitSources.IsVoiceSource(kit) && (voiceBlock || !DrumKits.IsVoiceKit(kit)) ? DrumKitSources.PlanOf(kit, ProjectRoot, voices) : [];
        string file = voiceBlock ? block.Parameters.LastOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"') ?? string.Empty : string.Empty;
        if (file.Length > 0) own = own.Concat(DrumKitSources.PlanOf(file, ProjectRoot, voices));
        foreach ((string label, string hash) in own.Concat(DrumKitSources.PlanOfSections(block, ProjectRoot, doc.Blocks)))
        {
            s.Append(";voices.").Append(Portable(label)).Append('=').Append(Portable(hash));
        }

        return s.ToString();
    }

    /// <summary>
    /// Gets whether the keys of this planner leave out WHERE the project is and the write time of its files, so two opens of the same song in different folders (the temporary
    /// stage of a player) share the checkpoints of the persistent store. The size and the content hash of every file stay in the key: a changed file is still a miss.
    /// </summary>
    public bool PortableKeys { get; init; }

    // A key text with the project folder said as "<project>" and, in the line of a file ("path|size|time|content"), without the write time; unchanged when the keys are not portable.
    // A file outside the project keeps its full path (a pack or a SoundFont of the machine is the same file in every stage).
    internal string Portable(string text)
    {
        if (!PortableKeys || ProjectRoot.Length == 0 || text.Length == 0) return text;
        return PortableKeyText.Of(text, Path.GetFullPath(ProjectRoot).TrimEnd('\\', '/'));   // the shape it reads is described there
    }

    // What a block is made from besides its flat values: the values of its sections (voices, patches, bands) and, for a block that plays a take made by Build, the take
    // itself (the sections, the synth and drum-voice blocks it reads, the kit it starts from and the files, all decided its audio). Empty for any other block.
    private string SourceIdentity(BlockNode block)
    {
        StringBuilder s = new();
        if (block.Sections.Count > 0 && spec.Templates.TryGetValue(block.Type, out TemplateSpec? template))
        {
            s.Append(";sections=").Append(Hash(string.Join('\n', UnitValues.SectionValues(block.Sections, template.Sections))));
        }

        if (Takes is not null && Takes.TryGetValue(block.Name, out short[][]? take))
        {
            s.Append(";take=").Append(shared.SampleFiles.GetOrCompute("take|" + block.Name, () => TakeHash(take)));
        }

        // a float take is read as floats where it is played: a change below the 16-bit steps is a change too
        if (FloatMixes is not null && FloatMixes.TryGetValue(block.Name, out float[][]? floats))
        {
            s.Append(";floats=").Append(shared.SampleFiles.GetOrCompute("floats|" + block.Name, () => FloatHash(floats)));
        }

        return s.ToString();
    }

    private static string FloatHash(float[][] take)
    {
        using IncrementalHash sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(BitConverter.GetBytes(take.Length));
        foreach (float[] channel in take)
        {
            sha.AppendData(BitConverter.GetBytes(channel.Length));
            sha.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(channel.AsSpan()));
        }

        return Convert.ToHexString(sha.GetHashAndReset());
    }

    private static string TakeHash(short[][] take)
    {
        using IncrementalHash sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(BitConverter.GetBytes(take.Length));
        foreach (short[] channel in take)
        {
            sha.AppendData(BitConverter.GetBytes(channel.LongLength));
            sha.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(channel.AsSpan()));
        }

        return Convert.ToHexString(sha.GetHashAndReset())[..32];
    }

    internal readonly record struct InstrumentFacts(int Channels, bool Seekable, long LongestHit);

    // what is known of an instrument only by making its twin (a SoundFont player reads its font to say): its channels, whether it can start inside its take, its longest hit.
    // The twin is made once per block per run, or never when an earlier run wrote the three down (a record of the checkpoint store under what the twin is made from)
    private InstrumentFacts Facts(string name) => shared.Facts.GetOrCompute(name, () => FactsFresh(name));

    private InstrumentFacts FactsFresh(string name)
    {
        BlockNode block = Block(name);
        string id = Hash($"facts|{Identity(block)}|songBars={songBars}|bar={Bar}|mode={Ample.Audio.Engine.ChannelMode.Of(block, doc)}");
        if (Disk?.TryTransition(DiskScope, id, "facts") is { } written && DecodeFacts(written) is { } known)
        {
            shared.Stats.AddDiskFact();
            return known;
        }

        IStreamingInstrument twin = Make(block);
        InstrumentFacts facts = new(twin.Channels, twin is ISeekableInstrument, twin is ISeekableInstrument seekable ? seekable.LongestHitFrames : -1);
        if (Disk is { } disk)
        {
            disk.RecordTransition(DiskScope, id, "facts", EncodeFacts(facts));
            disk.Flush(DiskScope, id);
        }

        return facts;
    }

    private static string EncodeFacts(InstrumentFacts facts)
    {
        byte[] bytes = new byte[16];
        bytes[0] = (byte)facts.Channels;
        bytes[1] = (byte)(facts.Seekable ? 1 : 0);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(2), facts.LongestHit);
        return Convert.ToHexString(bytes);
    }

    private static InstrumentFacts? DecodeFacts(string hex)
    {
        byte[] bytes = Convert.FromHexString(hex);
        if (bytes[0] is < 1 or > 2 || bytes[1] > 1 || bytes.AsSpan(10).ContainsAnyExcept((byte)0)) return null;
        return new InstrumentFacts(bytes[0], bytes[1] == 1, BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(2)));
    }

    // where the input of a block is read in its own frames: the master's at its place on the song (PlacedShift), a placed
    // effect's from its own bar (EffectShift)
    private long Shift(BlockNode block) => block.Type == "master" ? PlacedShift(block, Input(block)) : EffectShift(block);

    // a block has a state at the bar lines when its twin can save and restore it; a reverse is a time mapping, other blocks are keyed by everything before them
    private bool IsStateful(string name)
    {
        return shared.Stateful.GetOrCompute(name, () =>
        {
            BlockNode block = Block(name);
            if (IsInstrument(name)) return Facts(name).Seekable;
            if (block.Type == "reverse" || PlaysTake(name)) return false;   // a played take keeps no state: its frames are read from it
            return ShapeTwin(block) is IStatefulEffect;
        });
    }

    // an instrument that is exactly seekable and saves no state: the state at a bar line is empty without playing the bars before it
    private bool IsStateFree(string name)
    {
        return shared.StateFree.GetOrCompute(name, () => IsInstrument(name) && Make(Block(name)) is ISeekableInstrument { HasNoState: true });
    }

    private int LatencyOf(string name)
    {
        return shared.Latencies.GetOrCompute(name, () =>
        {
            BlockNode block = Block(name);
            return block.Type == "reverse" || IsSumming(block) ? 0 : LatencyFramesOf(block);
        });
    }

    private long LongestHit(string name)
    {
        return Facts(name).LongestHit;
    }

    internal sealed record VoiceWindow(long Start, long End, string Text);

    internal readonly record struct NoteLine(long BarStart, bool Tied, string Text);

    // the notes of a notes output, parsed once per planner (they are a function of the song, like the voices): the per-bar windows read the same text the parse gave
    private NoteLine[] NoteLinesOf(string source)
    {
        return shared.NoteLines.GetOrCompute(source, () =>
        {
            using JsonDocument json = JsonDocument.Parse(notes[source]);
            List<NoteLine> lines = [];
            foreach (JsonElement n in json.RootElement.GetProperty("notes").EnumerateArray())
            {
                bool tied = n.TryGetProperty("tie", out JsonElement t) && t.ValueKind == JsonValueKind.True;
                lines.Add(new NoteLine((long)(n.GetProperty("bar").GetInt32() - 1) * Bar, tied, n.GetRawText()));
            }

            return [.. lines];
        });
    }

    /// <summary>Gets the project folder the instruments find their files in (a sample set or SoundFont of the project); empty when the song names only packs.</summary>
    public string ProjectRoot { get; init; } = string.Empty;

    /// <summary>Gets the takes of the instrument blocks that have no live twin (by block name, one array per channel), or null.</summary>
    public IReadOnlyDictionary<string, short[][]>? Takes { get; init; }

    /// <summary>Gets the blocks that keep a float take (takes float, ample 3): they play their take, rounded in <see cref="Takes"/>, as the 16-bit blocks after them read it.</summary>
    public IReadOnlySet<string>? FloatPlays { get; init; }

    /// <summary>Gets the float takes the master reads (by the name of its input block, one array per channel): the master limits and dithers them as Build does.</summary>
    public IReadOnlyDictionary<string, float[][]>? FloatMixes { get; init; }

    // the synth's voices as Build makes them (SynthRenderer.VoicesOf: ties joined, slides and portamento made paths), each with the frames it sounds and everything it is made from
    internal List<VoiceWindow> SynthVoicesOf(BlockNode block)
    {
        return shared.SynthVoices.GetOrCompute(block.Name, () => SynthVoicesFresh(block));
    }

    private List<VoiceWindow> SynthVoicesFresh(BlockNode block)
    {
        if (block.Sections.Count > 0) throw new NotSupportedException($"{block.Name}: a synth with sections is not played by the streaming twin");
        Func<string, string> text = Text(block);
        string T(string name) => (text(name) ?? string.Empty).Trim().Trim('"');
        List<VoiceWindow> list = [];
        if (T("enabled") != "off")
        {
            SynthRenderer.SynthSettings settings = SynthRenderer.SettingsOf(T, Rate);
            byte[] data = notes[block.Froms.Single(f => f.Input == "notes").Block];
            (List<SynthRenderer.SynthNote> voices, Dictionary<int, List<(int Start, int End, int Pitch)>> paths) = SynthRenderer.VoicesOf(
                data, 1, Math.Max(1, BuiltBars(block)), Bar, (decimal)Timing(1, songBars).BeatsPerBar, Rate,
                TieJoin.BlockFrames(block, AmpleVersions.Of(doc.Project)));
            for (int i = 0; i < voices.Count; i++)
            {
                List<(int Start, int End, int Pitch)>? path = paths.GetValueOrDefault(i);
                SynthRenderer.SynthVoice voice = new(voices[i], path, SynthRenderer.AtNote(settings, T, voices[i].Start, Bar, Rate), Rate);
                list.Add(new VoiceWindow(voices[i].Start, voices[i].Start + voice.Total, voices[i] + "|" + string.Join(';', path ?? [])));
            }
        }

        return list;
    }

    // the instruments whose bar window NotesWindow knows; any other instrument with a live twin plays its take when exact frames are asked (KeyAudited, TakeReason)
    private static readonly HashSet<string> KeyedTypes = new(
        ["synth", "gm", "drums", "drum-voice", "sequencer", "tracker", "bass", "piano", "sampler", "delay-llama", .. StreamingInstruments.Mda], StringComparer.Ordinal);

    /// <summary>Whether the segment key of an instrument type is audited (NotesWindow knows what a bar of it reads).</summary>
    /// <param name="type">The block type.</param>
    /// <returns>True when its key is worked out from its notes or text.</returns>
    internal static bool KeyAudited(string type) => KeyedTypes.Contains(type);

    /// <summary>
    /// Why a block plays its take in Pulse's Exact mode, or null: the reason the live twin gives (<see cref="StreamingInstruments.TakeReason"/>), else an instrument
    /// whose segment key is not audited (its exact frames would be refused, so Exact mode would play nothing).
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="projectRoot">The project.</param>
    /// <param name="voiceBlocks">The drum-voice blocks of the song by name, or null.</param>
    /// <param name="song">The blocks of the song, or null.</param>
    /// <returns>The reason, or null.</returns>
    internal static string? TakeReason(
        BlockNode block, string? projectRoot, IReadOnlyDictionary<string, BlockNode>? voiceBlocks = null, IReadOnlyCollection<BlockNode>? song = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (StreamingInstruments.TakeReason(block, projectRoot, voiceBlocks, song) is { } why) return why;
        // a synth 2.0 has a live twin, but its segment key (chains, LFOs on the song clock, free phases) is not audited: the exact segments play its take
        if (block.Type == "synth" && block.Sections.Count > 0) return "the exact key of a synth 2.0 is not audited";
        return StreamingInstruments.Types.Contains(block.Type) && !KeyAudited(block.Type) ? $"the exact key of a {block.Type} is not audited" : null;
    }

    /// <summary>
    /// Why a plugin block plays its take, or null for every other block and for one that plays live: a plugin is never exact, and a program that runs no plugins has only the take
    /// (the one made here, or the sound that came with a package).
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="exact">Whether the session plays exact.</param>
    /// <param name="song">The blocks of the song, or null: a clip that bends is then not seen.</param>
    /// <returns>The reason, or null.</returns>
    internal static string? PluginTakeReason(BlockNode block, bool exact, IReadOnlyCollection<BlockNode>? song = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type is not ("plugin-instrument" or "plugin-effect")) return null;
        if (exact) return "a plugin plays its take in exact";
        IReadOnlyDictionary<string, string> live = block.Type == "plugin-effect" ? StreamingEffects.ExtendedLabels : StreamingInstruments.ExtendedLabels;
        if (!live.ContainsKey(block.Type)) return "plugins do not run here";
        return song is null ? null : PluginBendReason(block, song);
    }

    // Build bends the sound of a plugin after it is rendered; the pieces the segments ask of a plugin are not bent (its live form in the Studio's Live mode bends by itself,
    // PluginBend). The clip is found through the note blocks between
    private static string? PluginBendReason(BlockNode block, IReadOnlyCollection<BlockNode> song)
    {
        if (block.Type != PluginSchema.BlockType) return null;
        BlockNode? at = block;
        for (int step = 0; step < 32 && at?.Froms.FirstOrDefault(f => !f.Disabled && f.Input == StreamingInstruments.NotesInput(at.Type)) is { } from; step++)
        {
            at = song.FirstOrDefault(b => b.Name == from.Block);
            if (at?.Type != "midi-clip") continue;
            bool bends = at.Parameters.Any(p => (p.Name == "bend" && p.Value.Trim().Trim('"').Length > 0)
                || (p.Name == "notes" && p.Value.Contains("bend", StringComparison.Ordinal)));
            return bends ? $"its clip {at.Name} bends the pitch, which is worked out on the whole take" : null;
        }

        return null;
    }

    /// <summary>
    /// What can sound in bar j of an instrument, from the notes. Only the instruments whose dependences are known are accepted; any other type is refused.
    /// A synth: its voices as Build makes them, those that sound in the bar (so a tie, a slide or a portamento later on is in the voice). A bass and a piano: the notes of
    /// the bars whose hits can reach the bar (a hit is made from the notes of its own bar, and starts within a humanize offset of it); when humanize is on the hits draw
    /// from one stream in the order of the notes, so what a hit gets depends on every note before it and the window then reaches back to the start.
    /// </summary>
    private string NotesWindow(BlockNode block, int bar)
    {
        long lo = (long)bar * Bar, hi = lo + Bar;
        if (Takes is not null && Takes.ContainsKey(block.Name)) return Hash("take");   // the take is in the fingerprint of the block: every bar of it depends on all of it
        RefuseLivePlugins(block);
        if (!KeyAudited(block.Type))
        {
            throw new NotSupportedException($"{block.Name}: the segment key of a {block.Type} is not audited (per-note streams, choke groups, sample sets); it is refused, not guessed");
        }

        StringBuilder sb = new();
        switch (block.Type)
        {
            case "synth":
                foreach (VoiceWindow v in SynthVoicesOf(block))
                {
                    if (v.Start < hi && v.End > lo) sb.Append(v.Text).Append(';');
                }

                break;
            case "gm":
                // the level of the take (level auto) and the fade at its end are measured over the whole take, so a note anywhere (or the font) changes every bar:
                // the window of every bar is the identity of the whole take, and nothing smaller is exact
                return shared.GmWindows.GetOrCompute(block.Name, () =>
                {
                    FromLine notesFrom = block.Froms.Single(f => f.Input == "notes");
                    return Hash(Portable(StreamingInstruments.GmIdentity(
                        block, spec.Templates[block.Type], notes[notesFrom.Block], Timing(1, songBars), BuiltBars(block),
                        BuildEngine.RenderSeed(doc, block), ProjectRoot, Content)));
                });
            case "drums":
                // a drum block plays from its own text and keeps no state between bars (its hits are made from the text, the seed and the files, all in the fingerprint);
                // what a bar can hear of the hits before it (a tail, a round robin, a choke by a later hit) is the same for the whole take, so no notes belong to it
                return Hash("own text");
            case "drum-voice":
                // its pattern plays from its own text (in the fingerprint, like a drums block); its notes are summed into one take, so any note changes every bar
                return Hash("own text;notes=" + (NotesBytes(block) is { } noteBytes ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(noteBytes)) : "none"));
            case "sequencer":
                // its channels play from the sequence (in the fingerprint with the files it names), the notes of a pattern come from it alone and no notes come in
                return Hash("own text");
            case "tracker":
                // its music and its values are in the fingerprint, and what sounds in a bar depends on every row before it: that is in the state at the bar line. The notes that
                // come in are part of one walk through the module, so any of them changes the plan of every bar
                return Hash("own music;notes=" + (NotesBytes(block) is { } incoming ? Convert.ToHexString(SHA256.HashData(incoming)) : "none"));
            case "bass" or "piano":
                string human = (Text(block)("humanize") ?? string.Empty).Trim().Trim('"').TrimEnd('%', ' ');
                bool humanize = human.Length > 0 && !(double.TryParse(human, NumberStyles.Float, CultureInfo.InvariantCulture, out double amount) && amount == 0);
                long margin = humanize ? (20L * Rate / 1000) + 2 : 0;   // a hit starts up to 6 ms early or late; 20 ms is more than that
                // a sample set picks a round robin and a layer by the number of hits before the note (one stream per voice), so every earlier note counts
                bool sampled = SampleFiles(block).Length > 0;
                long longest = humanize || sampled ? -1 : LongestHit(block.Name);
                foreach (NoteLine n in NoteLinesOf(block.Froms.Single(f => f.Input == "notes").Block))
                {
                    if (n.BarStart < hi + margin && (longest < 0 || n.BarStart + Bar + longest + margin > lo)) sb.Append(n.Text).Append(';');
                }

                break;
            case "sampler":
                // one file (or set) played on the notes: no random stream, no choke. A bar hears the notes whose hit can reach it. The whole list counts when a
                // piece is tied (a tie continues, or silences, a hit struck any number of bars away) and for a sample set (round robins count every hit before).
                // Every written value is read here too: the renderer reads some the template does not list (ties)
                foreach (Parameter p in block.Parameters) sb.Append(p.Name).Append('=').Append(p.Value).Append(';');
                {
                    NoteLine[] all = NoteLinesOf(block.Froms.Single(f => f.Input == "notes").Block);
                    bool tiedNotes = all.Any(n => n.Tied);
                    bool set = SampleSet.FolderOf(ProjectRoot, block) is not null;
                    long reach = set ? -1 : LongestHit(block.Name);
                    foreach (NoteLine n in all)
                    {
                        if (tiedNotes || (n.BarStart < hi && (set || reach < 0 || n.BarStart + Bar + reach > lo))) sb.Append(n.Text).Append(';');
                    }
                }

                break;
            case "delay-llama":
            case "mda-epiano":
            case "mda-dx10":
            case "opl":
                // the voice's state at the bar line carries everything before it; the bar reads the notes that sound in it (as the twin makes them), and its place when a curve is read
                sb.Append(((IWindowedInstrument)ChannelFold.Inside(Make(block))).Window(lo, hi, bar));
                break;
            default:
                throw new NotSupportedException($"{block.Name}: the segment key of a {block.Type} is not audited (per-note streams, choke groups, sample sets); it is refused, not guessed");
        }

        return Hash(sb.ToString());
    }

    /// <summary>What bar j of a block reads: an instrument its notes that can sound there, an effect its input over the bar plus the look-ahead.</summary>
    // an effect or a mixer that plays its take (a float take in ample 3): it reads none of its inputs, so neither its key nor the work ahead goes under it
    private bool PlaysTake(string name) => Takes is not null && Takes.ContainsKey(name) && !IsInstrument(name);

    private string LocalKey(PlanContext ctx, string name, int bar)
    {
        if (shared.LocalKeys.TryGetValue((name, bar), out string? known)) return known;
        BlockNode block = Block(name);
        string key;
        if (PlaysTake(name))
        {
            // an effect or a mixer that plays its take (a float take in ample 3): the take is in the fingerprint and holds all that is under it, so the key reads no input
            // (the blocks under it are not made, and their takes may not even be read)
            key = Hash(Fingerprint(name) + "|take");
        }
        else if (IsInstrument(name))
        {
            // a curve on the gain, the cutoff or the detune is a function of the song's time: the same notes and state in another bar sound different, so the bar is part of the key
            Func<string, string> t = Text(block);
            bool curved = block.Type == "synth" && SongTimeCurves.Any(p => Automation.Is((t(p) ?? string.Empty).Trim().Trim('"')));
            curved |= LevelsOf(block) is { Moves: true } || GainCurve.Has(block);
            // a bent sound is read ahead over the bar line and its curve belongs to the place in the song: every note and the bar are in the key
            string bent = NotesBytes(block) is { } heard && StreamingInstruments.BendsAfter(block.Type) && Ample.Audio.Engine.PitchBend.Has(heard)
                ? "|bend|" + Convert.ToHexString(SHA256.HashData(heard)) + "|bar|" + bar.ToString(CultureInfo.InvariantCulture)
                : string.Empty;
            key = Hash(Fingerprint(name) + bent + "|notes|" + NotesWindow(block, bar) + (curved ? "|bar|" + bar.ToString(CultureInfo.InvariantCulture) : string.Empty));
        }
        else if (IsSumming(block))
        {
            // a mixer, bus or crossfade has no memory and no look-ahead: frame t of the output is made from frame t of each input (shifted by its placement), so the bar
            // reads each input's own key over the same bar; the values, the song-wide bus solo and the places are in MixIdentity, the one rule the state identity uses too
            RefuseMixShape(block);
            long from = (long)bar * Bar;
            FromLine[] lines = [.. block.Froms.Where(f => !f.Disabled)];
            string[] keys = EachInput(ctx, lines, (front, sub, i) =>
            {
                long shift = ReadShift(block, lines[i]);
                return front.SegKey(sub, lines[i].Block, from - shift, from + Bar - shift);
            });
            key = Hash(Fingerprint(name) + "|mix|" + MixIdentity(block, f => keys[Array.FindIndex(lines, x => x.Block == f.Block && x.Input == f.Input)]));
        }
        else
        {
            long shift = Shift(block), from = ((long)bar * Bar) - shift;
            int latency = LatencyOf(name);
            // a sidechain is read over the same frames as the sound it keys, and is 0 after its own end (Length): what changes it changes this bar
            long to = from + Bar + latency;
            string side = KeyOf(block) is { } keyFrom ? "|key|" + SegKey(ctx, keyFrom.Block, from, to) + "|" + Math.Clamp(Length(keyFrom.Block), from, to) : string.Empty;
            string control = ControlWindow(block, (long)bar * Bar, ((long)bar * Bar) + Bar + latency);
            key = Hash(Fingerprint(name) + "|in|" + SegKey(ctx, Input(block).Block, from, to) + side + "|ctl|" + control);
        }

        return shared.LocalKeys.GetOrAdd((name, bar), key);   // a second thread that worked the same key out gets the first one's (equal) text
    }

    /// <summary>The key of frames [a, b) of a block, local in time: the block, the span, the state it starts from at its bar line, and what each bar of the span reads.</summary>
    public string SegKey(string name, long a, long b) => SegKey(new PlanContext(), name, a, b);

    private string SegKey(PlanContext ctx, string name, long a, long b)
    {
        RefuseHeardPlugins(name);
        long length = Length(name);
        long from = Math.Max(0, a), to = Math.Min(b, length);
        if (from >= to) return Hash($"silence|{a}|{b}");
        string inside = Inside(ctx, name, from, to);
        return a == from && b == to ? inside : Hash($"clamp|{a}|{b}|{inside}");
    }

    private string Inside(PlanContext ctx, string name, long a, long b)
    {
        string memo = string.Create(CultureInfo.InvariantCulture, $"{name}|{a}|{b}");
        if (shared.SegmentKeys.TryGetValue(memo, out string? known)) return known;
        shared.Stats.AddKeyEvaluation();
        BlockNode block = Block(name);
        string key;
        if (block.Type == "reverse")
        {
            string input = Input(block).Block;
            long n = Length(input);
            key = Hash($"{Fingerprint(name)}|mirror|{n}|{a}|{b}|{SegKey(ctx, input, n - b, n - a)}");
        }
        else
        {
            WarmBeforeFollows(ctx, block, a, b);
            int first = (int)(a / Bar), last = (int)((b + Bar - 1) / Bar);
            StringBuilder sb = new();
            sb.Append(Fingerprint(name)).Append('|').Append(a).Append('|').Append(b).Append('|').Append(Entry(ctx, name, first));
            for (int j = first; j < last; j++) sb.Append('|').Append(LocalKey(ctx, name, j));
            key = Hash(sb.ToString());
        }

        return shared.SegmentKeys.GetOrAdd(memo, key);
    }

    // a block that reads a follow not measured yet waits for it at its first twin (the twin binds the controls), before it asks its input anything: its input's key
    // and frames over the same span are worked out first, while the follow is measured (they fill the planner's caches and change no key and no frame). On a cold exact
    // open of Transcendence the input chains of the blocks that read sun_presence started only after it (about 6 s after the follow, 2026-12-21)
    private void WarmBeforeFollows(PlanContext ctx, BlockNode block, long a, long b)
    {
        if (ledger is null || block.ControlRefs.Count == 0 || IsSumming(block) || !block.ControlRefs.Any(NotYetMeasured)) return;
        FromLine input;
        try
        {
            input = Input(block);
        }
        catch (NotSupportedException)
        {
            return;   // what the block reads is refused where it is played
        }

        long shift = Shift(block);
        _ = SegKey(ctx, input.Block, a - shift, b - shift);
        if (KeyOf(block) is { } keyFrom) _ = SegKey(ctx, keyFrom.Block, a - shift, b - shift);
        shared.Probe?.Invoke("warmed");
    }

    // the identity of what the block starts bar m from: its saved state when it has one, else everything it read before (nothing is claimed about a state it cannot save)
    private string Entry(PlanContext ctx, string name, int bar)
    {
        if (IsStateful(name)) return "S:" + BarState(ctx, name, bar);
        if (IsSumming(Block(name))) return "M";   // no memory: what bar m reads is all there is, nothing before it counts
        HashChain chain = shared.ChainKeys.GetOrAdd(name, static _ => new HashChain());
        if (bar < chain.Count) return "K:" + chain[bar];   // a finished bar is read without a lock
        // the chain of one block grows one bar at a time under its own gate, so two requests never both hash the same bar; the keys it reads are of blocks upstream of it
        shared.Probe?.Invoke("gate");
        ctx.Enter(chain.Gate);
        try
        {
            if (chain.Count == 0) chain.Append(Hash(Fingerprint(name) + "|start"));
            while (chain.Count <= bar)
            {
                int next = chain.Count;
                chain.Append(Hash(chain[next - 1] + "|" + LocalKey(ctx, name, next - 1)));
            }
        }
        finally
        {
            Monitor.Exit(chain.Gate);
        }

        return "K:" + chain[bar];
    }

    /// <summary>The hash of the block's state at the start of bar m: forward from the last known bar, a bar at a time, finding each transition or rendering it.</summary>
    public string BarState(string name, int bar) => BarState(new PlanContext(), name, bar);

    // the chain of the block is extended one bar per turn under the block's gate (a request that wants a bar another one is rendering waits and finds it); the transition of
    // the bar is claimed on the ledger before it is rendered, and what is written there is compared with what is already there (StateLedger.Record)
    private string BarState(PlanContext ctx, string name, int bar)
    {
        StateLedger store = ledger ?? throw new InvalidOperationException("no ledger");
        HashChain chain = shared.BarStates.GetOrAdd(name, static _ => new HashChain());
        if (!ctx.Walking) store.Playhead = bar;   // a caller waits for this bar, so it is where the playhead is (eviction keeps what is near it); the background walk does not move it
        long[]? at = null;   // the state at bar atBar while this call renders bars (not kept unless it is a checkpoint)
        int atBar = -1;
        while (bar >= chain.Count)
        {
            ctx.Check();   // between bars: a state pass for a place nobody waits for any more stops here, and the bars it made stay in the ledger
            shared.Probe?.Invoke("gate");
            ctx.Enter(chain.Gate);
            try
            {
                if (chain.Count == 0)
                {
                    // an earlier run wrote down the hash of the state at bar 0 (making an instrument's twin to ask it costs a SoundFont read); its payload is read when it is wanted
                    string? written = Disk?.TryTransition(DiskScope, Fingerprint(name), "init");
                    if (written is not null) shared.DiskSourced["init:" + name] = name;
                    else
                    {
                        long[] initial = InitialState(name);
                        written = StateLedger.HashOf(initial);
                        store.Retain(name, 0, written, initial);
                        if (Disk is { } disk)
                        {
                            disk.RecordTransition(DiskScope, Fingerprint(name), "init", written);
                            disk.StoreState(written, initial);
                            disk.Flush(DiskScope, Fingerprint(name));
                        }
                    }

                    chain.Append(written);
                }

                if (bar < chain.Count) break;   // the one that held the gate before us made it
                int j = chain.Count - 1;
                shared.Probe?.Invoke("step");
                // an instrument's sound depends on its place in the take (a noise voice, the age of a held voice) while its saved state is small (the low pass on the
                // sum can sit at the same value in many bars), so the same state and the same notes at another bar are another transition: the bar is in its name
                string transition = Fingerprint(name) + "|" + chain[j] + "|" + LocalKey(ctx, name, j) + (IsInstrument(name) ? "|bar" + j : string.Empty);
                string? next;
                if (store.Transitions.TryGetValue(transition, out next))
                {
                    store.CountReused();
                    at = null;
                }
                else if (DiskTransition(name, transition) is { } persisted)
                {
                    next = persisted;   // an earlier run (a Build, a walk) made this bar: nothing is rendered, and the state it names is checked when it is wanted
                    store.Record(transition, next);
                    store.CountReused();
                    shared.Stats.AddDiskTransition();
                    shared.DiskSourced[transition] = name;
                    at = null;
                }
                else
                {
                    shared.Probe?.Invoke("preclaim");
                    using IDisposable claim = store.Claim(transition, ctx.Check);
                    shared.Probe?.Invoke("claimed");
                    if (store.Transitions.TryGetValue(transition, out next))
                    {
                        store.CountReused();   // a block with the same transition made it while we waited for the claim
                        at = null;
                    }
                    else
                    {
                        long[] state = Advance(ctx, name, j, atBar == j && at is not null ? at : StatePayload(ctx, name, j));
                        next = StateLedger.HashOf(state);
                        store.Record(transition, next);
                        store.CountAdvanced();
                        shared.Stats.AdvancedBars.Add((name, j));
                        at = state;
                        atBar = j + 1;
                        if (store.Dense > 0 || store.Keeps(j + 1)) store.Retain(name, j + 1, next, state);
                        DiskRecord(name, transition, next, j + 1, state);
                    }
                }

                chain.Append(next);
                shared.Walk.Raise(name, chain.Count - 1);
            }
            finally
            {
                Monitor.Exit(chain.Gate);
            }
        }

        return chain[bar];
    }

    /// <summary>
    /// The saved state at the start of bar m (the hash <see cref="BarState(string,int)"/> names). A held payload is returned; one that was dropped is made again from the nearest
    /// earlier held one (bar 0 at the worst), a bar at a time under the block's gate (so two requests do not make the same stretch twice), and every state on the way must hash to
    /// what the ledger recorded: a state that differs is an error, never a guess.
    /// </summary>
    private long[] StatePayload(PlanContext ctx, string name, int bar)
    {
        StateLedger store = ledger ?? throw new InvalidOperationException("no ledger");
        HashChain chain = shared.BarStates[name];
        if (store.TryGetState(chain[bar], out long[]? held)) return held;
        ctx.Enter(chain.Gate);
        try
        {
            if (store.TryGetState(chain[bar], out held)) return held;   // made by the request that held the gate before us
            if (DiskState(store, name, bar, chain[bar]) is { } wanted) return wanted;
            (int Bar, string Hash, long[] State)? last = shared.LastMade.TryGetValue(name, out var made) && made.Bar <= bar && chain[made.Bar] == made.Hash ? made : null;
            if (last is { } same && same.Bar == bar) return same.State;
            int from = bar - 1;
            long[]? state = null;
            while (from >= 0)
            {
                if (last is { } kept && kept.Bar == from)
                {
                    state = kept.State;   // the state made last for this block: the ledger let it go, and it is the nearest
                    break;
                }

                if (store.TryGetState(chain[from], out state) || (state = DiskState(store, name, from, chain[from])) is not null) break;
                from--;
            }

            if (from < 0)
            {
                from = 0;
                state = InitialState(name);
                if (StateLedger.HashOf(state) != chain[0])
                {
                    if (Disk is null || !shared.DiskSourced.ContainsKey("init:" + name)) throw new CheckpointMismatchException($"{name}: the initial state is not the recorded one");
                    chain.Replace(0, StateLedger.HashOf(state));   // the hash that came from disk was not true: the state made here names itself
                    shared.DiskSourced.TryRemove("init:" + name, out _);
                    return RepairChain(ctx, name, bar, chain);
                }
            }

            store.CountRecomputed(bar - from);
            for (int k = from; k < bar; k++)
            {
                ctx.Check();
                state = Advance(ctx, name, k, state!);
                if (StateLedger.HashOf(state) != chain[k + 1])
                {
                    // a chain that was read from disk and does not hold is not trusted: the file goes, and the chain is made again from bar 0; a chain made here that does not hold
                    // is a twin that is not deterministic, which is still an error
                    if (Disk is null || !shared.DiskSourced.Values.Contains(name)) throw new CheckpointMismatchException($"{name}: the state at bar {k + 1} made again is not the recorded one");
                    return RepairChain(ctx, name, bar, chain);
                }

                if (store.Dense > 0 || store.Keeps(k + 1)) store.Retain(name, k + 1, chain[k + 1], state);
                if (store.Keeps(k + 1)) DiskKeep(name, chain[k + 1], state);
            }

            shared.LastMade[name] = (bar, chain[bar], state!);
            return state!;
        }
        finally
        {
            Monitor.Exit(chain.Gate);
        }
    }

    /// <summary>Gets the persistent store of checkpoints this planner reads from and writes to (null: none, everything stays in memory).</summary>
    internal CheckpointDisk? Disk { get; init; }

    /// <summary>Gets text that is added to the scope of the persistent store (a test seam: another scope finds nothing of what a run with the first one wrote).</summary>
    internal string DiskSalt { get; init; } = string.Empty;

    /// <summary>
    /// Gets or sets a test seam: a text that stands for the engine's assemblies in the scope, so a store survives a rebuild of the test binaries (never set outside a benchmark). It holds for
    /// the flow that sets it and the threads it starts, as <see cref="EngineBuild.Override"/> does: a value of the whole process gave every song that opened beside it another scope.
    /// </summary>
    internal static string? EngineStampOverride
    {
        get => ForcedStamp.Value;
        set => ForcedStamp.Value = value;
    }

    private static readonly AsyncLocal<string?> ForcedStamp = new();

    private static string EngineStamp => EngineStampOverride ?? EngineStampOfAssemblies;

    private static readonly string EngineStampOfAssemblies = string.Join(
        '|', typeof(BuildEngine).Module.ModuleVersionId, typeof(StreamingInstruments).Module.ModuleVersionId, typeof(CheckpointDisk).Module.ModuleVersionId);

    // what every state of this planner depends on besides the block: the engine that made it (the assemblies of the renderers and the twins), the rate and the song's clock
    // (a bar of frames, the tempo and the meter, which the effects' timing reads); the block itself is in the fingerprint and the transition
    internal string DiskScope => shared.DiskScope ??= Hash(string.Create(
        CultureInfo.InvariantCulture,
        $"pulse-state-{CheckpointDisk.FormatVersion}|{EngineStamp}|rate={Rate}|bar={Bar}|tempo={doc.Project?.Tempo}|meter={doc.Project?.MeterNumerator}/{doc.Project?.MeterDenominator}|{DiskSalt}"));

    private string? DiskTransition(string name, string transition)
    {
        return Disk?.TryTransition(DiskScope, Fingerprint(name), transition);
    }

    // a bar that was rendered here: the transition is kept for the next run, and at a checkpoint bar the state with it
    private void DiskRecord(string name, string transition, string next, int bar, long[] state)
    {
        if (Disk is not { } disk) return;
        string fingerprint = Fingerprint(name);
        disk.RecordTransition(DiskScope, fingerprint, transition, next);
        if (ledger!.Keeps(bar))
        {
            disk.StoreState(next, state);
            disk.Flush(DiskScope, fingerprint);
        }
    }

    private void DiskKeep(string name, string hash, long[] state)
    {
        Disk?.StoreState(hash, state);
    }

    // a state from the store: whole, and hashing to the name it was asked by (the ledger's chain), else it is not used and the caller goes on from an earlier bar
    private long[]? DiskState(StateLedger store, string name, int bar, string hash)
    {
        if (Disk is not { } disk || !disk.TryLoadState(hash, out long[] state)) return null;
        shared.Stats.AddDiskState();
        store.Retain(name, bar, hash, state);
        return state;
    }

    // under the block's gate: the transitions of this block that were read from disk are not true. The file is removed, the transitions taken out of the ledger, and every state from bar 0 to
    // the wanted bar is made again (a state names itself, so what is made here is the chain); what lies after it is dropped and found or made again when asked for
    private long[] RepairChain(PlanContext ctx, string name, int bar, HashChain chain)
    {
        StateLedger store = ledger!;
        shared.Stats.AddChainRepair();
        shared.LastMade.TryRemove(name, out _);
        Disk?.Forget(DiskScope, Fingerprint(name));
        foreach (KeyValuePair<string, string> sourced in shared.DiskSourced.Where(x => x.Value == name).ToList())
        {
            store.Transitions.TryRemove(sourced.Key, out _);
            shared.DiskSourced.TryRemove(sourced.Key, out _);
        }

        chain.Truncate(bar + 1);
        long[] state = InitialState(name);
        chain.Replace(0, StateLedger.HashOf(state));
        if (Disk is { } disk)
        {
            disk.RecordTransition(DiskScope, Fingerprint(name), "init", chain[0]);
            disk.StoreState(chain[0], state);
        }

        for (int k = 0; k < bar; k++)
        {
            ctx.Check();
            state = Advance(ctx, name, k, state);
            string next = StateLedger.HashOf(state);
            string transition = Fingerprint(name) + "|" + chain[k] + "|" + LocalKey(ctx, name, k) + (IsInstrument(name) ? "|bar" + k : string.Empty);
            chain.Replace(k + 1, next);
            store.Transitions[transition] = next;
            if (store.Dense > 0 || store.Keeps(k + 1)) store.Retain(name, k + 1, next, state);
            DiskRecord(name, transition, next, k + 1, state);
        }

        return state;
    }

    private long[] InitialState(string name)
    {
        BlockNode block = Block(name);
        if (IsInstrument(name))
        {
            ISeekableInstrument live = (ISeekableInstrument)Make(block);
            live.SkipTo(0);
            return live.SaveState();
        }

        return ((IStatefulEffect)Twin(block)!).SaveState();
    }

    // one bar rendered from a known state to the state after it (the same steps as the checkpoint passes of phase 3)
    // writes down a transition that a render made on its way: the state at the end of the bar that starts at a (the ledger refuses one that differs from what it holds)
    private void Learn(PlanContext ctx, string name, long a, long[]? entry, long[] state)
    {
        if (!LearnStates || ledger is not { } store || a % Bar != 0 || !shared.BarStates.TryGetValue(name, out HashChain? chain)) return;
        int j = (int)(a / Bar);
        if (j >= chain.Count || (entry is not null && StateLedger.HashOf(entry) != chain[j])) return;
        string transition = Fingerprint(name) + "|" + chain[j] + "|" + LocalKey(ctx, name, j) + (IsInstrument(name) ? "|bar" + j : string.Empty);
        string next = StateLedger.HashOf(state);
        // one that is already written (an earlier run, a file) is left to the state pass, which checks it and repairs a wrong one
        if (!store.Transitions.TryAdd(transition, next)) return;
        if (store.Dense > 0 || store.Keeps(j + 1)) store.Retain(name, j + 1, next, state);
        DiskRecord(name, transition, next, j + 1, state);
        store.CountLearned();
    }

    private long[] Advance(PlanContext ctx, string name, int bar, long[] from)
    {
        BlockNode block = Block(name);
        if (IsStateFree(name)) return [];   // nothing is carried from this bar to the next: no bar is played to find that out
        long at0 = (long)bar * Bar;
        int[] buffer = new int[2 * 512];
        long t0 = Stopwatch.GetTimestamp();
        if (IsInstrument(name))
        {
            ISeekableInstrument live = (ISeekableInstrument)Make(block);
            if (!live.SkipTo(at0)) live.RestoreState(from);
            for (long at = at0; at < at0 + Bar; at += 512)
            {
                ctx.Check();
                live.Render(buffer, (int)Math.Min(512, at0 + Bar - at), 2);
            }

            AddInstrumentCost(ctx, Bar, Stopwatch.GetElapsedTime(t0));
            return live.SaveState();
        }

        // a keyed effect (a sidechain compressor) is advanced with its key, as Range and MakeEffectCheckpoints run it: the state after a bar depends on the key too
        FromLine? keyFrom = KeyOf(block);
        IStatefulEffect twin = (IStatefulEffect)Twin(block, keyFrom is not null)!;
        if (keyFrom is not null) ((IKeyedStreamingEffect)twin).KeyFrames = Length(keyFrom.Block);   // Build: the key is 0 after its own end
        twin.RestoreState(from);
        long shift = Shift(block);
        if (UsesFloat(ctx, block, keyFrom is not null)) return AdvanceFloat(ctx, block, twin, keyFrom, at0);   // the state Build's float effect has, not that of rounded steps
        short[][] heard = CutAtEnd(block, Range(ctx, Input(block).Block, at0 - shift, at0 + Bar - shift), at0);
        // the master of a float song reads the float take of its input, here as when its frames are made (ComputeCore)
        float[][]? feed = FloatMixes?.GetValueOrDefault(Input(block).Block);
        if (feed is not null && twin is IFloatStreamingEffect master && master.TakesFloat(true)) return AdvanceFloat(ctx, block, twin, keyFrom, at0);
        int[]? keyBuffer = KeyFrames(ctx, keyFrom, at0 - shift, at0 + Bar - shift, Bar, Length(name));
        t0 = Stopwatch.GetTimestamp();
        int[] chunk = new int[2 * 377];
        for (int at = 0; at < Bar; at += 377)
        {
            ctx.Check();   // a bar nobody waits for is dropped here too (before the state is saved, so nothing partial is recorded)
            int n = Math.Min(377, Bar - at);
            for (int f = 0; f < n; f++)
            {
                chunk[2 * f] = heard[0][at + f];
                chunk[(2 * f) + 1] = heard[1][at + f];
            }

            if (keyBuffer is null) ((IStreamingEffect)twin).Process(chunk.AsSpan(0, 2 * n), n, at0 + at);
            else ((IKeyedStreamingEffect)twin).Process(chunk.AsSpan(0, 2 * n), keyBuffer.AsSpan(2 * at, 2 * n), n, at0 + at);
        }

        AddEffectCost(ctx, Bar, Stopwatch.GetElapsedTime(t0));
        return twin.SaveState();
    }

    /// <summary>Gets how many provided states one identity keeps (the one just provided and the nearest others).</summary>
    internal const int MaxProvided = 4;

    /// <summary>Puts the state at the bar line at or before a into the checkpoints this front restores from (the ledger knows it; nothing else is trusted).</summary>
    public void Provide(string name, long a) => Provide(new PlanContext(), name, a);

    private void Provide(PlanContext ctx, string name, long a)
    {
        if (!IsStateful(name)) return;
        int bar = (int)(a / Bar);
        long frame = (long)bar * Bar;
        BarState(ctx, name, bar);
        string identity = IsInstrument(name) ? Identity(Block(name)) : ChainIdentity(name);
        // the state is fetched inside the checkpoints' lock only when it is not held yet; the ledger bounds the payloads, the list keeps the few nearest to this bar
        if (checkpoints!.Has(identity, frame)) return;
        checkpoints.Add(identity, frame, StatePayload(ctx, name, bar), MaxProvided);
    }

    /// <summary>Gets or sets the size in bars of a coarse segment (a power of two; 0: no per-bar mode, the dyadic cover of the store is used).</summary>
    public int CoarseBars { get; set; }

    /// <summary>Gets or sets whether stable one-bar segments are joined into coarse ones (<see cref="SegmentStore.Coarsen"/>); false keeps one segment per bar.</summary>
    public bool Coarsen { get; set; }

    /// <summary>Gets or sets how often a bar must have been read before it is joined.</summary>
    public long CoarseMinHits { get; set; } = 1;

    // the per-bar mode: a held coarse segment serves its whole group; every other bar is its own segment; a group whose bars are all stable becomes one segment
    private short[][] CachedBars(PlanContext ctx, string name, long a, long b, SegmentRange span, short[][] y)
    {
        SegmentStore store = StoreOf(ctx);
        long first = span.Start / Bar, last = span.End / Bar;
        void Copy(short[][] made, long start, long end)
        {
            long lo = Math.Max(start, a), hi = Math.Min(end, b);
            for (int c = 0; c < 2; c++)
            {
                if (lo < hi) Array.Copy(made[c], lo - start, y[c], lo - a, hi - lo);
            }
        }

        for (long bar = first; bar < last; bar++)
        {
            long g = CoarseBars;
            if (Coarsen)
            {
                // the coarse segment of the group this bar belongs to serves the whole group when the request holds it, else just this bar (a slice)
                long gs = bar / g * g * Bar, ge = gs + (g * Bar);
                bool whole = bar % g == 0 && bar + g <= last;
                if (ge <= Length(name) && store.TryGet(SegKey(ctx, name, gs, ge), whole ? gs : bar * Bar, whole ? ge : (bar + 1) * Bar, out short[][] coarse))
                {
                    Copy(coarse, whole ? gs : bar * Bar, whole ? ge : (bar + 1) * Bar);
                    if (whole) bar += g - 1;
                    continue;
                }
            }

            SegmentRange seg = new(bar * Bar, (bar + 1) * Bar);
            Copy(store.GetOrMake(SegKey(ctx, name, seg.Start, seg.End), seg.Start, seg.End, () =>
            {
                Provide(ctx, name, seg.Start);
                return MakeSegment(ctx, name, seg);
            }, ctx.Obsolete, ctx.Token), seg.Start, seg.End);
            long done = bar + 1 - g;
            if (Coarsen && (bar + 1) % g == 0 && done >= first)
            {
                long gs = done * Bar, ge = (bar + 1) * Bar;
                string[] keys = [.. Enumerable.Range(0, (int)g).Select(i => SegKey(ctx, name, gs + (i * Bar), gs + ((i + 1) * Bar)))];
                if (store.Coarsen(SegKey(ctx, name, gs, ge), gs, ge, keys, CoarseMinHits)) shared.Stats.AddCoarsenedGroup();
            }
        }

        return y;
    }

    /// <summary>Gets the coarse segments this planner asked the store to make.</summary>
    public int CoarsenedGroups => shared.Stats.CoarsenedGroups;

    // the cached path of step 2: every bar is its own segment with its own local key; a bar whose key is held is not made, whatever happened elsewhere in the block
    private short[][] CachedLocal(PlanContext ctx, string name, long a, long b)
    {
        SegmentStore store = StoreOf(ctx);
        SegmentRange span = store.Aligned(a, b);
        if (span.End > Length(name)) return Compute(ctx, name, a, b);
        short[][] y = [new short[b - a], new short[b - a]];
        if (CoarseBars > 0) return CachedBars(ctx, name, a, b, span, y);
        foreach (SegmentRange seg in store.Cover(span.Start, span.End))
        {
            string key = SegKey(ctx, name, seg.Start, seg.End);
            short[][] made = store.GetOrMake(key, seg.Start, seg.End, () =>
            {
                Provide(ctx, name, seg.Start);
                return MakeSegment(ctx, name, seg);
            }, ctx.Obsolete, ctx.Token);
            long lo = Math.Max(seg.Start, a), hi = Math.Min(seg.End, b);
            for (int c = 0; c < 2; c++)
            {
                if (lo < hi) Array.Copy(made[c], lo - seg.Start, y[c], lo - a, hi - lo);
            }
        }

        return y;
    }
}
