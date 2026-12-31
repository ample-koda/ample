using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Serendipity.Playback;

/// <summary>
/// The plan of a live chain (J2, the native twin of web/lib/live-chain-model.mjs, plan/native-studio-fuse.md 3.5): from a chosen block up its sound input, the blocks that
/// run live now (a streaming twin for their parameters), down to the first block that plays from its take (the source). Pure: no audio, tested without a window.
/// </summary>
/// <param name="Target">The block that is listened to.</param>
/// <param name="Source">The block whose take feeds the chain.</param>
/// <param name="Live">The blocks that run live, from the source towards the target.</param>
/// <param name="Why">Why the chain stops at the source (for the status line), or empty.</param>
/// <param name="Keys">The plan of the key (sidechain) of each live block that has one: its own take and live blocks (W52).</param>
/// <param name="Inputs">When the source is a mixer, bus or send that runs live (W60, W61): the plan of each input, by the engine's input name (in1 to in16).</param>
/// <param name="SourceOutput">The output of the source the chain reads (a send's send or through).</param>
/// <param name="NotesFrom">When the source is an instrument that plays live (W18): the block and output its notes come from.</param>
/// <param name="PlaysOwn">When the source is an instrument that plays live from its own text, without notes (W20: drums).</param>
/// <param name="KeyFrom">When the source is a synth 2.0 that plays live with a sound on its key input (the follow source): the block and output of that sound.</param>
/// <param name="Approximate">The live blocks whose twin is an approximation (W11): they are heard close to the build, not equal to it.</param>
/// <param name="Stepped">
/// The live blocks the budget stepped down to a cheaper strategy (W4, <see cref="FuseBudget"/>), with the value their twin is made with instead of the
/// written one (a limiter's look-ahead); each is also in <paramref name="Approximate"/>.
/// </param>
/// <param name="Reads">
/// The output of each live block that the block above it reads (Z87, like <paramref name="SourceOutput"/> for the source): a splitter's left or right is one
/// channel of its input; a live block that is the target is heard at its main sound and is not in it.
/// </param>
public sealed record FusePlan(
    string Target, string Source, IReadOnlyList<string> Live, string Why, IReadOnlyDictionary<string, FusePlan>? Keys = null, IReadOnlyDictionary<string, FusePlan>? Inputs = null,
    string? SourceOutput = null, (string Block, string Output)? NotesFrom = null, bool PlaysOwn = false, IReadOnlyList<string>? Approximate = null,
    IReadOnlyDictionary<string, (string Name, string Value)>? Stepped = null, IReadOnlyDictionary<string, string>? Reads = null,
    (string Block, string Output)? KeyFrom = null)
{
    /// <summary>
    /// Gets the bar this chain is placed at in the song when it is an input of a live mixer or bus (the build's rule, BuildEngine.PlacedAt): its sound,
    /// made on its own time from frame 0, is heard from that bar on; 0 or 1 when it plays as it is.
    /// </summary>
    public int PlacedBar { get; init; }

    /// <summary>
    /// This chain at a bar of the song. The keys of its blocks run at the same frames, so they lie there too: a key that did not went on from the start of the song, and was right only when
    /// the bars before the chain were a whole number of its laps.
    /// </summary>
    /// <param name="bar">The bar, or 0 for a chain that is not placed.</param>
    /// <param name="within">The send that the bar is counted in, or null for the song.</param>
    /// <returns>The plan.</returns>
    public FusePlan At(int bar, string? within = null) => this with
    {
        PlacedBar = bar,
        PlacedIn = within,
        Keys = bar < 1 ? Keys : Keys?.ToDictionary(k => k.Key, k => k.Value.PlacedBar > 0 ? k.Value : k.Value.At(bar, within), StringComparer.Ordinal),
    };

    /// <summary>
    /// Gets the send that <see cref="PlacedBar"/> is counted in, when the sum is a send: the sound lies on the time of that send, which begins with the earliest of its sounds
    /// (<see cref="InputPlaces"/>; up to ample 3 at bar 1, with every sound there), and goes round with it. Null: on the time of the song.
    /// </summary>
    public string? PlacedIn { get; init; }

    /// <summary>
    /// Gets the bars of the source that the chain reads, when its lowest block is an effect placed at another bar than its sound or one with at/for after a mixer
    /// (BuildEngine.InputCut): the source is then its own chain, the only one of <see cref="Inputs"/> (<see cref="CutPort"/>), read through a <see cref="CutSource"/>.
    /// </summary>
    public (int InputStart, int First, int Bars)? Cut { get; init; }

    /// <summary>The name of the one input of a chain that reads some bars of its source (<see cref="Cut"/>).</summary>
    public const string CutPort = "cut";

    /// <summary>Gets whether the source is a sum (a mixer, a bus, a send or a join) that runs live.</summary>
    public bool LiveSum => Inputs is { Count: > 0 } && Cut is null && Timed is null;

    /// <summary>
    /// Gets the type of the source when it is a block that plays its input in another order (a reverse, a rewind, a chop, a trim, a cut that loops) and runs live: the sound it
    /// reads is a chain of its own in <see cref="Inputs"/>, read through a <see cref="TimeSource"/>.
    /// </summary>
    public string? Timed { get; init; }

    /// <summary>Gets the sections of the live 2.0 effects of this chain (their twins read them), by block name.</summary>
    public IReadOnlyDictionary<string, EffectSections>? Sections { get; init; }

    /// <summary>The sections of a live block, or null.</summary>
    /// <param name="block">The block.</param>
    /// <returns>Its sections and template sections, or null.</returns>
    public EffectSections? SectionsOf(string block) => Sections?.GetValueOrDefault(block);

    /// <summary>
    /// Gets the song an import-amplet source plays live (plan/amplet-render-block/pulse-live.md): its own plan to the output the block plays, made from the
    /// song's own text; null when the source plays its take.
    /// </summary>
    public ImportedPlan? Imported { get; init; }

    /// <summary>The sections of a block and of its template, or null when it has none.</summary>
    /// <param name="spec">The templates.</param>
    /// <param name="node">The block.</param>
    /// <returns>The sections, or null.</returns>
    public static EffectSections? SectionsOf(SpecData spec, BlockNode node) =>
        node.Sections.Count > 0 && spec.Templates.TryGetValue(node.Type, out TemplateSpec? t) ? new EffectSections(node.Sections, t.Sections) : null;

    /// <summary>
    /// Gets or sets whether Pulse plays a convolution with a long impulse response live, cut in pieces (an approximation), instead of from a take that is silent
    /// until it is built. A Pulse start sets it from <c>pulse.reverb</c> (<c>direct</c> by default, or <c>delayed</c>: on a big song the first sound comes 2 to 3 s later with it,
    /// and the reverb is there).
    /// </summary>
    public static bool LongConvolution { get; set; }

    /// <summary>The plan of a chain to a target block.</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="target">The block.</param>
    /// <param name="draft">A value that is being dragged (block, parameter, value), read instead of the text (Z6), or null.</param>
    /// <param name="policy">Which blocks may run as an approximation (W11); null allows them all.</param>
    /// <returns>The plan; null when the block is not in the song.</returns>
    /// <param name="rate">The device rate the twins are checked at (Z42).</param>
    public static FusePlan? For(
        AmpleDocument doc, SpecData spec, string target, (string Block, string Name, string Value)? draft = null, int rate = 48000, FusePolicy? policy = null) =>
        For(doc, spec, target, null, draft, rate, policy);

    // read: the output of the target that is read (a splitter's left), or null for its main sound
    private static FusePlan? For(
        AmpleDocument doc, SpecData spec, string target, string? read, (string Block, string Name, string Value)? draft, int rate, FusePolicy? policy)
    {
        policy ??= FusePolicy.Default;
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);
        if (doc.Blocks.FirstOrDefault(b => b.Name == target && !b.Skipped) is null) return null;
        List<string> live = [];
        List<string> approximate = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        string at = target;
        string why = string.Empty;
        StreamTiming timing = TimingOf(doc, rate);
        Dictionary<string, FusePlan> keys = new(StringComparer.Ordinal);
        Dictionary<string, FusePlan>? inputs = null;
        string? via = read;   // the output of the block below that the chain reads
        (int InputStart, int First, int Bars)? cut = null;
        Dictionary<string, string> reads = new(StringComparer.Ordinal);   // Z87: the same for every live block
        Dictionary<string, EffectSections> sections = new(StringComparer.Ordinal);   // the 2.0 effects: their twins read the sections
        (string Block, string Output)? notesFrom = null;
        (string Block, string Output)? keyFrom = null;
        bool playsOwn = false;
        ImportedPlan? imported = null;
        string? timed = null;
        while (seen.Add(at) && doc.Blocks.FirstOrDefault(b => b.Name == at && !b.Skipped) is { } node)
        {
            if (policy.Takes is { } takes && takes.Contains(at))
            {
                // the PC was too slow for this block live and the person chose its take for that (owner, 2026-12-17)
                if (at == target) why = $"The PC was too slow for {target} live: it plays its take.";
                break;
            }

            if (policy.Hot is { } hot && !FusePolicy.HotUnder(doc, at, hot))
            {
                // W63: nothing under this block changed while Fuse plays the song: it plays from its take (Build's sound), so only the changed path costs CPU
                if (at == target) why = $"Nothing under {target} has changed: it plays from its take (Fuse runs live only the path to what you change).";
                break;
            }

            IReadOnlyList<ControlLines.Line> steering = ControlLines.Of(node, spec);
            if (timing.Song is not null && steering.Count > 0)
            {
                why = $"The tempo or the meter of this song changes later, and {at} reads a control: it plays from its take, which follows the change.";
                break;
            }

            if (timing.Song is not null && !Ample.Audio.Engine.RenderClock.PlaysLive(node))
            {
                why = $"The tempo or the meter of this song changes later, and {at} counts in bars or beats: it plays from its take, which follows the change.";
                break;
            }

            if (node.Type == "import-amplet")
            {
                // P8: the imported song plays live through its own plan (Pulse gives the resolver); else, or when it cannot, the take of the whole song plays
                imported = ImportedOf(doc, spec, node, rate, policy, out why);
                break;
            }

            // a value that a control steers (cutoff 110 Hz + 1100 * env.level, or from env.level -> cutoff): the build works the control out over the block's span (ControlBinding.Resolve),
            // and so does the host from the controls' takes (FuseChainHost.ControlsOfAsync); the twin follows the points as an automation. A twin that read the
            // text's first number stood shut at 110 Hz in Pulse (Transcendence, 2026-12-16). A sum follows them per sample (MixMotion); a block whose twin
            // does not read them plays from its take
            if (steering.Count > 0 && !ControlsLive(node))
            {
                why = $"{at} reads the control {string.Join(", ", steering.Select(r => r.Block).Distinct())}: it plays from its take.";
                break;
            }

            if (policy.Lacks(node, steering.Count > 0, values: Reader(node, spec, draft, AmpleVersions.Of(doc))) is { } lacks)
            {
                why = $"{at} {lacks}: it plays from its take.";
                break;
            }

            if (StreamingInstruments.PlaysInRealTime(node.Type))
            {
                // an instrument plays live from its notes when they come from one block and it is not placed in the song; else its take plays
                // (W18); drums and the sources play live from their own text (W20, W23); a sample set plays through the sample-set player (W21)
                // a SoundFont player (W19), an import-audio (W23) is live through its main sound only: its sends, body or loop region play from its take
                // out2 to out5 of a plugin instrument: a reader of the running plugin plays it when the plugin has that bus (mirrors the effect: the twin decides
                // when the plugin has not run yet), else the take plays with the reason; PlaysOutput stays false for them (the planner and Pulse keep the take)
                if (via is { } auxOut && node.Type == "plugin-instrument" && StreamingInstruments.IsAuxOutput(auxOut)
                    && policy.ProjectRoot is { Length: > 0 } root)
                {
                    if (Ample.Plugins.Standard.PluginInstrumentLiveRules.AuxRefusal(root, node.Name, auxOut) is { } noBus)
                    {
                        why = noBus;
                        break;
                    }
                }
                else if (via is { } output && !StreamingInstruments.PlaysOutput(node.Type, output))
                {
                    why = StreamingInstruments.SoundFonts.Contains(node.Type)
                        ? $"{at} gives its {output} from its take (W19: the SoundFont twin plays its audio)."
                        : $"{at} gives its {output} from its take (its live twin plays its main sound).";
                    break;
                }

                // the notes come in on notes; a midi-render also plays a MIDI sequence (its input sequence)
                bool NotesIn(FromLine f) => f.Input == "notes" || (node.Type == "midi-render" && f.Input == "sequence");
                FromLine[] notes = [.. node.Froms.Where(f => !f.Disabled && NotesIn(f))];
                // a synth 2.0 also reads its key (the follow source): its twin gets the key's take, as the build reads it when it is not placed or shifted
                bool KeyIn(FromLine f) => node.Type == "synth" && node.Sections.Count > 0 && f.Input == "key";
                FromLine[] keyed = [.. node.Froms.Where(f => !f.Disabled && KeyIn(f))];
                // notes that cut a sampler come in as its own notes do; the host makes them, or lets the take play (ChokeNotesAsync)
                bool CutIn(FromLine f) => node.Type == "sampler" && f.Input == "choke";
                // its take and its twin are made on its own time, from its first part to the end of its last, and the mixer above places them (PlacedInput). The notes come
                // in on theirs, wherever their clip lies, and the twin sounds in the bars of the parts, as the build does (RenderClock.PlayedBars)
                bool SteersIt(FromLine f) => steering.Any(s => s.Parameter == f.Input);   // a control that is connected
                bool alone = !node.Froms.Any(f => !f.Disabled && !NotesIn(f) && !KeyIn(f) && !CutIn(f) && !SteersIt(f));
                FromLine? movedKey = keyed.FirstOrDefault(f => Ample.Engine.Engine.BuildEngine.PlacedAt(doc, spec, node, f) > 0
                    || Ample.Engine.Engine.BuildEngine.InputShift(doc, spec, node, f) != 0);
                if (notes.Length == 1 && alone && keyed.Length <= 1 && movedKey is null)
                {
                    notesFrom = (notes[0].Block, notes[0].Output);
                    if (keyed.Length == 1) keyFrom = (keyed[0].Block, keyed[0].Output);
                }
                else if (notes.Length == 1 && alone)
                {
                    why = movedKey is { } k
                        ? $"{node.Name} reads its key from {k.Block} at another bar: it plays from its take."
                        : $"{node.Name} gets its key from more than one block: it plays from its take.";
                }
                else if (notes.Length == 0 && alone && StreamingInstruments.OwnText.Contains(node.Type)) playsOwn = true;
                else why = InstrumentWhy(node, notes.Length, f => NotesIn(f) || CutIn(f) || SteersIt(f));   // Z51: the take plays, and the board and the log say why
                break;
            }

            // a block placed at another bar than its sound, or an effect with at/for after a mixer (EffectWindow, from ample 3), reads its own bars of that sound in the
            // build (BuildEngine.InputCut): the sound is then a chain of its own, and this block reads those bars of it (CutSource). A sum has no such form, and what is
            // measured first would be measured on bars it does not read
            // a send without a placement: its sounds are placed live, as in a mixer (MixInputs), by a host that can
            bool places = node.Type == "send" && policy.Gives.HasFlag(HostGives.PlacedSends) && InputPlaces.Places(node, AmpleVersions.Of(doc));
            bool cuts = !places && node.Froms.Any(f => !f.Disabled && (Ample.Engine.Engine.BuildEngine.InputCut(doc, spec, node, f) is not null
                || (node.Type == "vocoder" && Ample.Engine.Engine.BuildEngine.SoundLap(doc, node, f) is not null)));
            if (cuts && (node.Type is "send" or "join" || (StreamingEffects.Measured(node.Type) && node.Type != "convolution")))
            {
                why = node.Type is "send" or "join" ? $"{at} is placed at another bar than the sound it reads: it plays from its take."
                    : $"{at} plays only its own bars of the sound it reads and measures them first: it plays from its take.";
                break;
            }

            // the older way lays a sound on another bar than its own. In a song with later tempos its bars are not as long there: the build cuts it off, or it ends early
            if (node.Type is "send" or "crossfade" or "vocoder" && node.Parts.Count == 0 && !InputPlaces.Places(node, AmpleVersions.Of(doc)) && TimingOf(doc, rate).Song is not null
                && node.Froms.Any(f => !f.Disabled && SoundInput(spec, node, f.Input) && doc.Blocks.FirstOrDefault(b => b.Name == f.Block) is { } laid
                    && Ample.Engine.Engine.BuildEngine.TakeStartBar(doc, laid) != Ample.Engine.Engine.BuildEngine.TakeStartBar(doc, node)))
            {
                why = $"{at} lays a sound on another bar than its own (input-place) in a song with later tempos or meters: it plays from its take.";
                break;
            }

            if (node.Sections.Count > 0 && StreamingEffects.SectionReason(node.Type) is { } noTwin)
            {
                why = $"Plays from its take: {noTwin}.";
                break;
            }

            EffectSections? sectioned = SectionsOf(spec, node);
            if (sectioned is not null) sections[at] = sectioned;

            if (node.Type is "mixer" or "bus" or "send" or "join")
            {
                inputs = MixInputs(doc, spec, node, node.Type switch { "send" => 4, "join" => 8, _ => MixChannels.Top(node) }, draft, rate, policy, out why);
                break;   // a sum is the bottom of this chain: live, or its take
            }

            // a block that plays its input in another order: the bottom of this chain, with the chain of its sound under it
            if (FusePlanTime.Plays(node, Reader(node, spec, draft, AmpleVersions.Of(doc)), via, From(timing, node, doc, spec)))
            {
                inputs = TimedInputs(doc, spec, node, draft, rate, policy, out why);
                if (inputs is not null) timed = node.Type;
                break;
            }

            // W5: a second sound input (a compressor's key, a vocoder's voice, a crossfade's b) runs beside the chain at the same take frames
            string? second = StreamingEffects.SecondInput(node.Type);
            FromLine[] key = [.. node.Froms.Where(f => !f.Disabled && f.Input == second && SoundInput(spec, node.Type, f.Input))];
            Func<string, string> reader = Reader(node, spec, draft, AmpleVersions.Of(doc));
            // a parameter that reads a control is the twin's automation `ctl:name`; asked here with stand-in points (whether a twin exists, not its values)
            if (steering.Count > 0) reader = ControlReader(steering, reader);
            using IDisposable controlled = Ample.Audio.Engine.ControlBinding.Use(StandInPoints(steering));
            // a plugin's extra output bus (out2 to out5) is read from a ring the one running plugin fills (a reader twin never runs the plugin); the twin is made
            // below with output: via, and a plugin that lacks the bus gives none, so the link plays its take with the reason from WhyNot
            // what the host measures or reads first: a normalize's one gain (W30), a denoise's noise floor (Z63), a vocoder's scales (W29), the impulse
            // response of a convolution (W28)
            bool analysed = StreamingEffects.Measured(node.Type);
            if (analysed && StreamingEffects.MeasuredReason(node.Type, reader, key.Length == 1, timing.SongRate, partitioned: LongConvolution && policy.Pulse && policy.Allows(at)) is { } unmeasured)
            {
                why = $"{at} {unmeasured}";
                break;
            }

            if (node.Type == "region-merge" && node.Froms.Any(f => !f.Disabled && f.Input == "region"))
            {
                why = $"{at} {StreamingEffects.TakeReason(node.Type, reader)}";   // W24: a region is not a live sound
                break;
            }

            IStreamingEffect? probe = analysed ? null
                : StreamingEffects.Create(node.Type, reader, rate, 2, timing: From(timing, node, doc, spec), keyed: key.Length == 1, output: via, sections: sectioned, host: policy.HostFor(node));
            (probe as IDisposable)?.Dispose();   // made only to ask whether a twin exists: one with a thread of its own (a plugin effect) must not outlive the question
            if (!analysed && probe is null)
            {
                // W11: an approximate twin where an exact one is too costly, when the policy allows it for this block
                IStreamingEffect? near = StreamingEffects.Create(
                    node.Type, reader, rate, 2, timing: From(timing, node, doc, spec), keyed: key.Length == 1, approximate: true, output: via, sections: sectioned);
                near ??= policy.Pulse ? StreamingEffects.PulseApproximation(node.Type, reader, rate, 2, From(timing, node, doc, spec)) : null;   // Pulse: a windowed real-time algorithm
                if (near is null || !policy.Allows(at))
                {
                    string? sectionedWhy = StreamingEffects.SectionedReason(node.Type, reader, rate, 2, sectioned, From(timing, node, doc, spec));
                    why = sectionedWhy is not null ? $"{at} {sectionedWhy}"
                        : FusePlanTime.WhyNot(node) ?? WhyNot(node, AmpleVersions.Of(doc), reader, near is not null, via, policy.ProjectRoot);
                    break;
                }

                approximate.Add(at);
            }

            FromLine[] sound = [.. node.Froms.Where(f => !f.Disabled && SoundInput(spec, node.Type, f.Input) && !key.Contains(f))];
            if (key.Length == 1)
            {
                // the sidechain: the key has its own plan (its take and its live blocks) that runs beside the main chain at the same take frames
                (int InputStart, int First, int Bars)? keyCut = Ample.Engine.Engine.BuildEngine.InputCut(doc, spec, node, key[0])
                    ?? Ample.Engine.Engine.BuildEngine.SoundLap(doc, node, key[0]);
                // not a vocoder: with a late sound of another length it plays its take (above)
                if (keyCut is null && node.Type != "vocoder" && InputPlaces.IsKey(node, key[0]) && Ample.Engine.Engine.BuildEngine.KeyPlacedAt(doc, node, key[0]) == 0
                    && doc.Blocks.FirstOrDefault(b => b.Name == key[0].Block) is { } listened)
                {
                    if (timing.Song is not null
                        && Ample.Engine.Engine.BuildEngine.TakeStartBar(doc, listened) != Ample.Engine.Engine.BuildEngine.TakeStartBar(doc, node))
                    {
                        why = $"{at} hears its key on another bar than its own (input-place) in a song with later tempos or meters: it plays from its take.";
                        break;
                    }

                    keyCut = Ample.Engine.Engine.BuildEngine.KeyLap(doc, node, listened);
                }

                if ((keyCut is null ? For(doc, spec, key[0].Block, draft, rate, policy) : For(doc, spec, key[0].Block, key[0].Output, draft, rate, policy)) is not { } keyPlan)
                {
                    why = $"the key of {at} is not in the song: {at} plays from its take.";
                    break;
                }

                // the output that the key line names (drums.kick -> key): a source has no block above it to say so, as with the inputs of a mixer
                keys[at] = keyCut is not null ? OfCut(key[0].Block, keyPlan, keyCut.Value)
                    : keyPlan.Live.Count == 0 ? keyPlan with { SourceOutput = key[0].Output } : keyPlan;
                // behind a mixer or a bus this block is on the time of the song, and so is its key: at its bar, as an input of a mixer
                if (Ample.Engine.Engine.BuildEngine.KeyPlacedAt(doc, node, key[0]) is var bar and > 0) keys[at] = keys[at].At(bar);
                // up to ample 3, and with the older word, it lies at bar 1 there: heard once in the song, and silent after its end
                else if (keyCut is null && InputPlaces.IsKey(node, key[0]) && EffectWindow.IsArranged(node, doc.Blocks, [])
                    && doc.Blocks.FirstOrDefault(b => b.Name == key[0].Block) is { } once && !EffectWindow.IsArranged(once, doc.Blocks, []))
                {
                    keys[at] = keys[at].At(1);
                }
            }

            if (sound.Length != 1)
            {
                why = sound.Length == 0 && key.Length == 1 && node.Type == "crossfade" ? $"{at} {StreamingEffects.TakeReason(node.Type, reader)}"
                    : sound.Length == 0 ? $"{at} has no sound coming in: its take plays." : $"{at} has more than one sound input: it plays from its take.";
                break;
            }

            if ((Ample.Engine.Engine.BuildEngine.InputCut(doc, spec, node, sound[0]) ?? Ample.Engine.Engine.BuildEngine.SoundLap(doc, node, sound[0])) is { } own)
            {
                // the bottom of this chain: its own bars of the sound, which is a chain of its own
                if (For(doc, spec, sound[0].Block, sound[0].Output, draft, rate, policy) is not { } under)
                {
                    why = $"the sound of {at} is not in the song: {at} plays from its take.";
                    break;
                }

                (cut, inputs) = (own, new Dictionary<string, FusePlan>(StringComparer.Ordinal) { [CutPort] = under });
            }

            live.Add(at);   // it runs live, fed by the block before it
            if (via is { } heard) reads[at] = heard;
            via = sound[0].Output;
            at = sound[0].Block;
            if (cut is not null) break;
        }

        live.Reverse();
        string source = at;
        return new FusePlan(
            target, source, live, why, keys.Where(k => live.Contains(k.Key)).ToDictionary(k => k.Key, k => k.Value, StringComparer.Ordinal), inputs, via, notesFrom, playsOwn,
            [.. approximate.Where(live.Contains)], Reads: reads.Count > 0 ? reads : null, KeyFrom: keyFrom)
        {
            Sections = sections.Where(s => live.Contains(s.Key)).ToDictionary(s => s.Key, s => s.Value, StringComparer.Ordinal) is { Count: > 0 } kept ? kept : null,
            Imported = imported,
            Cut = cut,
            Timed = timed,
        };
    }

    // the sounds a block reads that plays them in another order, each as a chain on its own time; null with the reason when its take plays
    private static Dictionary<string, FusePlan>? TimedInputs(
        AmpleDocument doc, SpecData spec, BlockNode node, (string Block, string Name, string Value)? draft, int rate, FusePolicy policy, out string why)
    {
        why = string.Empty;
        Dictionary<string, FusePlan> plans = new(StringComparer.Ordinal);
        foreach (FromLine f in node.Froms.Where(f => !f.Disabled))
        {
            (int InputStart, int First, int Bars)? own = Ample.Engine.Engine.BuildEngine.InputCut(doc, spec, node, f);
            if (own is not null && Ample.Audio.Streaming.TimeMap.NeedsTake(node.Type, Reader(node, spec, draft, AmpleVersions.Of(doc))))
            {
                why = $"{node.Name} plays only its own bars of the sound it reads and measures them first: it plays from its take.";
                return null;
            }

            if (For(doc, spec, f.Block, f.Output, draft, rate, policy) is not { } under)
            {
                why = $"the sound of {node.Name} is not in the song: {node.Name} plays from its take.";
                return null;
            }

            plans[f.Input] = own is not null ? OfCut(f.Block, under, own.Value) : under;
        }

        return plans;
    }

    // the plan of a sound of which only some bars are read, without a block of its own above it (a key)
    private static FusePlan OfCut(string block, FusePlan under, (int InputStart, int First, int Bars) cut) =>
        new(block, block, [], string.Empty, Inputs: new Dictionary<string, FusePlan>(StringComparer.Ordinal) { [CutPort] = under }) { Cut = cut };

    /// <summary>The most songs deep an import plays live (as the build: ImportAmplet.MaxDepth).</summary>
    public const int MaxImportDepth = 4;

    // P8: the live plan of the song an import-amplet block plays, or null with the reason (its take plays)
    private static ImportedPlan? ImportedOf(AmpleDocument doc, SpecData spec, BlockNode node, int rate, FusePolicy policy, out string why)
    {
        why = string.Empty;
        if (policy.Imports is not { } imports) return null;
        if (node.Flags.Contains("bake"))
        {
            why = $"{node.Name} is baked: its take plays.";   // the owner chose the take; a resolver never makes it live
            return null;
        }

        if (policy.Depth >= MaxImportDepth)
        {
            why = $"{node.Name} imports songs more than {MaxImportDepth} deep: it plays from its take.";
            return null;
        }

        if (imports(node, doc, out why) is not { } song) return null;   // the importing song gives its own tempo (A -> B -> C: C reads B's)
        // v1 (owner 2026-12-14): live only when both songs are the same ample N; another version plays the take the build makes as that version
        if (AmpleVersions.Of(song.Doc) is int inner && AmpleVersions.Of(doc) is int outer && inner != outer)
        {
            why = $"{node.Name} imports an ample {inner} song into an ample {outer} song: it plays from its take.";
            return null;
        }

        // the inner song is its own song: no hot set and no draft of this one; one level deeper for its own imports
        if (For(song.Doc, spec, song.Output, null, rate, policy with { Hot = null, Depth = policy.Depth + 1 }) is not { } plan)
        {
            why = $"{node.Name}: {song.Output} is not in the song it imports: it plays from its take.";
            return null;
        }

        return new ImportedPlan(song, plan);
    }

    /// <summary>Every block of the tree that runs as an approximation (W11), in this plan and in its keys and inputs.</summary>
    /// <returns>The blocks.</returns>
    public IEnumerable<string> AllApproximate() =>
        (Approximate ?? []).Concat((Inputs?.Values ?? []).Concat(Keys?.Values ?? []).SelectMany(p => p.AllApproximate()));

    /// <summary>Every block of the tree that runs live, in this plan and in its keys and inputs.</summary>
    /// <returns>The blocks.</returns>
    public IEnumerable<string> AllLive() => Live.Concat((Inputs?.Values ?? []).Concat(Keys?.Values ?? []).SelectMany(p => p.AllLive()));

    /// <summary>
    /// Gets what makes the sound of this branch, as one text (PULSE2): two plans with the same signature give the same samples (the same source, output,
    /// live blocks and their outputs, notes, placement, approximations and budget steps, and the same keys and inputs), so a tree makes such a branch once
    /// and reads it from every place that uses it (<see cref="SharedBranch"/>). The reason text is left out (it does not change the sound).
    /// </summary>
    /// <returns>The signature.</returns>
    public string Signature()
    {
        System.Text.StringBuilder s = new();
        void Map<T>(string name, IReadOnlyDictionary<string, T>? map, Func<T, string> text)
        {
            if (map is null) return;
            s.Append('|').Append(name).Append('{');
            foreach (KeyValuePair<string, T> kv in map.OrderBy(k => k.Key, StringComparer.Ordinal)) s.Append(kv.Key).Append('=').Append(text(kv.Value)).Append(';');
            s.Append('}');
        }

        s.Append(Target).Append('|').Append(Source).Append('|').Append(SourceOutput).Append('|').Append(string.Join(",", Live));
        s.Append("|n=").Append(NotesFrom is { } n ? n.Block + "." + n.Output : string.Empty);
        s.Append("|key=").Append(KeyFrom is { } kf ? kf.Block + "." + kf.Output : string.Empty).Append("|own=").Append(PlaysOwn).Append("|at=").Append(PlacedBar).Append(PlacedIn);
        if (Cut is { } c) s.Append(System.Globalization.CultureInfo.InvariantCulture, $"|cut={c.InputStart}>{c.First}+{c.Bars}");
        s.Append("|a=").Append(string.Join(",", Approximate ?? []));
        Map("st", Stepped, v => v.Name + ":" + v.Value);
        Map("r", Reads, v => v);
        Map("k", Keys, v => "(" + v.Signature() + ")");
        Map("in", Inputs, v => "(" + v.Signature() + ")");
        return s.ToString();
    }

    /// <summary>The output of a block of this plan that the chain reads (Z87): of a live block from <see cref="Reads"/>, of the source <see cref="SourceOutput"/>.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The output, or null for the main sound.</returns>
    public string? OutputOf(string block) => block == Source ? SourceOutput : Reads?.GetValueOrDefault(block);

    // why a block plays from its take (the status line and the Fuse log): the reason of its type (W24, W29, W30), an approximation the policy refused,
    // or a value over time that its twin cannot follow
    private static string WhyNot(
        BlockNode node, int songVersion, Func<string, string> reader, bool refusedApproximation, string? output = null, string? projectRoot = null)
    {
        string block = node.Name, type = node.Type;
        if (refusedApproximation) return $"{block} has only an approximate live twin and approximations are off for it: it plays from its take.";
        if (type == "plugin-effect")
        {
            if (output is { Length: > 0 } and not "audio" && projectRoot is { Length: > 0 }
                && Ample.Plugins.Standard.PluginEffectLiveRules.AuxRefusal(projectRoot, block, output) is { } noBus)
            {
                return noBus;
            }

            // the plugin is not here (or is not an effect), or it did not start: the words are one function for the desktop, the web page and the server
            string id = reader("plugin").Trim().Trim('"');
            bool here = Ample.Plugins.Standard.PluginCatalog.Find(node, songVersion) is { Kind: "effect" };
            return $"{block} " + (Ample.Plugins.Standard.PluginEffectLiveRules.Refusal(here, id.Length == 0 ? "of this block" : id, 0, 0, 1)
                ?? "has no live plugin here (no project folder, or the plugin did not start): it plays from its take.");
        }

        if (StreamingEffects.TakeReason(type, reader) is { } reason)
        {
            return $"{block} {reason}";
        }

        return StreamingEffects.Types.Contains(type) ? $"{block} uses a value that changes over time: it plays from its take." : string.Empty;
    }

    // why an instrument with a twin plays from its take (Z51): it has an input other than its notes (the drums' trigger), or its notes do not come from exactly one block
    private static string InstrumentWhy(BlockNode node, int notes, Func<FromLine, bool> notesIn)
    {
        if (node.Froms.FirstOrDefault(f => !f.Disabled && !notesIn(f)) is { } other)
        {
            return $"{node.Name} gets its {other.Input} from {other.Block}: only notes feed a live instrument, its take plays.";
        }

        return notes == 0
            ? $"{node.Name} has no notes coming in: its take plays."
            : $"{node.Name} gets notes from more than one block: its take plays.";
    }

    // a mixer or bus written once from bar 1 to the end of the song (`mixer x at 1 for 104`): it plays on the time of the song and cuts nothing off, as one without a place
    private static bool WholeSong(AmpleDocument doc, BlockNode mixer) =>
        mixer.Type is "mixer" or "bus" && mixer.Parts is [{ At: 1 } only] && only.Length >= SongBars(doc);

    /// <summary>The song's length in bars: the end of the last placement, else a bars value, else 8. Here because the phone links this file and not the host.</summary>
    /// <param name="parsed">The song.</param>
    /// <returns>The bars.</returns>
    internal static int SongBars(AmpleDocument parsed)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        int bars = 0;
        foreach (BlockNode b in parsed.Blocks.Where(b => !b.Skipped))
        {
            int end = b.Parts.Count > 0 ? b.Parts.Max(p => p.At + p.Length - 1)
                : b.Parameters.FirstOrDefault(p => p.Name == "bars") is { Number: double n } ? (int)n : 0;
            bars = Math.Max(bars, end);
        }

        return bars == 0 ? 8 : bars;
    }

    // the inputs of a mixer or bus as live chains, by the engine's input name; null (with the reason) when the mix must play from its take: an input placed in
    // the song (its own parts, an offset the live sum does not apply), a mixer with parts, an input that is not in the song
    private static Dictionary<string, FusePlan>? MixInputs(
        AmpleDocument doc, SpecData spec, BlockNode mixer, int most, (string Block, string Name, string Value)? draft, int rate, FusePolicy policy, out string why)
    {
        why = string.Empty;
        string Drafted(string name) => draft is { } dd && dd.Block == mixer.Name && dd.Name == name ? dd.Value : mixer.Parameters.FirstOrDefault(p => p.Name == name)?.Value ?? string.Empty;
        // a join that is off passes its first input on as it is (its take); the others put their inputs one after the other
        if (mixer.Type == "join" && Drafted("enabled").Trim().Trim('"') == "off")
        {
            why = $"{mixer.Name} is off and passes its first input on: its take plays.";
            return null;
        }

        // the curves and the controls of a mixer, a bus and a send are read per sample by the live sum, as the build reads them (MixMotion); a text the build refuses has no sound.
        // The host works the points of a control out (FuseChainHost.SteeredAsync); here one point stands for them
        string? unread = null;
        IReadOnlyList<ControlLines.Line> steering = ControlLines.Of(mixer, spec);
        Func<string, string> values = steering.Count > 0 ? ControlReader(steering, Drafted) : Drafted;
        using (Ample.Audio.Engine.ControlBinding.Use(StandInPoints(steering)))
        {
            if (mixer.Type is "mixer" or "bus") _ = Ample.Audio.Streaming.MixMotion.Of(mixer.Type, values, TimingOf(doc, rate), out unread, MixChannels.Top(mixer));
            else if (mixer.Type == "send") _ = Ample.Audio.Streaming.SendMotion.Of(values, TimingOf(doc, rate), out unread);
        }

        if (unread is not null)
        {
            why = $"{mixer.Name}: {unread}. Its take plays.";
            return null;
        }

        // the lane of an input through the one rule the Studio has for it (LaneLevels.LaneOf reads in3 and audio3 alike; the model carries in3)
        FromLine[] ins = [.. mixer.Froms.Where(f => !f.Disabled && SoundInput(spec, mixer, f.Input) && LaneLevels.LaneOf(f.Input) >= 0)];
        bool placed = mixer.Parts.Count > 0 && !WholeSong(doc, mixer);
        if (ins.Length == 0 || placed)
        {
            why = placed ? $"{mixer.Name} is placed in the song: its take plays." : string.Empty;
            return null;
        }

        // every sound of a send is placed on the time of the send, on the bar the build lays it (InputPlaces): a short one is silent after its end and does not begin again
        bool send = mixer.Type == "send";
        Dictionary<string, FusePlan> plans = new(StringComparer.Ordinal);
        foreach (FromLine f in ins)
        {
            int k = LaneLevels.LaneOf(f.Input) + 1;
            if (k < 1 || k > most) return null;
            // a block is placed by the live sum as the build places it (PlacedBar). One with several parts has one take too, from its first part to its last, with the parts in it
            if (doc.Blocks.All(b => b.Name != f.Block) || For(doc, spec, f.Block, draft, rate, policy) is not { } sub) return null;
            // the build places it there; a block that is its own source (a send) is read at the output the sum names (feed.send): its plan has no block above it to say so
            int bar = send ? Ample.Engine.Engine.BuildEngine.BeginsInSend(doc, mixer, f) : Ample.Engine.Engine.BuildEngine.PlacedAt(doc, spec, mixer, f);
            plans["in" + k] = sub.At(bar, send ? mixer.Name : null) with { SourceOutput = sub.Live.Count == 0 ? f.Output : sub.SourceOutput };
        }

        return plans;
    }

    /// <summary>
    /// Whether the controls a block reads can be followed live: an effect that plays its one input through its twin, a mixer, a bus and a send,
    /// and the instruments with a value that a control can steer. The master, a reverse and a vocoder read no control points (as in the segment planner).
    /// </summary>
    /// <param name="node">The block.</param>
    /// <returns>True when the host may work its controls out and play it live.</returns>
    internal static bool ControlsLive(BlockNode node) =>
        (!StreamingInstruments.PlaysInRealTime(node.Type) || node.Type is "delay-llama" or "tracker") && node.Type is not ("master" or "reverse" or "vocoder" or "join");

    /// <summary>The reader of a block whose parameters read controls: each such parameter is the automation <c>ctl:name</c> its twin follows.</summary>
    /// <param name="steering">Its controls (<see cref="ControlLines.Of"/>).</param>
    /// <param name="reader">The reader of its text.</param>
    /// <returns>The reader.</returns>
    internal static Func<string, string> ControlReader(IReadOnlyList<ControlLines.Line> steering, Func<string, string> reader)
    {
        HashSet<string> bound = new(steering.Select(r => r.Parameter), StringComparer.Ordinal);
        return name => bound.Contains(name) ? Ample.Audio.Engine.ControlBinding.Prefix + name : reader(name);
    }

    // one point per control, for asking whether a twin exists (an automation with no points is not followed)
    private static Dictionary<string, IReadOnlyList<(long Sample, int Value)>> StandInPoints(IReadOnlyList<ControlLines.Line> steering) =>
        steering.Select(r => Ample.Audio.Engine.ControlBinding.Prefix + r.Parameter).Distinct()
            .ToDictionary(n => n, _ => (IReadOnlyList<(long Sample, int Value)>)[(0L, 0)], StringComparer.Ordinal);

    /// <summary>Where the take of a Fuse source sits in the song: a block take is built from bar 1 at the bake rate (no range), with the build's own clock (W59).</summary>
    /// <param name="doc">The song.</param>
    /// <param name="deviceRate">The rate the take plays at.</param>
    /// <returns>The timing.</returns>
    public static StreamTiming TimingOf(AmpleDocument doc, int deviceRate)
    {
        (int rate, int samplesPerBar) = Ample.Engine.Engine.BuildEngine.Clock(doc);
        SongClock song = Ample.Engine.Engine.BuildEngine.SongClockOf(doc);
        return new StreamTiming(1, samplesPerBar, rate, deviceRate, doc.Project?.BeatsPerBar ?? 4.0, AmpleVersions.Of(doc.Project), doc.Project?.FloatTakes == true, doc.Project?.FloatAll == true)
        {
            TempoMilli = (long)(((doc.Project?.Tempo ?? 92) * 1000) + 0.5),   // as BuildEngine.Clock
            Song = song.IsConstant ? null : song,
        };
    }

    /// <summary>
    /// The timing of one block of a song whose tempo or meter changes later: its take starts at the bar where the block (or what feeds it) starts, and its curves count
    /// from there. The same timing in any other song.
    /// </summary>
    /// <param name="timing">The timing of the song (<see cref="TimingOf"/>).</param>
    /// <param name="node">The block.</param>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The templates of the project.</param>
    /// <param name="projectRoot">
    /// The project folder, for a twin that sounds: a block can be as long as a file of the project (a tracker without a placement), and so can what follows it. Null for a
    /// question about the block, which needs no exact length.
    /// </param>
    /// <returns>The timing of the block.</returns>
    public static StreamTiming From(StreamTiming timing, BlockNode node, AmpleDocument doc, SpecData spec, string? projectRoot = null)
    {
        ArgumentNullException.ThrowIfNull(timing);
        // a song with one tempo has no clock of its own to hand on, but its block still starts where it starts: a free phase counts from the song
        if (timing.Song is null) return timing with { ClockStart = Ample.Engine.Engine.BuildEngine.ClockStartOf(doc, node, timing.SongRate) };
        return Ample.Engine.Engine.BuildEngine.LiveTimingOf(
            timing, node, doc, spec, projectRoot is null ? Ample.Audio.Engine.BuildFiles.None : Ample.Audio.Engine.BuildFiles.Of(projectRoot, StudioSession.FindAmpleRoot()));
    }

    /// <summary>The parameter reader of a block in a plan, with the dragged value when it is this block's.</summary>
    /// <param name="node">The block.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="draft">The dragged value, or null.</param>
    /// <returns>The reader.</returns>
    /// <param name="songVersion">The version of the song (AmpleVersions.Of(doc)).</param>
    public static Func<string, string> Reader(BlockNode node, SpecData spec, (string Block, string Name, string Value)? draft, int songVersion) =>
        FuseParameters.Of(node, spec, songVersion, draft is { } d && d.Block == node.Name ? (d.Name, d.Value) : null);

    // an input of a mixer or bus beyond the 16 that the template lists is in its wider template
    private static bool SoundInput(SpecData spec, BlockNode block, string input) =>
        BlockTemplates.Wider(spec.Templates.GetValueOrDefault(block.Type), block, LaneLevels.LaneOf(input) + 1) is { } t && t.Inputs.Any(i => i.Name == input && i.Type == "audio");

    private static bool SoundInput(SpecData spec, string type, string input) =>
        spec.Templates.TryGetValue(type, out TemplateSpec? t) && t.Inputs.Any(i => i.Name == input && i.Type == "audio");
}

/// <summary>What a host works out for a live tree, beside the values that a block says itself (<see cref="FusePolicy.Gives"/>).</summary>
[Flags]
public enum HostGives
{
    /// <summary>Nothing: only what a block says itself.</summary>
    None = 0,

    /// <summary>The points of the controls a block reads (<see cref="LiveTwins.Steered"/>).</summary>
    Controls = 1,

    /// <summary>The notes that the tone of a ring mod follows (<see cref="LiveTwins.HeldNotes"/>).</summary>
    HeldNotes = 2,

    /// <summary>The inputs of a join, one after the other (<see cref="JoinSource"/>).</summary>
    Joins = 4,

    /// <summary>The sounds of a send on their own bars, counted from the bar where the send begins (<see cref="FusePlan.PlacedIn"/>).</summary>
    PlacedSends = 8,

    /// <summary>Everything.</summary>
    All = Controls | HeldNotes | Joins | PlacedSends,
}

/// <summary>
/// Which blocks may run as an approximation in Fuse (W11): all of them by default; the Fuse settings can switch approximations off for every block or
/// for named blocks (<see cref="FuseSettings.Approximations"/>, <see cref="FuseSettings.ExactBlocks"/>). Such a block then plays from its take.
/// </summary>
/// <param name="Approximations">Whether approximations are allowed at all.</param>
/// <param name="ExactBlocks">The blocks that must never be approximated (by name).</param>
/// <param name="Hot">When set (Fuse play of a song, W63): only the blocks that have one of these under them run live; everything else plays from its take.</param>
/// <param name="Pulse">
/// Pulse (plan/pulse/README.md 4.1): the blocks Fuse plays from their take because Build reads their whole input (autotune, granular) run as a disclosed
/// real-time approximation (<see cref="StreamingEffects.PulseApproximation"/>), when approximations are allowed for them.
/// </param>
public sealed record FusePolicy(
    bool Approximations = true, IReadOnlyCollection<string>? ExactBlocks = null, IReadOnlyCollection<string>? Hot = null, bool Pulse = false)
{
    /// <summary>The song an import-amplet block plays live, or null with the reason (P8, Pulse); null: every import-amplet plays its take.</summary>
    /// <param name="block">The import-amplet block.</param>
    /// <param name="importing">The song the block is in (its tempo is the one <c>tempo song</c> gives).</param>
    /// <param name="why">Why it plays its take.</param>
    /// <returns>The song, or null.</returns>
    public delegate Ample.Engine.Engine.ImportedSong? ImportResolver(BlockNode block, AmpleDocument importing, out string why);

    /// <summary>Gets how an import-amplet block finds the song it plays live (P8); null: it plays its take.</summary>
    public ImportResolver? Imports { get; init; }

    /// <summary>Gets the blocks that play their take, with all below them: the PC was too slow for them live (the setting "When the PC is too slow").</summary>
    public IReadOnlyCollection<string>? Takes { get; init; }

    /// <summary>
    /// Gets what the host gives the twins and the sums beside their values. A block that needs something else plays its take: a plan that learns to play more live never switches it on
    /// in a host that does not name it. The Studio gives everything.
    /// </summary>
    public HostGives Gives { get; init; } = HostGives.All;

    /// <summary>Why a block plays its take in a host that does not give what its live form needs, or null when it does.</summary>
    /// <param name="node">The block.</param>
    /// <param name="controlled">Whether it reads a control.</param>
    /// <param name="values">Its values.</param>
    /// <returns>The rest of a sentence that begins with the block.</returns>
    internal string? Lacks(BlockNode node, bool controlled, Func<string, string> values)
    {
        if (controlled && !Gives.HasFlag(HostGives.Controls)) return "reads a control, which is not followed live here";
        if (node.Type == "ringmod" && !Gives.HasFlag(HostGives.HeldNotes) && values("follow").Trim().Trim('"') == "notes") return "follows notes, which are not given live here";
        if (node.Type == "join" && !Gives.HasFlag(HostGives.Joins)) return "is a join, which has no live form here";
        return null;
    }

    /// <summary>Gets how many imported songs deep this plan is (0: the song itself).</summary>
    public int Depth { get; init; }

    /// <summary>Gets the project folder of the song, or null when the plan is made without a project (a block that runs a program of the machine then plays its take).</summary>
    public string? ProjectRoot { get; init; }

    /// <summary>Where the twin of a block is made, or null without a project folder.</summary>
    /// <param name="node">The block.</param>
    /// <returns>The host of the twin.</returns>
    public EffectHost? HostFor(BlockNode node) => ProjectRoot is null ? null : new EffectHost(ProjectRoot, node);

    /// <summary>Whether a block has a block of the hot set under it (itself included), following the links of the song.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="hot">The hot set.</param>
    /// <returns>True when something under it changed.</returns>
    public static bool HotUnder(AmpleDocument doc, string block, IReadOnlyCollection<string> hot)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(hot);
        if (hot.Count == 0) return false;
        HashSet<string> seen = new(StringComparer.Ordinal);
        Stack<string> todo = new([block]);
        while (todo.TryPop(out string? name))
        {
            if (!seen.Add(name)) continue;
            if (hot.Contains(name)) return true;
            if (doc.Blocks.FirstOrDefault(b => b.Name == name) is not { } node) continue;
            foreach (FromLine f in node.Froms) if (!f.Disabled) todo.Push(f.Block);
        }

        return false;
    }

    /// <summary>The blocks that would run live for a hot set: every block under the target that has a hot block under it (the paths to the changes).</summary>
    /// <param name="doc">The song.</param>
    /// <param name="target">The target.</param>
    /// <param name="hot">The hot set.</param>
    /// <returns>How many.</returns>
    public static int LiveCount(AmpleDocument doc, string target, IReadOnlyCollection<string> hot)
    {
        ArgumentNullException.ThrowIfNull(doc);
        HashSet<string> seen = new(StringComparer.Ordinal);
        Stack<string> todo = new([target]);
        int count = 0;
        while (todo.TryPop(out string? name))
        {
            if (!seen.Add(name) || doc.Blocks.FirstOrDefault(b => b.Name == name) is not { } node) continue;
            if (!HotUnder(doc, name, hot)) continue;
            count++;
            foreach (FromLine f in node.Froms) if (!f.Disabled) todo.Push(f.Block);
        }

        return count;
    }

    /// <summary>Gets the default policy: every approximation is allowed (and shown on its block).</summary>
    public static FusePolicy Default { get; } = new();

    /// <summary>Whether a block may run as an approximation.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when allowed.</returns>
    public bool Allows(string block) => Approximations && !(ExactBlocks?.Contains(block) ?? false);
}

/// <summary>A song an import-amplet source plays live, with its own plan (P8).</summary>
/// <param name="Song">The song.</param>
/// <param name="Plan">Its plan to the output the block plays.</param>
public sealed record ImportedPlan(Ample.Engine.Engine.ImportedSong Song, FusePlan Plan);
