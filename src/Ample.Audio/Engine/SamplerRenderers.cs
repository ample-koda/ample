using System.Numerics;
using System.Text;
using System.Text.Json;
using Ample.Audio.Instruments;
using Ample.Audio.Midi;
using Ample.Audio.Random;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// The instruments that play real recordings: a drum kit (the <c>drums</c> block with <c>kit samples/&lt;folder&gt;</c>) and a guitar (the <c>guitar</c> block with
/// <c>set samples/&lt;folder&gt;</c>). Everything is integer arithmetic, so the same files, notes and seed give the same samples on every machine.
/// </summary>
internal static partial class SampledInstruments
{
    /// <summary>The steps in a bar of a drums or guitar block: its <c>steps</c> parameter (1 to 64), else four for every beat (16 in 4/4, 12 in 3/4).</summary>
    internal static int DrumSteps(RenderRequest r) => DrumPatternBlock.StepsPerBar(r.Block, r.BaseBeats);   // one reader (the check and the editors use it too)

    private static readonly Dictionary<string, string> NamedPatterns = new(StringComparer.Ordinal)
    {
        ["beat-A"] = "kick:x.......x....... snare:....x.......x... hat:x.x.x.x.x.x.x.x.",
        ["beat-B"] = "kick:x.....x.x.....x. snare:....x.......x... hat:x.x.x.x.x.x.x.x.",
    };

    private static string Param(RenderRequest r, string name, string fallback) => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v ? v : (r.Template.Parameters.TryGetValue(name, out string? d) && d.Length > 0 ? d : fallback);

    private static int IntParam(RenderRequest r, string name, int fallback) =>   // the leading whole number: a unit after it is not part of it
        AudioEffects.Read(Param(r, name, string.Empty).Trim().Trim('"'), fallback);

    /// <summary>Whether a stereo sample of an SFZ file plays stereo: from ample 2 on; ample 1 played its left channel only.</summary>
    internal static bool SfzStereo(RenderRequest r) => AmpleVersions.OfBlock(r.Block, r.AmpleVersion) >= 2;

    /// <summary>The fingerprint of the wav files of a set (SetTuning.Fingerprint): how a copy of a pack in a project folder is known.</summary>
    internal static string SetFingerprint(SampleSet set) => Ample.Language.SetTuning.Fingerprint(set.Files.Values.Select(f => (f.Name, f.Hash)));

    private static SampleSet Set(RenderRequest r, string folder, bool asDrumKit = false)
    {
        if (asDrumKit && DrumKitSources.IsSynth(folder))
        {
            // the voices of a drum-voice block or a file
            return DrumVoiceRenderer.SetOfSource(r, folder, DrumKitSources.VoicesOf(folder, r.ProjectRoot, r.Blocks, r.Block.Name).Voices);
        }

        if (asDrumKit && DrumVoiceFile.IsPath(folder)) return DrumVoiceRenderer.SetOfFile(r, folder);   // a .ampledrum file as the kit (NT9)
        if (asDrumKit && DrumKits.IsVoiceKit(folder)) return DrumVoiceRenderer.SetOfKit(r, folder);   // a built-in kit named in map or fallback
        if (folder == DrumKits.Rusty) folder = DrumKits.RustyFolder;
        SampleSet set = SampleSet.Load(r.ProjectRoot, r.AmpleRoot, folder, r.SampleRate, r.SampleChannel, asDrumKit, SfzStereo(r), ProjectFileWhere.Of(r), SfzKeys.ReadingOf(r.Block));
        if (set.Stereo && r.Probe is { } probe) probe.Seen = true;
        // a set whose names are off the sound (tuning exact, SetTuning): the notes are read at the pitch that sounds
        return asDrumKit ? set : set.WithRootShift(Ample.Language.SetTuning.RootShift(r.Block, r.AmpleVersion, folder, () => SetFingerprint(set)));
    }

    /// <summary>
    /// Plays a sample renderer for a set with stereo files: once for the left channel of every file and once for the right (the same seed, so the same hits), then joins them.
    /// A set without stereo files is rendered once, exactly as before.
    /// </summary>
    internal static async ValueTask<IReadOnlyList<RenderOutput>> Stereo(RenderRequest r, Func<RenderRequest, ValueTask<IReadOnlyList<RenderOutput>>> render, string audioRole = "audio")
    {
        StereoProbe probe = new();
        IReadOnlyList<RenderOutput> first = await render(r with { SampleChannel = r.SampleChannel == 0 ? 1 : r.SampleChannel, Probe = probe }).ConfigureAwait(false);
        if (!probe.Seen || r.SampleChannel != 0) return first;
        IReadOnlyList<RenderOutput> second = await render(r with { SampleChannel = 2, Probe = probe }).ConfigureAwait(false);
        RenderOutput a = first.First(o => o.Role == audioRole), b = second.First(o => o.Role == audioRole);
        byte[] joined = JoinPasses(a.Data, b.Data);
        return [.. first.Select(o => o.Role == audioRole ? o with { Data = joined } : o)];
    }

    /// <summary>
    /// Joins the left pass and the right pass of a stereo set: the left channel of the first, the right channel (or the only channel) of the second.
    /// Two float takes (ample 3) are joined as floats and give a float take; 16-bit takes give the 16-bit take as before.
    /// </summary>
    /// <param name="leftPass">The take of the left pass.</param>
    /// <param name="rightPass">The take of the right pass.</param>
    /// <returns>The stereo take.</returns>
    internal static byte[] JoinPasses(byte[] leftPass, byte[] rightPass)
    {
        if (FloatTake.Is(leftPass) && FloatTake.Is(rightPass))
        {
            (float[] fl, _, _, int floatRate) = FloatTake.Decode(leftPass);
            (float[] fr, float[] frRight, bool rightStereo, _) = FloatTake.Decode(rightPass);
            return FloatTake.Encode(fl, rightStereo ? frRight : fr, floatRate);
        }

        (StereoBuffer left, int rate) = ChannelAudio.Decode(leftPass);
        (StereoBuffer right, _) = ChannelAudio.Decode(rightPass);
        short[] rightSide = ChannelAudio.IsStereo(rightPass) ? right.Right : right.Left;
        return StereoWav.Encode(new StereoBuffer(left.Left, rightSide), rate);
    }

    internal sealed class MidiControlLane(MidiPerformanceEvent[] events)
    {
        internal readonly record struct State(int Volume, int Expression, int Bend, bool PedalDown);
        public MidiPerformanceEvent[] Events { get; } = events;
        public State[] Before { get; } = new State[events.Length + 1];
        public int[] NextStop { get; } = new int[events.Length + 1];
        public int[] NextRelease { get; } = new int[events.Length + 1];

        public void Initialize()
        {
            State state = new(127, 127, 8192, false);
            for (int i = 0; i < Events.Length; i++)
            {
                Before[i] = state;
                MidiPerformanceEvent ev = Events[i];
                if (ev.Kind == SmfEventKind.PitchBend) state = state with { Bend = ev.Data1 | ev.Data2 << 7 };
                else if (ev.Kind != SmfEventKind.ControlChange) { }
                else if (ev.Data1 == 7) state = state with { Volume = ev.Data2 };
                else if (ev.Data1 == 11) state = state with { Expression = ev.Data2 };
                else if (ev.Data1 == 64) state = state with { PedalDown = ev.Data2 >= 64 };
                else if (ev.Data1 == 121) state = new State(127, 127, 8192, false);
            }
            Before[Events.Length] = state;
            int stop = Events.Length, release = Events.Length;
            for (int i = Events.Length - 1; i >= 0; i--)
            {
                MidiPerformanceEvent ev = Events[i];
                if (ev.Kind == SmfEventKind.ControlChange && ev.Data1 is 120 or 123) stop = i;
                if (ev.Kind == SmfEventKind.ControlChange && (ev.Data1 is 120 or 121 || ev.Data1 == 64 && ev.Data2 < 64)) release = i;
                NextStop[i] = stop;
                NextRelease[i] = release;
            }
            NextStop[Events.Length] = Events.Length;
            NextRelease[Events.Length] = Events.Length;
        }

        public int LowerBound(int sample)
        {
            int low = 0, high = Events.Length;
            while (low < high)
            {
                int mid = low + (high - low) / 2;
                if (Events[mid].Sample < sample) low = mid + 1; else high = mid;
            }
            return low;
        }
    }

    private readonly record struct MidiTempoPoint(long Tick, BigInteger Elapsed, int MicrosecondsPerQuarter);

    private static MidiTempoPoint[] TempoTimeline(IReadOnlyList<SmfTempo> tempos)
    {
        MidiTempoPoint[] points = new MidiTempoPoint[tempos.Count];
        for (int i = 0; i < tempos.Count; i++)
        {
            BigInteger elapsed = i == 0 ? BigInteger.Zero : points[i - 1].Elapsed + (BigInteger)(tempos[i].Tick - tempos[i - 1].Tick) * tempos[i - 1].MicrosecondsPerQuarter;
            points[i] = new MidiTempoPoint(tempos[i].Tick, elapsed, tempos[i].MicrosecondsPerQuarter);
        }
        return points;
    }


    /// <summary>General MIDI instrument playback from a project SoundFont preset.</summary>
    public sealed class Gm : IBlockRenderer, IBlockRouter
    {
        // engine float: the same renderer, claiming machine-exact (an SF3 font decodes its samples with floating point)
        private static readonly MachineExactRenderer FloatEngine = new(new Gm());

        /// <summary>The renderer of a gm block: this one, or with <c>engine float</c> the machine-exact one.</summary>
        public RoutedRenderer RendererFor(BlockNode block, IReadOnlyDictionary<string, string> songSettings) => new(MachineExactRenderer.IsFloat(block) ? FloatEngine : this, new Dictionary<string, string>(StringComparer.Ordinal));

        public string BlockType => "gm";
        public string Id => "builtin.gm-sf2";
        public string Version => "35";   // 35: the beats of the notes count in bars of the song's meter from ample 3 on (MidiMeter)
        public string Determinism => "exact";
        public string ToolprintJson => JsonSerializer.Serialize(new { engine = "ample-sf2", dsp = "integer" });

        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Render(r, PlanOf(r, cancellationToken), cancellationToken));

        /// <summary>Renders a plan: every note added up, then the level, the end fade and the limiter.</summary>
        /// <param name="r">The request.</param>
        /// <param name="plan">Its plan (<see cref="PlanOf"/>).</param>
        /// <param name="cancellationToken">Stops the render, also within a note.</param>
        /// <returns>The outputs.</returns>
        internal static IReadOnlyList<RenderOutput> Render(RenderRequest r, Sf2Plan plan, CancellationToken cancellationToken)
        {
            bool stereo = plan.Stereo;
            int gainQ15 = plan.GainQ15;
            List<string> warnings = plan.Warnings;
            string limiter = plan.SoftLimit ? "soft" : "off";
            int length = plan.Length;
            // the eight accumulation buffers are scratch (only the limited copies leave this method): they come from the pool, zeroed, and may be longer than length
            List<long[]> rented = [];
            long[] Scratch() { long[] a = ScratchPool.Rent<long>(length, clear: true); rented.Add(a); return a; }
            try
            {
                long[] buffer = Scratch();
                long[]? rightBuffer = stereo ? Scratch() : null;
                // the reverb send: every note at its reverb send (generator 16 and controller 91, SF2 8.1.3 and 8.4.9), after its pan, so a song can put its own reverb on it
                // (the sends and the reference are only made when a note really sends, or level auto asks for the reference: an array of zeros is never made)
                long[]? sendBuffer, sendRight;
                // the chorus send the same way (generator 15 and controller 93)
                long[]? chorusBuffer, chorusRight;
                // the level reference: the same notes without volume, expression and the soft pedal, so level auto evens out the preset and keeps the dynamics the song asks for
                long[]? referenceLeft = plan.LevelAuto ? Scratch() : null;
                long[]? referenceRight = plan.LevelAuto && stereo ? Scratch() : null;
                Sf2Adder adder = new(plan, length, stereo, Scratch)
                {
                    Left = buffer,
                    Right = rightBuffer,
                    ReferenceLeft = referenceLeft,
                    ReferenceRight = referenceRight,
                };
                adder.AddAll(r.Threads, cancellationToken);
                (sendBuffer, sendRight, chorusBuffer, chorusRight) = (adder.SendLeft, adder.SendRight, adder.ChorusLeft, adder.ChorusRight);

                if (InstrumentOut.Floats(r.Block.Type, r))
                {
                    // ample 3: the same sums, the level auto and the end fade in double, no limiter, no clip, a float take
                    return FloatOut(r, plan, length, [buffer, rightBuffer, sendBuffer, sendRight, chorusBuffer, chorusRight, referenceLeft, referenceRight], warnings);
                }

                if (plan.LevelAuto)
                {
                    // presets differ a lot in level (an acoustic piano can be 40 dB below a bass): the loudest sample of the reference (the notes without volume,
                    // expression and soft pedal; without those it is the audio itself) goes to -6 dBFS at unity gain, and the gain parameter trims from there
                    long peak = 0;
                    for (int i = 0; i < length; i++) peak = Math.Max(peak, Math.Abs(referenceLeft![i]));
                    if (referenceRight is not null) for (int i = 0; i < length; i++) peak = Math.Max(peak, Math.Abs(referenceRight[i]));
                    long unity = gainQ15 > 0 ? peak * 32768 / gainQ15 : 0;
                    if (unity > 0)
                    {
                        for (int i = 0; i < length; i++)
                        {
                            buffer[i] = buffer[i] * 16423 / unity;
                            if (sendBuffer is not null) sendBuffer[i] = sendBuffer[i] * 16423 / unity;
                            if (rightBuffer is not null) rightBuffer[i] = rightBuffer[i] * 16423 / unity;
                            if (sendRight is not null) sendRight[i] = sendRight[i] * 16423 / unity;
                            if (chorusBuffer is not null) chorusBuffer[i] = chorusBuffer[i] * 16423 / unity;
                            if (chorusRight is not null) chorusRight[i] = chorusRight[i] * 16423 / unity;
                        }
                    }
                }

                // a voice that is still sounding when the block ends is cut there: it fades out softly, so that no click is heard where the next block of the instrument goes on
                foreach (long[]? tail in new[] { buffer, rightBuffer, sendBuffer, sendRight, chorusBuffer, chorusRight }) EndDeclick.Apply(tail, length, r.SampleRate);
                short[] Limited(long[] samples)
                {
                    short[] limited = new short[length];
                    for (int i = 0; i < length; i++) limited[i] = FixedAudio.Limit(samples[i], limiter == "soft");
                    return limited;
                }

                short[] pcm = Limited(buffer);
                byte[] audio = rightBuffer is null
                    ? Wav.Encode(pcm, r.SampleRate, cancellationToken)
                    : StereoWav.Encode(new StereoBuffer(pcm, Limited(rightBuffer)), r.SampleRate);
                // no note sends anything: silence of the same length (a mono file, the same bytes for every such render, so the takebank keeps it once)
                byte[] Send(long[]? left, long[]? right)
                {
                    bool silent = left is null || !Any(left) && !(right is not null && Any(right));
                    bool Any(long[] a)
                    {
                        for (int i = 0; i < length; i++) if (a[i] != 0) return true;
                        return false;
                    }
                    if (silent) return Wav.Encode(new short[length], r.SampleRate, cancellationToken);
                    return right is null
                        ? Wav.Encode(Limited(left!), r.SampleRate, cancellationToken)
                        : StereoWav.Encode(new StereoBuffer(Limited(left!), Limited(right)), r.SampleRate);
                }

                return
                [
                    new RenderOutput("audio", audio),
                    new RenderOutput("send", Send(sendBuffer, sendRight)),
                    new RenderOutput("chorus", Send(chorusBuffer, chorusRight)),
                    new RenderOutput("warnings", Encoding.UTF8.GetBytes(string.Join('\n', warnings))),
                ];
            }
            finally
            {
                foreach (long[] a in rented) ScratchPool.Return(a);
            }
        }

        /// <summary>
        /// The outputs of a gm block in a float song (ample 3): the sums of the notes are scaled by the level auto factor and faded at the end in double, then written
        /// as float takes (sum / 32768); no limiter and no clip. The twin <c>RenderFloat</c> of the live gm gives the same samples.
        /// </summary>
        /// <param name="r">The request.</param>
        /// <param name="plan">The plan.</param>
        /// <param name="length">The length in samples.</param>
        /// <param name="sums">Left, right, send left, send right, chorus left, chorus right, reference left, reference right (null when not made).</param>
        /// <param name="warnings">The warnings.</param>
        /// <returns>The outputs.</returns>
        internal static IReadOnlyList<RenderOutput> FloatOut(RenderRequest r, Sf2Plan plan, int length, long[]?[] sums, List<string> warnings)
        {
            double factor = LevelFactor(plan, length, sums[6], sums[7]);
            double[]? Scaled(long[]? a)
            {
                if (a is null) return null;
                double[] d = new double[length];
                for (int i = 0; i < length; i++) d[i] = a[i] * factor;
                EndDeclick.ApplyFloat(d, length, r.SampleRate);
                return d;
            }

            byte[] Take(long[]? left, long[]? right, bool silentIfEmpty)
            {
                bool Any(long[] a)
                {
                    for (int i = 0; i < length; i++) if (a[i] != 0) return true;
                    return false;
                }

                if (silentIfEmpty && (left is null || (!Any(left) && !(right is not null && Any(right))))) return InstrumentOut.Silence(length, r.SampleRate, true);
                return InstrumentOut.Float(Scaled(left)!, Scaled(right), length, r.SampleRate);
            }

            return [
                new RenderOutput("audio", Take(sums[0], sums[1], false)),
                new RenderOutput("send", Take(sums[2], sums[3], true)),
                new RenderOutput("chorus", Take(sums[4], sums[5], true)),
                new RenderOutput("warnings", Encoding.UTF8.GetBytes(string.Join('\n', warnings))),
            ];
        }

        /// <summary>The factor the level auto of a plan puts on every sum (1 without level auto): 16423 over the peak of the reference at unity gain.</summary>
        internal static double LevelFactor(Sf2Plan plan, int length, long[]? referenceLeft, long[]? referenceRight)
        {
            if (!plan.LevelAuto || referenceLeft is null) return 1.0;
            long peak = 0;
            for (int i = 0; i < length; i++) peak = Math.Max(peak, Math.Abs(referenceLeft[i]));
            if (referenceRight is not null) for (int i = 0; i < length; i++) peak = Math.Max(peak, Math.Abs(referenceRight[i]));
            long unity = plan.GainQ15 > 0 ? peak * 32768 / plan.GainQ15 : 0;
            return unity > 0 ? 16423.0 / unity : 1.0;
        }

        /// <summary>The plan of a take (W19): the font, the preset's zones and the notes, read as Build reads them; the streaming twin plays the same plan.</summary>
        internal static Sf2Plan PlanOf(RenderRequest r, CancellationToken cancellationToken)
        {
            string file = Param(r, "file", "");
            if (file.Length == 0) throw new AmpleException("AMP5311", "The GM instrument needs a project SoundFont file.");
            string path = SoundFontAsset.Resolve(r.ProjectRoot, r.AmpleRoot, file);
            if (!File.Exists(path) && string.Equals(file, SoundFontAsset.TemplateDefault, StringComparison.Ordinal))
            {
                path = SoundFontAsset.Resolve(r.ProjectRoot, r.AmpleRoot, SoundFontAsset.GeneralMidi);   // the template default is not in this project: use the installed General MIDI pack
            }

            string full = File.Exists(path) ? path : throw new AmpleException("AMP5311", $"The GM SoundFont file '{file}' is missing from the project. Use file pack:musescore-general for the installed General MIDI pack, or add the file to the project.");
            int program = IntParam(r, "program", 0);
            int bankNumber = IntParam(r, "bank", 0);
            int channel = IntParam(r, "channel", -1);
            if (program is < 0 or > 127 || bankNumber is < 0 or > 16383 || channel is < -1 or > 15) throw new AmpleException("AMP5311", "The GM program, bank or channel is outside its supported range.");
            int presetBank = channel == 9 && bankNumber == 0 ? 128 : bankNumber;
            int presetProgram = program;
            int gainQ15 = FixedAudio.GainFromCentiDb(Math.Max(-2400, Ample.Language.Decibels.Hundredths(Param(r, "gain", string.Empty), 0)));
            Sf2Bank bank;
            IReadOnlyList<Sf2PlayableRegion> regions;
            List<string> warnings = [];
            try
            {
                bank = Sf2Reader.ReadShared(full);   // the same file for every GM part of the build is parsed once (issue 292)
                if (!bank.Presets.Any(preset => preset.Bank == presetBank && preset.Program == presetProgram))
                {
                    if (channel == 9 && bank.Presets.Any(preset => preset.Bank == 128 && preset.Program == 0)) (presetBank, presetProgram) = (128, 0);
                    else if (bank.Presets.Any(preset => preset.Bank == 0 && preset.Program == program)) presetBank = 0;
                    else if (bank.Presets.Any(preset => preset.Bank == 0 && preset.Program == 0)) (presetBank, presetProgram) = (0, 0);
                    else throw new Sf2FormatException($"AMP5311: SoundFont preset bank {bankNumber}, program {program} is unavailable and no GM fallback exists");
                    warnings.Add($"SoundFont preset bank {bankNumber}, program {program} is unavailable; using bank {presetBank}, program {presetProgram}.");
                }
                bool floatEngine = MachineExactRenderer.IsFloat(r.Block);
                if (bank.Samples.Any(sample => sample.Compressed) && !floatEngine)
                    throw new AmpleException("AMP5311", $"The SoundFont '{file}' is an SF3 file (Ogg Vorbis samples, decoded with floating point). Add engine float to the block to play it (the render can then differ slightly between machines; AMPLE keeps it per machine), or use an .sf2 version.");
                if (floatEngine) warnings.Add("engine float: this render is machine-exact (the same machine gives the same bytes; another machine may differ slightly)");
                regions = Sf2Program.Resolve(bank, presetBank, presetProgram);
                warnings.AddRange(Sf2Program.UnsupportedFeatures(bank, presetBank, presetProgram));
                if (regions.Any(region => region.InvalidLoop)) warnings.Add("SoundFont loop points fall outside the playable sample; one-shot playback is used for those zones");
            }
            catch (Sf2FormatException ex) { throw new AmpleException("AMP5311", ex.Message, ex); }

            string limiter = Param(r, "limiter", "soft");
            if (limiter is not ("soft" or "off")) throw new AmpleException("AMP5352", "The limiter must be 'soft' or 'off'.");
            // PR06: a per-note `pan` (from the piano roll's note-property extension) also makes the output stereo, same as a pan generator or CC10
            bool notesHavePan = false;
            if (r.Inputs.TryGetValue("notes", out byte[]? panScanData))
            {
                using JsonDocument panScanDoc = JsonDocument.Parse(panScanData);
                foreach (JsonElement scanNote in panScanDoc.RootElement.GetProperty("notes").EnumerateArray())
                    if (scanNote.TryGetProperty("pan", out JsonElement panScanValue) && panScanValue.GetInt32() != 0) { notesHavePan = true; break; }
            }
            // the output is stereo only when the preset has pan generators, the song has pan (controller 10) events, or a note has its own pan; otherwise it stays mono as before
            // the controllers a midi-clip wrote with its notes (modwheel, volume, ..., cc): control changes on every channel the notes play on, next to those of a MIDI file
            List<MidiPerformanceEvent> performance = [.. r.PerformanceEvents ?? []];
            if (r.Inputs.TryGetValue("notes", out byte[]? controlData) && controlData.AsSpan().IndexOf("\"controls\""u8) >= 0)
            {
                using JsonDocument controlDoc = JsonDocument.Parse(controlData);
                if (controlDoc.RootElement.TryGetProperty("controls", out JsonElement clipControls) && clipControls.ValueKind == JsonValueKind.Array)
                {
                    HashSet<int> noteChannels = [];
                    foreach (JsonElement n in controlDoc.RootElement.GetProperty("notes").EnumerateArray()) noteChannels.Add(n.TryGetProperty("channel", out JsonElement nc) ? nc.GetInt32() : channel);
                    if (noteChannels.Count == 0) noteChannels.Add(channel);
                    foreach (JsonElement entry in clipControls.EnumerateArray())
                    {
                        int number = entry.GetProperty("cc").GetInt32();
                        foreach ((int sample, int value) in ClipControls.EventsOf(entry, r.FirstBar, r.SamplesPerBar, r.SampleRate, r.BarCount * r.SamplesPerBar))
                            foreach (int noteChannel in noteChannels) performance.Add(new MidiPerformanceEvent(sample, SmfEventKind.ControlChange, noteChannel, number, value));
                    }

                    performance = [.. performance.OrderBy(e => e.Sample)];
                }
            }

            bool stereo = regions.Any(z => z.PanPermille != 0) || performance.Any(e => e.Kind == SmfEventKind.ControlChange && e.Data1 == 10) || notesHavePan;
            Dictionary<int, int[]> samples = [];   // with the extra bits of 24-bit samples (Sf2Bank.ExtraBits) below the 16
            Dictionary<(int Sample, int Alpha), int[]> smoothed = [];   // a sample low-passed for notes that read it faster than the output rate (see PlaySf2Note)
            MidiTempoPoint[]? tempoTimeline = r.MidiTempoMap is { Count: > 0 } tempos ? TempoTimeline(tempos) : null;
            Dictionary<int, MidiControlLane> controlLanes = [];
            foreach (IGrouping<int, MidiPerformanceEvent> group in performance.Where(e => e.Kind is SmfEventKind.ControlChange or SmfEventKind.PitchBend or SmfEventKind.ChannelPressure or SmfEventKind.PolyphonicPressure).GroupBy(e => e.Channel))
            {
                MidiControlLane lane = new([.. group.OrderBy(e => e.Sample)]);
                lane.Initialize();
                controlLanes[group.Key] = lane;
            }
            List<(int Start, int Duration, int Pitch, int Velocity, int Channel, bool Tied, List<Sf2PlayableRegion> Regions, MidiControlLane? Lane, int Pan, int Cut, int Fine, int Rel, int Port)> pending = [];
            List<(int Start, int End, int Pitch, int Channel, bool Tied)> slideNotes = [];
            List<(int Start, int End, int Pitch, int Channel, int Index)> portNotes = [];
            Dictionary<int, List<(int Start, int End, int Pitch)>> slidePaths = [];
            int tieFrames = TieJoin.FramesOf(r);   // a tied slide piece: within 2 frames in ample 2, the exact frame in ample 1 or with ties ample-legacy-v0.1.32
            if (r.Inputs.TryGetValue("notes", out byte[]? noteData))
            {
                using JsonDocument doc = JsonDocument.Parse(noteData);
                // a note's beat is counted in bars of the song's meter from ample 3 on, of four quarters before (MidiMeter): quarters over `over` per bar
                (long barQuarters, long over) = r.Span is null ? MidiMeter.BarOf(r.Block, r.AmpleVersion, r.BeatsPerBar) : ((long)r.BeatsPerBar, 1);
                foreach (JsonElement note in doc.RootElement.GetProperty("notes").EnumerateArray())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int bar = note.GetProperty("bar").GetInt32();
                    if (!r.ActiveBars.Contains(bar) || bar < r.FirstBar || bar >= r.FirstBar + r.BarCount) continue;
                    int pitch = note.GetProperty("pitch").GetInt32();
                    int velocity = note.TryGetProperty("velocity", out JsonElement v) ? v.GetInt32() : 96;
                    int notePan = note.TryGetProperty("pan", out JsonElement panEl) ? panEl.GetInt32() : 0;
                    int noteCut = note.TryGetProperty("cut", out JsonElement cutEl) ? cutEl.GetInt32() : 100;
                    int noteFine = note.TryGetProperty("fine", out JsonElement fineEl) ? fineEl.GetInt32() : 0;
                    int noteRel = note.TryGetProperty("rel", out JsonElement relEl) ? relEl.GetInt32() : -1;
                    bool slide = note.TryGetProperty("slide", out JsonElement slideEl) && slideEl.ValueKind == JsonValueKind.True;
                    int port = note.TryGetProperty("port", out JsonElement portEl) ? portEl.GetInt32() : 0;
                    if (channel >= 0 && (note.TryGetProperty("channel", out JsonElement sourceChannel) && sourceChannel.GetInt32() != channel || note.TryGetProperty("bank", out JsonElement sourceBank) && sourceBank.GetInt32() != bankNumber || note.TryGetProperty("program", out JsonElement sourceProgram) && sourceProgram.GetInt32() != program)) continue;
                    long beat;
                    long beats;
                    int ppq;
                    if (note.TryGetProperty("tick", out JsonElement tick) && note.TryGetProperty("ticks", out JsonElement ticks) && note.TryGetProperty("ppq", out JsonElement notePpq))
                    {
                        beat = tick.GetInt64(); beats = ticks.GetInt64(); ppq = notePpq.GetInt32();
                        if (ppq < 1 || (ppq > 1_000_000 && r.Span is null) || beat < 0 || beat * over >= barQuarters * ppq || beats < 1 || (beat + beats) * over > barQuarters * ppq)
                        {
                            throw new AmpleException("AMP5502", "The note input has invalid exact MIDI ticks.");
                        }
                    }
                    else
                    {
                        beat = note.TryGetProperty("beat", out JsonElement beatValue) ? Microbeats(beatValue, r) : 0;
                        beats = Microbeats(note.GetProperty("beats"), r);
                        ppq = StructuredMidiNotes.MicrobeatsPerBeat;
                    }
                    // ticks counted in 1/over of a tick, so a bar of 3.5 quarters is a whole number of them
                    long barTicks = checked(barQuarters * ppq), tickStart = checked(((long)(bar - 1) * barTicks) + (beat * over)), tickEnd = checked(tickStart + (beats * over));
                    int start = tempoTimeline is not null
                        ? TempoSample(r, tickStart, over, tempoTimeline)
                        : checked((int)(((long)(bar - r.FirstBar) * r.SamplesPerBar) + (beat * over * r.SamplesPerBar / barTicks)));
                    int duration = tempoTimeline is not null
                        ? Math.Max(1, TempoSample(r, tickEnd, over, tempoTimeline) - start)
                        : Math.Max(1, checked((int)(beats * over * r.SamplesPerBar / barTicks)));
                    int noteChannel = note.TryGetProperty("channel", out JsonElement ch) ? ch.GetInt32() : channel;
                    MidiControlLane? lane = controlLanes.GetValueOrDefault(noteChannel);
                    bool tied = note.TryGetProperty("tie", out JsonElement tie) && tie.ValueKind == JsonValueKind.True;
                    if (slide) { slideNotes.Add((start, start + duration, pitch, noteChannel, tied)); continue; }
                    // a note that goes on over a bar line arrives in two pieces; the second piece continues the first one (it is not struck again)
                    int previous = tied ? pending.FindLastIndex(p => p.Pitch == pitch && p.Channel == noteChannel && TieJoin.Continues(p.Start + p.Duration, start)) : -1;
                    if (previous >= 0)
                    {
                        (int pStart, int pDuration, int pPitch, int pVelocity, int pChannel, bool pTied, List<Sf2PlayableRegion> pRegions, MidiControlLane? pLane, int pPan, int pCut, int pFine, int pRel, int pPort) = pending[previous];
                        pending[previous] = (pStart, pDuration + duration, pPitch, pVelocity, pChannel, pTied, pRegions, pLane, pPan, pCut, pFine, pRel, pPort);
                        continue;
                    }

                    pending.Add((start, duration, pitch, velocity, noteChannel, tied, [.. regions.Where(z => pitch >= z.KeyLo && pitch <= z.KeyHi && velocity >= z.VelocityLo && velocity <= z.VelocityHi)], lane, notePan, noteCut, noteFine, noteRel, port));
                    if (port > 0) portNotes.Add((start, start + Math.Max(1, port * r.SampleRate / 1000), pitch, noteChannel, pending.Count - 1));
                }
            }

            foreach ((int slideStart, int slideEnd, int slidePitch, int slideChannel, bool slideTied) in slideNotes.OrderBy(n => n.Start))
            {
                int previous = Enumerable.Range(0, pending.Count)
                    .Where(i => pending[i].Channel == slideChannel && pending[i].Start <= slideStart && TieJoin.Reaches(pending[i].Start + pending[i].Duration, slideStart, slideTied, tieFrames))
                    .OrderByDescending(i => pending[i].Start).DefaultIfEmpty(-1).First();
                if (previous < 0) { warnings.Add("A slide note has no active voice and is silent."); continue; }
                if (!slidePaths.TryGetValue(previous, out List<(int Start, int End, int Pitch)>? slidePath)) slidePaths[previous] = slidePath = [];
                bool goesOn = slideTied && slidePath.Count > 0 && TieJoin.Continues(slidePath[^1].End, slideStart, tieFrames) && slidePath[^1].Pitch == slidePitch;
                if (goesOn) slidePath[^1] = (slidePath[^1].Start, slideEnd, slidePitch);
                else slidePath.Add((slideStart, slideEnd, slidePitch));
                var baseNote = pending[previous];
                pending[previous] = (baseNote.Start, Math.Max(baseNote.Duration, slideEnd - baseNote.Start), baseNote.Pitch, baseNote.Velocity, baseNote.Channel, baseNote.Tied, baseNote.Regions, baseNote.Lane, baseNote.Pan, baseNote.Cut, baseNote.Fine, baseNote.Rel, baseNote.Port);
            }
            foreach ((int portStart, int portEnd, int portPitch, int portChannel, int portIndex) in portNotes.OrderBy(n => n.Start))
            {
                int previous = Enumerable.Range(0, pending.Count).Where(i => i != portIndex && pending[i].Regions.Count > 0 && pending[i].Channel == portChannel && pending[i].Start < portStart).OrderByDescending(i => pending[i].Start).DefaultIfEmpty(-1).First();
                if (previous < 0) continue;
                if (!slidePaths.TryGetValue(previous, out List<(int Start, int End, int Pitch)>? portPath)) slidePaths[previous] = portPath = [];
                portPath.Add((portStart, portEnd, portPitch));
                var baseNote = pending[previous];
                pending[previous] = (baseNote.Start, Math.Max(baseNote.Duration, portEnd - baseNote.Start), baseNote.Pitch, baseNote.Velocity, baseNote.Channel, baseNote.Tied, baseNote.Regions, baseNote.Lane, baseNote.Pan, baseNote.Cut, baseNote.Fine, baseNote.Rel, baseNote.Port);
                var transitionNote = pending[portIndex];
                pending[portIndex] = (transitionNote.Start, transitionNote.Duration, transitionNote.Pitch, transitionNote.Velocity, transitionNote.Channel, transitionNote.Tied, [], transitionNote.Lane, transitionNote.Pan, transitionNote.Cut, transitionNote.Fine, transitionNote.Rel, transitionNote.Port);
            }
            foreach (List<(int Start, int End, int Pitch)> sortedPath in slidePaths.Values) sortedPath.Sort((a, b) => a.Start.CompareTo(b.Start));

            List<Sf2Note> notes = [];
            for (int i = 0; i < pending.Count; i++)
            {
                var (pStart, pDuration, pPitch, pVelocity, pChannel, _, pRegions, pLane, pPan, pCut, pFine, pRel, _) = pending[i];
                slidePaths.TryGetValue(i, out List<(int Start, int End, int Pitch)>? slidePath);
                foreach (Sf2PlayableRegion region in pRegions)
                {
                    // exclusive class (generator 57): a later note on the same channel with a zone of the same class cuts this one off (the closed hi-hat stops the open one)
                    int chokeAt = int.MaxValue;
                    int exclusive = region.Generators is { } regionGens ? regionGens[57] : 0;
                    if (exclusive != 0)
                    {
                        for (int j = 0; j < pending.Count; j++)
                        {
                            if (j == i || pending[j].Channel != pChannel || pending[j].Start <= pStart || pending[j].Start - pStart >= chokeAt) continue;
                            if (pending[j].Regions.Any(other => other.Generators is { } otherGens && otherGens[57] == exclusive)) chokeAt = pending[j].Start - pStart;
                        }
                    }

                    notes.Add(new Sf2Note(region, pPitch, pVelocity, pStart, pDuration, pLane, pPan, pCut, pFine, pRel, slidePath, chokeAt));
                }
            }
            string level = Param(r, "level", "auto");
            if (level is not ("auto" or "raw")) throw new AmpleException("AMP5351", "The gm level must be 'auto' or 'raw'.");
            bool levelAuto = level != "raw";
            return new Sf2Plan(
                bank, regions, samples, smoothed, notes, checked(r.BarCount * r.SamplesPerBar), stereo, gainQ15, limiter == "soft", levelAuto, r.SampleRate, warnings,
                SampleMath.Of(r));
        }

        // the whole block is one bar in a song with later tempos (RenderClock), so a place may be far
        private static long Microbeats(JsonElement value, RenderRequest r)
        {
            decimal scaled = value.GetDecimal() * StructuredMidiNotes.MicrobeatsPerBeat;
            decimal most = r.Span is null ? int.MaxValue : 1_000_000_000_000m;
            if (scaled != decimal.Truncate(scaled) || scaled < 0 || scaled > most) throw new AmpleException("AMP5502", "The note input is not in exact structured MIDI time.");
            return (long)scaled;
        }

        // tick is counted in 1/over of a MIDI tick (over is 1 in every meter but x/8 and x/16 of ample 3)
        private static int TempoSample(RenderRequest request, long tick, long over, MidiTempoPoint[] tempos)
        {
            int low = 0, high = tempos.Length - 1;
            while (low < high)
            {
                int mid = low + (high - low + 1) / 2;
                if (tempos[mid].Tick * over <= tick) low = mid; else high = mid - 1;
            }
            BigInteger elapsed = (tempos[low].Elapsed * over) + ((BigInteger)(tick - (tempos[low].Tick * over)) * tempos[low].MicrosecondsPerQuarter);
            BigInteger sample = (elapsed * request.SampleRate / ((BigInteger)request.MidiPpq * 1_000_000 * over)) - ((BigInteger)(request.FirstBar - 1) * request.SamplesPerBar);
            return sample <= 0 ? 0 : sample >= (long)request.BarCount * request.SamplesPerBar ? checked(request.BarCount * request.SamplesPerBar) : (int)sample;
        }

    }

    /// <summary>
    /// The round-robin choices of one render: one <see cref="StableRng"/> stream per voice (block seed xor a constant xor a hash of the voice name), never the
    /// humanize stream, so the humanize bytes of existing takes do not change. A new instance starts every stream again, so a render is a function of seed, voice and hit index.
    /// </summary>
    internal sealed class RoundRobins(ulong seed)
    {
        private const ulong Constant = 0x524F554E44524F42UL;
        private readonly Dictionary<string, StableRng> streams = new(StringComparer.Ordinal);

        public int Next(string voice)
        {
            if (!streams.TryGetValue(voice, out StableRng? rng))
            {
                ulong h = 14695981039346656037UL;
                foreach (char c in voice)
                {
                    h = (h ^ c) * 1099511628211UL;
                }

                streams[voice] = rng = new StableRng(seed ^ Constant ^ h);
            }

            return (int)(rng.Next() >> 33);
        }
    }

    /// <summary>
    /// A little human feel for pitched sample instruments: every note starts up to 6 ms early or late and up to 15 % louder or softer at humanize 100.
    /// It has its own stream (seed xor a constant), so round-robin choices and old takes do not change; at humanize 0 nothing is drawn and nothing moves.
    /// </summary>
    internal sealed class Humanizer(ulong seed, int amount, int sampleRate)
    {
        private readonly StableRng rng = new(seed ^ 0x48554D414E495A45UL);

        public bool On => amount > 0;

        public (int Offset, int GainQ15) Next()
        {
            if (amount <= 0) return (0, 32768);
            int jitter = (int)((rng.Next() >> 40) % 2001) - 1000;     // -1000 .. 1000
            int loud = (int)((rng.Next() >> 40) % 2001) - 1000;
            int offset = (int)((long)jitter * amount * sampleRate / 10000 * 6 / 1000 / 1000);
            return (offset, 32768 + (int)((long)loud * amount * 32768 / 10000 * 15 / 100 / 1000));
        }
    }

    private static int Humanize(RenderRequest r) =>   // hundredths of a percent
        Math.Clamp(Ample.Language.Decibels.Hundredths(Param(r, "humanize", string.Empty), 0), 0, 10000);

    /// <summary>A MIDI velocity (1 to 127) on the 0 to 32768 scale of the layers.</summary>
    private static int MidiVelocity(int midi) => midi * 32768 / 127;

    /// <summary>Reads <c>open:hat,pedal;crash:ride</c>: the first voice of a rule is cut by a hit of any voice after the colon.</summary>
    private static Dictionary<string, string[]> ParseChoke(string text)
    {
        Dictionary<string, string[]> rules = new(StringComparer.Ordinal);
        foreach (Ample.Language.DrumChoke.Rule rule in Ample.Language.DrumChoke.Rules(text))
        {
            if (rule.Closers.Length == 0 || rule.Voice.Length == 0)
            {
                throw new AmpleException("AMP5351", $"The choke rule '{rule.Voice}' must look like open:hat,pedal (the voice that is cut, a colon, the voices that cut it; one rule per choke line).");
            }

            rules[rule.Voice] = rule.Closers;
        }

        return rules;
    }

    /// <summary>Reads <c>kick:other-kit/kick2;snare:other-kit/clap</c>: a pattern voice and the sample (folder, a slash, the sample name) that plays instead of the kit's own.</summary>
    internal static Dictionary<string, (string Folder, string Sample)> ParseVoiceMap(string text)
    {
        Dictionary<string, (string Folder, string Sample)> map = new(StringComparer.Ordinal);
        foreach (string rule in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int colon = rule.IndexOf(':', StringComparison.Ordinal);
            string target = colon <= 0 ? string.Empty : rule[(colon + 1)..].Trim().Trim('"');
            int slash = target.LastIndexOf('/');
            if (slash <= 0 || slash == target.Length - 1)
            {
                throw new AmpleException("AMP5351", $"The voice map entry '{rule}' must look like kick:other-kit/kick2 (the voice, a colon, a sample folder, a slash and the sample name; entries separated by ;).");
            }

            map[rule[..colon].Trim().ToLowerInvariant()] = (target[..slash], target[(slash + 1)..].ToLowerInvariant());
        }

        return map;
    }

    /// <summary>The kit folders a drum block names besides its own: the folders of the voice map and the fallback kit.</summary>
    internal static IReadOnlyList<string> ExtraKitFolders(BlockNode block)
    {
        string Value(string name) => block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? string.Empty;
        List<string> folders = [];
        try
        {
            folders.AddRange(ParseVoiceMap(Value("map")).Values.Select(m => m.Folder));
        }
        catch (AmpleException)
        {
            // A bad map is reported by the renderer; it adds no folders to the plan.
        }

        if (Value("fallback").Length > 0)
        {
            folders.Add(Value("fallback"));
        }

        // a built-in kit named in map or fallback is no folder (its table is part of the plan through the kit parameter); the Big Rusty name is its pack folder
        return [.. folders.Select(f => f == DrumKits.Rusty ? DrumKits.RustyFolder : f).Where(f => !DrumKits.IsVoiceKit(f)).Distinct(StringComparer.Ordinal)];
    }

    private static int Velocity(char c) => c switch { 'X' => 32768, 'x' => 26000, 'o' => 14000, >= '1' and <= '9' => 32768 * (c - '0') / 9, _ => 0 };

    /// <summary>The drum kit: one WAV per voice, played on a sixteen-step grid per bar with accents, ghost notes, swing and a little deterministic human feel.</summary>
    /// <summary>One drum hit with the envelope of its set: the hit is played in full, so the envelope runs over its length.</summary>
    private static short[] ShapeHit(short[] sample, IntegerEnvelope envelope)
    {
        short[] shaped = new short[sample.Length];
        for (int frame = 0; frame < sample.Length; frame++) shaped[frame] = FixedAudio.Clip((long)sample[frame] * envelope.Gain(frame, sample.Length) >> 15);
        return shaped;
    }

    private sealed class EnvelopeKeyComparer : IEqualityComparer<(short[] Sample, IntegerEnvelope Envelope)>
    {
        public static readonly EnvelopeKeyComparer Instance = new();
        public bool Equals((short[] Sample, IntegerEnvelope Envelope) x, (short[] Sample, IntegerEnvelope Envelope) y) => ReferenceEquals(x.Sample, y.Sample) && x.Envelope == y.Envelope;
        public int GetHashCode((short[] Sample, IntegerEnvelope Envelope) value) => HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value.Sample), value.Envelope);
    }

    public static ValueTask<IReadOnlyList<RenderOutput>> Drums(RenderRequest r, string folder, SampleSet? given = null)
    {
        KitHits made = KitHitsOf(r, folder, given);
        if (InstrumentOut.Floats(r.Block.Type, r))
        {
            // ample 3: the hits added without a clip, a float take
            byte[] floated = InstrumentOut.Hits(r.BarCount * r.SamplesPerBar, made.Left, made.Right, 0, r.SampleRate, r.Stop);
            RenderOutput floatWarnings = new("warnings", Encoding.UTF8.GetBytes(string.Join('\n', made.Warnings)));
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", floated), floatWarnings, .. made.Chokes]);
        }

        short[] buf = new short[r.BarCount * r.SamplesPerBar];
        ToneHit.AddInto(buf, made.Left, r.Stop);
        RenderOutput warnings = new("warnings", Encoding.UTF8.GetBytes(string.Join('\n', made.Warnings)));
        if (made.Right is { } hits)
        {
            short[] right = new short[buf.Length];
            ToneHit.AddInto(right, hits, r.Stop);
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>(
                [new RenderOutput("audio", StereoWav.Encode(new StereoBuffer(buf, right), r.SampleRate)), warnings, .. made.Chokes]);
        }

        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", Wav.Encode(buf, r.SampleRate)), warnings, .. made.Chokes]);
    }

    /// <summary>The hits of a kit (W21) in the order the take adds them: the left (or only) channel, and the right one when a voice is panned.</summary>
    /// <param name="Left">The hits of the left or only channel.</param>
    /// <param name="Right">The hits of the right channel, or null for a mono take.</param>
    /// <param name="Warnings">The warnings of the kit.</param>
    /// <param name="Chokes">The outputs <c>choke~&lt;group&gt;</c>: the hits of the voices that cut a group (ChokeGroup.Links).</param>
    internal sealed record KitHits(List<ToneHit> Left, List<ToneHit>? Right, List<string> Warnings, List<RenderOutput> Chokes);

    /// <summary>The voices of a drum pattern: a built-in name or voice grids (<c>kick:x...x... snare:....x...</c>).</summary>
    /// <param name="text">The text.</param>
    /// <returns>The voices with their steps and options.</returns>
    /// <exception cref="AmpleException">AMP5351 for a grid that cannot be read.</exception>
    internal static List<(string Voice, IReadOnlyList<DrumStep> Steps, int LevelDb, int Pan, bool Mute, int Swing, int Tune)> ParseVoices(string text)
    {
        string grid = NamedPatterns.TryGetValue(text, out string? named) ? named : text;
        List<(string Voice, IReadOnlyList<DrumStep> Steps, int LevelDb, int Pan, bool Mute, int Swing, int Tune)> voices = [];
        foreach (string part in grid.Split([' ', '|', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = part.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                throw new AmpleException("AMP5351", $"The drum text '{text}' is not a name (beat-A, beat-B) or voice grids like kick:x...x... snare:....x...... (x hit, X accent, o ghost, . rest).");
            }

            string steps = part[(colon + 1)..];
            int levelDb = 0, pan = 0, voiceSwing = -1, voiceTune = 0;
            bool mute = false;
            int at = steps.IndexOf('@', StringComparison.Ordinal);
            if (at >= 0)
            {
                // Options of the voice after an @, separated by commas: m (mute), l<dB> (level, -24 to 12) and p<pan> (-32 left to 32 right), for example kick:x...@l-3,p-20.
                foreach (string option in steps[(at + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (option == "m")
                    {
                        mute = true;
                    }
                    else if (option.Length > 1 && option[0] == 'l' && Ample.Language.Decibels.Hundredths(option[1..], int.MinValue) is int l && l != int.MinValue)
                    {
                        levelDb = Math.Clamp(l, -2400, 1200);   // hundredths of a dB
                    }
                    else if (option.Length > 1 && option[0] == 't' && Ample.Language.Decibels.Hundredths(option[1..], int.MinValue) is int tn && tn != int.MinValue)
                    {
                        voiceTune = Math.Clamp(tn, -2400, 2400);   // hundredths of a semitone
                    }
                    else if (option.Length > 1 && option[0] == 's' && Ample.Language.Decibels.Hundredths(option[1..], -1) is int sw && sw >= 0)
                    {
                        voiceSwing = Math.Clamp(sw, 0, 6000);   // hundredths of a percent
                    }
                    else if (option.Length > 1 && option[0] == 'p' && Ample.Language.Decibels.Hundredths(option[1..], int.MinValue) is int pn && pn != int.MinValue)
                    {
                        pan = Math.Clamp(pn, -(PanTable.Range * 100), (PanTable.Range * 100));   // hundredths
                    }
                    else
                    {
                        throw new AmpleException("AMP5351", $"The option '{option}' of '{part[..colon]}' must be m (mute), l<dB>, p<pan>, s<swing> or t<semitones> "
                            + "(for example kick:x...@l-3,p-20,s30,t-2).");
                    }
                }

                steps = steps[..at];
            }

            IReadOnlyList<DrumStep>? cells = DrumGrid.Parse(steps, out string? gridError);
            if (cells is null)
            {
                throw new AmpleException("AMP5351", $"The grid of '{part[..colon]}' may only hold {DrumGrid.Allowed}: {gridError} (found '{steps}').");
            }

            voices.Add((part[..colon].ToLowerInvariant(), cells, levelDb, pan, mute, voiceSwing, voiceTune));
        }
        return voices;
    }

    /// <summary>The hits of a kit as Build adds them (Build and the streaming twin share them, W21).</summary>
    /// <param name="r">The request (one channel of the files: 0 the mono mix, 1 left, 2 right).</param>
    /// <param name="folder">The kit.</param>
    /// <param name="given">A set made in memory instead of the folder (the voices of drum-voice), or null.</param>
    /// <returns>The hits.</returns>
    internal static KitHits KitHitsOf(RenderRequest r, string folder, SampleSet? given = null)
    {
        SampleSet kit = given ?? Set(r, folder, asDrumKit: true);   // given: a set made in memory (the voices of drum-voice, NT9)
        string pattern = DrumHelpers.PatternOf(r.Block, Param(r, "pattern", "beat-A"), DrumSteps(r), r.BaseBeats);   // NT12: voice lines become grids
        // the named patterns and the section sequence of the block (plan patterns P01); without a song the block plays its pattern on every bar
        DrumSong song = DrumSong.Parse(Param(r, "patterns", string.Empty), Param(r, "song", string.Empty), NamedPatterns.Keys);
        Dictionary<string, List<(string Voice, IReadOnlyList<DrumStep> Steps, int LevelDb, int Pan, bool Mute, int Swing, int Tune)>> parsed = new(StringComparer.Ordinal);
        List<(string Voice, IReadOnlyList<DrumStep> Steps, int LevelDb, int Pan, bool Mute, int Swing, int Tune)> VoicesOf(string name)
        {
            if (parsed.TryGetValue(name, out var found)) return found;
            string text = name == DrumSong.MainName ? pattern : song.Patterns.TryGetValue(name, out string? defined) ? defined : name;
            return parsed[name] = ParseVoices(text);
        }

        _ = VoicesOf(DrumSong.MainName);
        foreach (string defined in song.Patterns.Keys) _ = VoicesOf(defined);   // a wrong grid is reported even when the song does not use it
        IReadOnlyList<string> sequence = song.Expand();

        int swing = Math.Clamp(Ample.Language.Decibels.Hundredths(Param(r, "swing", string.Empty), 0), 0, 6000);   // hundredths of a percent
        int human = Humanize(r);
        int nudge = DrumGrid.Nudge(Param(r, "nudge", string.Empty));
        long? seed = DrumGrid.Seed(Param(r, "seed", string.Empty));
        StableRng rng = new(r.Seed);
        RoundRobins robins = new(r.Seed);
        int stepsPerBar = DrumSteps(r);
        BarGrid grid = new(r, stepsPerBar);
        // The block's own choke parameter is voice-name text, independent of any .sfz kit. An .sfz kit's own
        // group/off_by chokes through each hit's resolved Region (SFZ12: region precision, not kit.ChokeRules'
        // coarser voice-name text, which SfzReader still derives for its own documented wire format but which the
        // mixing pass below no longer consults — a voice with mixed regions, only some of them grouped, no longer
        // has every hit choked just because one of its regions is in a group).
        Dictionary<string, string[]> choke = ParseChoke(Param(r, "choke", string.Empty));
        // the choke sections of the voices (voice open { choke { group hats } }): a group is cut by the hits of the voices of this block that cut it
        // and by the inputs choke~<group>~<block> (the notes of samplers and the hits of other drum blocks, ChokeGroup.Links)
        IReadOnlyDictionary<string, Ample.Language.ChokeGroup.VoiceChoke> voiceChokes = Ample.Language.ChokeGroup.Voices(r.Block);
        if (Ample.Language.ChokeGroup.VoiceProblem(r.Block) is { } voiceProblem) throw new AmpleException("AMP5351", $"{r.Block.Name}: {voiceProblem}");
        if (voiceChokes.Count > 0 && r.Blocks is { } songBlocks
            && songBlocks.Values.Select(b => Ample.Language.ChokeGroup.Loop(r.Block, b)).FirstOrDefault(n => n is not null) is { } loop)
        {
            throw new AmpleException(
                "AMP5351", $"{r.Block.Name}: its voices and the voices of {loop} cut each other's groups; the voices of one group belong in one block.");
        }

        Dictionary<(string, int), short[]> tuned = [];
        Dictionary<(short[] Sample, IntegerEnvelope Envelope), short[]> shaped = new(EnvelopeKeyComparer.Instance);
        List<(int At, string Voice, short[] Sample, int Gain, int Pan, int Polyphony, int Group, int OffBy)> hits = [];

        // Where each pattern voice comes from: a map entry (a sample of another kit), the kit itself, or the fallback kit when the kit lacks the voice (AMP5256).
        List<string> warnings = [.. kit.Warnings];
        Dictionary<string, (string Folder, string Sample)> map = ParseVoiceMap(Param(r, "map", string.Empty));
        string fallback = Param(r, "fallback", string.Empty).Trim().Trim('"');
        Dictionary<string, SampleSet> others = new(StringComparer.Ordinal);
        SampleSet Other(string folderName) => others.TryGetValue(folderName, out SampleSet? found) ? found : others[folderName] = Set(r, folderName, asDrumKit: true);
        // a folder of map or fallback that cannot be found is the owner's rule B as well: a warning that names it, and silence for the lanes that need it (never an error, never another sound)
        HashSet<string> missing = new(StringComparer.Ordinal);
        foreach (string named in map.Values.Select(m => m.Folder).Append(fallback).Where(f => f.Length > 0).Distinct(StringComparer.Ordinal))
        {
            if (SampleSet.IsFound(r.ProjectRoot, r.AmpleRoot, named, r.Blocks)) continue;
            missing.Add(named);
            warnings.Add($"AMP1129: the folder '{named}' is not found; the lanes that need it play silence.");
        }

        IReadOnlyDictionary<string, VoiceOverride> overrides = DrumSections.Of(r.Block);
        Dictionary<string, (SampleSet Set, string Name)?> sources = new(StringComparer.Ordinal);
        bool KnownSource(string value) => SampleSet.IsFound(r.ProjectRoot, r.AmpleRoot, value, r.Blocks);
        (SampleSet Set, string Name)? OverrideSource(string voice, VoiceOverride over)
        {
            string value = over.Source, bare = DrumKitSources.Bare(value);
            // synth:<drum-voice block>.<voice> and synth:<file>.<voice> take a voice of that source; only another name is a synth block played at a note
            int bareDot = bare.LastIndexOf('.');
            bool voiceOfSource = bareDot > 0 && (r.Blocks?.ContainsKey(bare[..bareDot]) == true || DrumVoiceFile.IsPath(bare[..bareDot]));
            if (DrumKitSources.IsSynth(value) && !DrumVoiceFile.IsPath(bare) && r.Blocks?.ContainsKey(bare) != true && !voiceOfSource)
            {
                // a synth block of the song, played at one note for this lane
                int frames = over.LengthMs > 0 ? over.LengthMs * r.SampleRate / 1000 : r.SampleRate / 2;
                if (r.SynthSound?.Invoke(bare, over.Pitch ?? 60, frames) is { } played)
                {
                    return (SampleSet.FromSounds("synth " + bare, new Dictionary<string, VoiceSound> { [voice] = new(played, 0) }), voice);
                }

                warnings.Add($"AMP1129: the kit '{value}' is not found; the lane '{voice}' plays silence.");
                return null;
            }

            string kitValue = value, sample = voice;
            int dot = value.LastIndexOf('.');
            if (DrumKitCatalog.VoiceOf(value) is { } one)
            {
                (kitValue, sample) = one;
            }
            else if (!KnownSource(value) && dot > 0 && KnownSource(value[..dot]))
            {
                (kitValue, sample) = (value[..dot], value[(dot + 1)..].ToLowerInvariant());
            }

            if (!KnownSource(kitValue))
            {
                warnings.Add($"AMP1129: the kit '{value}' is not found; the lane '{voice}' plays silence.");
                return null;
            }

            SampleSet other = Other(kitValue);
            if (!other.Instrument.HasVoice(sample)) other.Need(sample);
            return (other, sample);
        }

        (SampleSet Set, string Name)? SourceOf(string voice)
        {
            if (sources.TryGetValue(voice, out (SampleSet Set, string Name)? known))
            {
                return known;
            }

            if (overrides.TryGetValue(voice, out VoiceOverride? written) && written.Source.Length > 0)
            {
                return sources[voice] = OverrideSource(voice, written);
            }

            (SampleSet Set, string Name)? source;
            if (map.TryGetValue(voice, out (string Folder, string Sample) mapped))
            {
                if (missing.Contains(mapped.Folder)) return sources[voice] = null;
                SampleSet other = Other(mapped.Folder);
                if (!other.Instrument.HasVoice(mapped.Sample))
                {
                    other.Need(mapped.Sample);
                }

                source = (other, mapped.Sample);
            }
            else if (kit.Instrument.HasVoice(voice))
            {
                source = (kit, voice);
            }
            else if (fallback.Length > 0 && !missing.Contains(fallback) && Other(fallback).Instrument.HasVoice(voice))
            {
                warnings.Add($"AMP5256: voice '{voice}' is not in kit '{kit.Folder}'; using '{fallback}'.");
                source = (Other(fallback), voice);
            }
            else if (fallback.Length > 0 && missing.Contains(fallback))
            {
                source = null;   // the kit lacks the voice and its fallback is not there
            }
            else
            {
                kit.Need(voice);
                source = (kit, voice);
            }

            return sources[voice] = source;
        }

        Dictionary<string, int> barsPlayed = new(StringComparer.Ordinal);
        IReadOnlyList<Ample.Language.ClipPlace>? places = Ample.Language.ClipPlaces.Of(r.Block);
        // a range build goes through the bars of the block before the range too (see the built-in drums): the round robin, the humanize and the place in a long grid are the full build's
        int firstSample = grid.First, longest = 0;
        foreach (int bar in grid.Bars(before: true))   // one bar after the range as well: a hit of it may start early (humanize, nudge)
        {
            int inBar = grid.Count(bar);   // as many as stepsPerBar, but for a bar of another meter
            int own = Ample.Language.ClipPlaces.SourceBar(places, bar);   // placements restart: the song and a long grid begin again at every placement
            if (places is not null && own == 1) barsPlayed.Clear();
            string barName = DrumSong.NameAtBar(sequence, (own == 0 ? bar : own) - 1);
            if (song.IsRest(barName)) continue;
            List<(string Voice, IReadOnlyList<DrumStep> Steps, int LevelDb, int Pan, bool Mute, int Swing, int Tune)> barVoices = VoicesOf(barName);
            // a grid longer than a bar goes on over the next bars (32 steps are two bars): the bars this pattern has played so far say where it is
            int played = barsPlayed.GetValueOrDefault(barName);
            barsPlayed[barName] = played + 1;
            foreach ((string voice, IReadOnlyList<DrumStep> steps, int levelDb, int pan, bool mute, int ownSwing, int voiceTune) in barVoices)
            {
                if (mute)
                {
                    continue;
                }

                if (SourceOf(voice) is not { } found)
                {
                    continue;
                }

                (SampleSet source, string sourceName) = found;
                longest = Math.Max(longest, steps.Count);
                ulong? chanceKey = null;
                overrides.TryGetValue(voice, out VoiceOverride? section);
                int hitLevel = levelDb + (section?.GainCentiDb ?? 0), hitPan = pan != 0 ? pan : section?.Pan ?? 0;

                for (int s = 0; s < inBar; s++)
                {
                    int stepLength = grid.Length(bar, s);
                    DrumStep cell = steps[(steps.Count <= stepsPerBar ? s : (played * stepsPerBar) + s) % steps.Count];
                    if (cell.IsRest || cell.Level == '0')
                    {
                        continue;
                    }

                    // NT11: a hit with a chance plays when the one keep-or-drop rule says so (the same key and step as the built-in sound)
                    if (cell.Chance > 0 && !DrumGrid.Plays(chanceKey ??= DrumGrid.VoiceKey(seed, r.Seed, voice), ((long)(bar - 1) * stepsPerBar) + s, cell.Chance))
                    {
                        continue;
                    }

                    int at = grid.At(bar, s) + (int)Swing.Offset(stepLength, s, ownSwing >= 0 ? ownSwing : swing)
                        + DrumGrid.NudgeOffset(stepLength, cell.Nudge, nudge);
                    int velocity = Velocity(cell.Level);
                    if (human > 0)
                    {
                        long jitter = (long)((rng.Next() >> 40) % 2001) - 1000;                               // -1000 .. 1000
                        velocity = (int)Math.Clamp(velocity + ((long)velocity * jitter * human / 50_000_000), 2000, 32768);  // up to 20 % louder or softer at humanize 100
                        at += (int)((((long)((rng.Next() >> 40) % 1001)) - 500) * human * r.SampleRate / 1_000_000_000);  // up to 5 ms early or late at humanize 100
                    }

                    // NT11: a flam adds a soft grace hit a quarter step before; a roll is the one ratchet rule of the note pipelines on the frames of the step
                    List<(int At, int Velocity)> pieces = [];
                    if (cell.Flam) pieces.Add((Math.Max(firstSample, at - (stepLength / 4)), Math.Max(1, velocity * 2 / 5)));
                    if (cell.Roll > 1)
                    {
                        IReadOnlyList<PipeNote> roll = NotePipeline.Ratchet(new PipeNote(at, stepLength, 60, 100, string.Empty, string.Empty), cell.Roll, cell.RollStep);
                        pieces.AddRange(roll.Select(p => ((int)p.At, (int)Math.Max(1L, (long)velocity * p.Vel / 100))));
                    }
                    else pieces.Add((at, velocity));
                    foreach ((int pieceAt, int pieceVelocity) in pieces)
                    {
                        // a file named like a note (c0.wav) is a pitched region, not a drum voice: a lane of that name plays the file as it is
                        Region region = RegionResolver.PickVoice(source.Instrument, sourceName, pieceVelocity, robins.Next(voice))
                            ?? source.Instrument.Regions.FirstOrDefault(x => !x.IsRelease && x.Name == sourceName)
                            ?? throw new AmpleException("AMP5350", $"The lane '{voice}' has no sound in the kit '{source.Folder}'. The kit has: {string.Join(", ", source.Files.Keys)}.");
                        short[] sample = region.Sample.Samples;
                        int shift = voiceTune - region.Tune;   // cents       // the tune of the set moves the sample down, the tune of the voice moves it up or down on top of that
                        if (shift != 0 && !tuned.TryGetValue((region.Sample.Name, shift), out sample!))
                        {
                            sample = tuned[(region.Sample.Name, shift)] = SampleSet.ShiftCents(region.Sample.Samples, shift);
                        }

                        // the set's envelope (set.json) shapes a one-shot hit: attack, decay to the sustain level over the sample, the release at its end (a loop never applies to a hit)
                        if (region.Envelope is { } hitEnvelope)
                        {
                            if (!shaped.TryGetValue((sample, hitEnvelope), out short[]? shapedSample)) shapedSample = shaped[(sample, hitEnvelope)] = ShapeHit(sample, hitEnvelope);
                            sample = shapedSample;
                        }

                        long hitGain = (long)(pieceVelocity * 3 / 4) * region.GainQ15 >> 15;
                        if (hitLevel != 0)
                        {
                            hitGain = hitGain * FixedAudio.GainFromCentiDb(hitLevel) >> 15;
                        }

                        hits.Add((pieceAt, voice, sample, (int)hitGain, hitPan, region.Polyphony, region.Group, region.OffBy));
                    }
                }
            }
        }

        hits.RemoveAll(h => h.At >= r.BarCount * r.SamplesPerBar);   // the hits of the bar after the range that start after it
        // Collect first, then mix: a closing hit (choke rule) cuts the sounding hits of the choked voices with a short fade. Hits are mixed in the order they were made.
        (int At, string Voice, short[] Sample, int Gain, int Pan, int Polyphony, int Group, int OffBy, int Id)[] byTime = [.. hits.Select((h, i) => (h.At, h.Voice, h.Sample, h.Gain, h.Pan, h.Polyphony, h.Group, h.OffBy, Id: i)).OrderBy(h => h.At).ThenBy(h => h.Id)];
        // SFZ12: polyphony/note_polyphony caps how many hits of one voice may sound at once - first-come-first-served,
        // a bounded voice-steal rather than true live-performance stealing (there is no "newest wins" here, since this
        // renders an already-fixed pattern, not a live stream). A voice with no limit (the common case) is never checked.
        HashSet<int> polyphonySkip = [];
        Dictionary<string, List<int>> activeEndsByVoice = [];
        foreach ((int at, string voice, short[] sample, _, _, int polyphony, _, _, int id) in byTime)
        {
            if (polyphony <= 0)
            {
                continue;
            }

            if (!activeEndsByVoice.TryGetValue(voice, out List<int>? ends))
            {
                activeEndsByVoice[voice] = ends = [];
            }

            ends.RemoveAll(end => end <= at);
            if (ends.Count >= polyphony)
            {
                polyphonySkip.Add(id);
                continue;
            }

            ends.Add(at + sample.Length);
        }

        // SFZ03: an .sfz kit's own off_time overrides the fixed ~7 ms choke fade for the whole block.
        // choke-fade, when written, wins over both (rounded to the nearest frame, half to even, as the browser twin)
        if (!Ample.Language.DrumChoke.TryFade(Param(r, "choke-fade", string.Empty), out double? fadeMs, out string? fadeError))
        {
            throw new AmpleException("AMP5351", $"{r.Block.Name}: {fadeError}");
        }

        int fade = fadeMs is { } writtenFade ? (int)Math.Round(writtenFade * r.SampleRate / 1000.0)
            : kit.ChokeFadeMs is { } chokeFadeMs ? Math.Max(1, chokeFadeMs) * r.SampleRate / 1000 : r.SampleRate * 7 / 1000;
        Dictionary<string, long[]> groupCuts = GroupCuts(r, voiceChokes, [.. byTime.Where(h => !polyphonySkip.Contains(h.Id)).Select(h => (h.At, h.Voice))]);
        bool stereo = hits.Any(h => h.Pan != 0);
        List<ToneHit> left = [];
        List<ToneHit>? right = stereo ? [] : null;
        for (int hitId = 0; hitId < hits.Count; hitId++)
        {
            if (polyphonySkip.Contains(hitId))
            {
                continue;
            }

            (int at, string voice, short[] sample, int gain, int pan, _, int group, _) = hits[hitId];
            int length = sample.Length;
            int cut = -1;
            choke.TryGetValue(voice, out string[]? closers);
            // a voice that names itself (crash:crash) is cut by its own next hit; hits that start together never cut each other
            voiceChokes.TryGetValue(voice, out Ample.Language.ChokeGroup.VoiceChoke? voiceChoke);
            bool selfCut = (closers is not null && Array.IndexOf(closers, voice) >= 0) || voiceChoke?.Self == true;
            foreach ((int otherAt, string otherVoice, _, _, _, _, _, int otherOffBy, _) in byTime)
            {
                bool same = otherVoice == voice;
                if (otherAt < at || otherAt >= at + sample.Length || (same && (!selfCut || otherAt == at)))
                {
                    continue;
                }

                // The block's own choke parameter (or SFZ03's voice-name choke rules) cuts by voice name; this region's
                // own SFZ off_by, read at region precision (SFZ12), cuts only when the sounding hit's own resolved
                // region is actually in the group its off_by closes - two regions sharing a voice name (for example a
                // soft, unchoked articulation layered with a choked one) no longer choke each other just because they
                // share a voice.
                // a later hit of the same voice only gets here when the voice cuts itself (crash:crash, or self on in its choke section)
                bool voiceNameChoke = same || (closers is not null && Array.IndexOf(closers, otherVoice) >= 0);
                bool regionChoke = !same && group != 0 && otherOffBy == group;
                if (voiceNameChoke || regionChoke)
                {
                    cut = otherAt - at;
                    break;
                }
            }

            if (voiceChoke is { Group.Length: > 0 } && groupCuts.TryGetValue(voiceChoke.Group, out long[]? times))
            {
                // the first cut of the group strictly after the hit's start (hits that start together never cut each other)
                int next = Array.BinarySearch(times, (long)at);
                next = next >= 0 ? next + 1 : ~next;
                if (next < times.Length && times[next] - at < length && (cut < 0 || times[next] - at < cut)) cut = (int)(times[next] - at);
            }

            int hitLength = cut >= 0 ? cut : length, hitFade = cut >= 0 ? Math.Min(fade, cut) : 0;
            if (at + hitLength <= 0) continue;   // a hit of the bars before the range that has rung out before it starts
            if (stereo)
            {
                left.Add(new MixHit(at, sample, (int)((long)gain * PanTable.LeftGainCenti(pan) >> 15), hitLength, hitFade, 0));
                right!.Add(new MixHit(at, sample, (int)((long)gain * PanTable.RightGainCenti(pan) >> 15), hitLength, hitFade, 0));
            }
            else
            {
                left.Add(new MixHit(at, sample, gain, hitLength, hitFade, 0));
            }
        }

        if (grid.Cut(longest) is { } gridCut) warnings.Add(gridCut);
        return new KitHits(left, right, warnings, ChokeTimes.Outputs(r, byTime.Where(h => !polyphonySkip.Contains(h.Id)).Select(h => (h.At, h.Voice))));
    }

    // the times (frames from the start of the render) that cut each group a voice of the block is in: the hits of the voices of the block that cut it
    // and the inputs choke~<group>~<block>, sorted and distinct
    private static Dictionary<string, long[]> GroupCuts(
        RenderRequest r, IReadOnlyDictionary<string, Ample.Language.ChokeGroup.VoiceChoke> voiceChokes, List<(int At, string Voice)> hits)
    {
        Dictionary<string, long[]> cuts = new(StringComparer.Ordinal);
        foreach (string group in voiceChokes.Values.Select(v => v.Group).Where(g => g.Length > 0).Distinct(StringComparer.Ordinal))
        {
            List<long> times = [.. hits.Where(h => voiceChokes.TryGetValue(h.Voice, out var v) && v.Cuts == group).Select(h => (long)h.At)];
            foreach (KeyValuePair<string, byte[]> input in r.Inputs.Where(i => Ample.Language.ChokeGroup.GroupOfInput(i.Key) == group).OrderBy(i => i.Key, StringComparer.Ordinal))
            {
                times.AddRange(ChokeTimes.Read(r, input.Value, before: true));
                if (times.Count > ChokeTimes.MaxNotes) throw new AmpleException("AMP5351", $"{r.Block.Name}: more than {ChokeTimes.MaxNotes} choke notes");
            }

            if (times.Count > 0) cuts[group] = [.. times.Distinct().Order()];
        }

        return cuts;
    }

    /// <summary>
    /// A live note of keys, a bass set or the guitar (W21): the note as the block plays one (a bass an octave down), held for eight seconds or until it is
    /// let go (the stream fades it), at the block's gain; the release sample of a set is not played live. Made off the audio thread.
    /// </summary>
    /// <param name="r">The request (one channel of the files).</param>
    /// <param name="folder">The set.</param>
    /// <returns>The maker of a live note (pitch, velocity, how many came before).</returns>
    internal static Func<int, int, ulong, ToneHit?> LiveSet(RenderRequest r, string folder)
    {
        Instrument notes = Pitched(Set(r, folder), folder);
        int gain = FixedAudio.GainFromCentiDb(Math.Max(-2400, Ample.Language.Decibels.Hundredths(Param(r, "gain", string.Empty), 0)));
        int down = r.Block.Type == "bass" ? 12 : 0;
        Dictionary<(string, int), short[]> shifted = [];
        int held = r.SampleRate * 8;
        return (pitch, velocity, count) =>
        {
            int amp = r.Block.Type switch
            {
                "bass" => (int)((long)gain * 20000 / 32768 * velocity / 96),
                "guitar" => (int)((long)MidiVelocity(velocity) * gain / 32768 * 11 / 25),
                _ => (int)((long)gain * 11000 / 32768 * velocity / 96),
            };
            int played = Math.Clamp(pitch - down, 0, 127);
            HitSink sink = new(null);
            lock (shifted)
            {
                int counter = (int)(count % int.MaxValue);
                if (notes.NeedsPerFrameModulation)
                {
                    PlayExpressiveNote(sink, notes, played, MidiVelocity(velocity), counter, 0, held, amp, r, NeutralExpression(0, held, played, velocity), []);
                }
                else
                {
                    PlayNote(sink, notes, shifted, played, MidiVelocity(velocity), counter, 0, held, amp, r.SampleRate);
                }
            }

            return sink.Hits.Count > 0 ? sink.Hits[0] : null;
        };
    }

    /// <summary>A live hit of a kit (W21): a General MIDI drum note as the kit's voice (the built-in drums' map), at the velocity, from its start.</summary>
    /// <param name="r">The request (one channel of the files).</param>
    /// <param name="folder">The kit.</param>
    /// <param name="given">A set made in memory instead of the folder (a built-in kit of voices: a drum note it has no voice for plays the voice it means), or null.</param>
    /// <returns>The maker of a live hit (pitch, velocity, how many came before), or null when the kit cannot be read.</returns>
    internal static Func<int, int, ulong, ToneHit?> LiveKit(RenderRequest r, string folder, SampleSet? given = null)
    {
        SampleSet kit = given ?? Set(r, folder, asDrumKit: true);
        return (pitch, velocity, count) =>
        {
            string voice = BuiltInRenderers.LiveDrumVoice(pitch);
            if (given is not null && !kit.Instrument.HasVoice(voice)) voice = DrumKits.Classify(voice);   // a built-in kit: a note it has no voice for plays the voice it means
            if (!kit.Instrument.HasVoice(voice)) return null;
            Region region = RegionResolver.PickVoice(kit.Instrument, voice, velocity * 32768 / 127, (int)(count % int.MaxValue))!;
            long gain = (long)(velocity * 32768 / 127 * 3 / 4) * region.GainQ15 >> 15;
            short[] sample = region.Tune == 0 ? region.Sample.Samples : SampleSet.ShiftCents(region.Sample.Samples, -region.Tune);
            return new MixHit(0, sample, (int)gain, sample.Length, 0, pitch);
        };
    }

    /// <summary>The choke groups of the regions a kit plays its voices with, and the choke fade of the kit (an SFZ kit has both).</summary>
    /// <param name="r">The request.</param>
    /// <param name="folder">The kit.</param>
    /// <returns>The group a voice at a velocity (1 to 127) is in and the one it closes; the fade in ms or null; the voices of the kit.</returns>
    internal static (Func<string, int, (int Group, int OffBy)> Of, int? FadeMs, IReadOnlyList<string> Voices) KitGroups(RenderRequest r, string folder)
    {
        SampleSet kit = Set(r, folder, asDrumKit: true);
        string[] voices = [.. kit.Instrument.Regions.Where(x => x.Root < 0 && !x.IsRelease).Select(x => x.Name).Distinct(StringComparer.Ordinal)];
        return (Of, kit.ChokeFadeMs, voices);

        (int Group, int OffBy) Of(string voice, int velocity) =>
            RegionResolver.PickVoice(kit.Instrument, voice, velocity * 32768 / 127, 0) is { } region ? (region.Group, region.OffBy) : (0, 0);
    }

    internal static Instrument Pitched(SampleSet set, string folder) => set.Instrument.HasPitched ? set.Instrument : throw new AmpleException("AMP5350", $"The sample folder '{folder}' has no files named by note (like c4.wav, f#3.wav, eb2.wav).");

    internal static void PlayNote(
        short[] buf, Instrument instrument, Dictionary<(string, int), short[]> shifted, int midi, int velocity, int counter, int start, int length, int amp,
        int sampleRate, bool legato = false) =>
        PlayNote(new HitSink(buf), instrument, shifted, midi, velocity, counter, start, length, amp, sampleRate, legato);

    /// <summary>
    /// Where the hits of the sample-set player go (W21): straight into a take (Build, one note after the other, so a note's arrays live no longer than the
    /// note), or into a list (the streaming twin, which adds the same hits at each frame in the same order).
    /// </summary>
    /// <param name="buffer">The take, or null to keep the hits.</param>
    /// <param name="sum">A float-mode sum (ample 3): the hits are added without a clip, at the 16-bit scale; the take is then null.</param>
    /// <param name="stop">Stops the render: looked at before a hit and within a long one.</param>
    internal sealed class HitSink(short[]? buffer, double[]? sum = null, CancellationToken stop = default)
    {
        /// <summary>Gets the hits kept (only without a take).</summary>
        public List<ToneHit> Hits { get; } = [];

        /// <summary>Adds a hit: into the take at once, or to the list.</summary>
        /// <param name="hit">The hit.</param>
        public void Add(ToneHit hit)
        {
            stop.ThrowIfCancellationRequested();
            if (sum is not null) ToneHit.AddInto(sum, hit, stop);
            else if (buffer is null) Hits.Add(hit);
            else ToneHit.AddInto(buffer, hit, stop);
        }
    }

    /// <summary>One note of the sample-set player as its hits (the note, then its release sample), in the order Build adds them (W21).</summary>
    internal static void PlayNote(
        HitSink sink, Instrument instrument, Dictionary<(string, int), short[]> shifted, int midi, int velocity, int counter, int start, int length, int amp,
        int sampleRate, bool legato = false)
    {
        int inputAmp = amp;
        Region region = RegionResolver.Pick(instrument, midi, velocity, counter, legato)!;
        int shift = ((midi - region.Root) * 100) - region.Tune;   // cents
        amp = (int)((long)amp * region.GainQ15 >> 15);
        if (region.VelCurve is { } curve) amp = (int)((long)amp * curve[Math.Clamp(velocity * 127 / 32768, 0, 127)] >> 15);
        amp = (int)((long)amp * XfadeGainQ15(region, velocity) >> 15);

        // S08: with a loop or a region envelope, the needed output can run longer than the raw sample, and the
        // resulting bytes depend on the note length, so neither can use the plain per-(name,shift) cache; a
        // velocity-tracked cutoff (fil_veltrack) makes the filtered bytes depend on velocity too, same reason.
        bool special = region.LoopMode == "sustain" || region.Envelope is not null || region.FilterVelTrackCents != 0;
        int neededFrames = region.Envelope is { } withTail ? withTail.TotalLength(length) : length;
        short[] sample;
        if (special)
        {
            short[] preShift = region.FilterCutoffHz > 0 ? ApplyFilter(region.Sample.Samples, EffectiveCutoffHz(region, velocity), region.FilterPoles, sampleRate, region.ResonanceDb) : region.Sample.Samples;
            preShift = Loop(region, preShift, shift, neededFrames);
            sample = SampleSet.ShiftCents(preShift, shift);
        }
        else if (region.FilterCutoffHz > 0)
        {
            sample = SampleSet.ShiftCents(ApplyFilter(region.Sample.Samples, region.FilterCutoffHz, region.FilterPoles, sampleRate, region.ResonanceDb), shift);
        }
        else if (!shifted.TryGetValue((region.Sample.Name, shift), out sample!))
        {
            sample = shifted[(region.Sample.Name, shift)] = SampleSet.ShiftCents(region.Sample.Samples, shift);
        }

        if (region.Envelope is { } env)
        {
            int n = Math.Min(sample.Length, neededFrames);
            short[] shaped = new short[n];
            for (int i = 0; i < n; i++)
            {
                shaped[i] = FixedAudio.Clip((long)sample[i] * env.Gain(i, length) >> 15);
            }

            sink.Add(new MixHit(start, shaped, amp, n, 0, midi));
        }
        else
        {
            sink.Add(new MixHit(start, sample, amp, length, Math.Min(sampleRate * 12 / 100, length), midi));
        }

        // S08: a release-triggered companion (<name>_rel.wav, or SFZ trigger=release) plays at note-off, from the
        // same velocity/round-robin stream, independent of the main hit's own fade/loop/envelope shaping above.
        if (RegionResolver.PickRelease(instrument, midi, velocity, counter) is { } release)
        {
            short[] relSample = SampleSet.ShiftCents(release.Sample.Samples, ((midi - release.Root) * 100) - release.Tune);
            int relAmp = (int)((long)inputAmp * release.GainQ15 >> 15);
            sink.Add(new MixHit(start + length, relSample, relAmp, relSample.Length, Math.Min(sampleRate * 12 / 100, relSample.Length), midi));
        }
    }

    /// <summary>S08: extends <paramref name="preShiftSource"/> (pre pitch-shift, at the sample's own recorded rate) with <see cref="LoopPlayer"/> when the
    /// region has a sustain loop and the output needs more frames than the raw recording has; unchanged bytes (the same array) otherwise. Sized generously
    /// from the semitone shift's pitch ratio so the post-shift result has at least <paramref name="neededOutputFrames"/> frames.</summary>
    private static short[] Loop(Region region, short[] preShiftSource, int shift, int neededOutputFrames)
    {
        if (region.LoopMode != "sustain")
        {
            return preShiftSource;
        }

        long ratioQ16 = SampleSet.RatioQ16OfCents(shift);
        int neededSourceFrames = (int)(((long)neededOutputFrames * ratioQ16 >> 16) + 2);
        if (neededSourceFrames <= preShiftSource.Length)
        {
            return preShiftSource;
        }

        LoopPlayer player = new(preShiftSource, region.LoopStart, region.LoopEnd, region.LoopCrossfade);
        short[] extended = new short[neededSourceFrames];
        player.Fill(extended, 0);
        return extended;
    }

    /// <summary>SFZ08: the cutoff a note actually plays at, after <c>fil_veltrack</c> (cents at max velocity, relative to velocity 0) moves it; the plain <c>FilterCutoffHz</c> when there is no tracking (the common case).</summary>
    private static int EffectiveCutoffHz(Region region, int velocity)
    {
        if (region.FilterVelTrackCents == 0)
        {
            return region.FilterCutoffHz;
        }

        long cents = (long)region.FilterVelTrackCents * Math.Clamp(velocity, 0, 32768) / 32768;
        return Math.Max(1, (int)((long)region.FilterCutoffHz * InstrumentMath.CentsToRatioQ16(cents) >> 16));
    }

    /// <summary>
    /// SFZ12: <c>xfin_lovel</c>/<c>xfin_hivel</c>/<c>xfout_lovel</c>/<c>xfout_hivel</c> as a one-sided gain taper on the one region
    /// <see cref="RegionResolver.Choose"/> already picked by its hard <c>VelLo</c>/<c>VelHi</c> range — a real, audible smoothing of
    /// that region's own edges, not the full spec behaviour (two neighbouring regions sounding together, weighted oppositely): that
    /// would need the resolver to return more than one region, a bigger change than this chunk makes. Q15, 32768 = no taper.
    /// </summary>
    private static int XfadeGainQ15(Region region, int velocity)
    {
        int gain = 32768;
        if (region.XfinLoVel >= 0 && region.XfinHiVel > region.XfinLoVel)
        {
            gain = velocity <= region.XfinLoVel ? 0
                 : velocity >= region.XfinHiVel ? 32768
                 : (int)((long)(velocity - region.XfinLoVel) * 32768 / (region.XfinHiVel - region.XfinLoVel));
        }

        if (region.XfoutLoVel >= 0 && region.XfoutHiVel > region.XfoutLoVel)
        {
            int outGain = velocity >= region.XfoutHiVel ? 0
                        : velocity <= region.XfoutLoVel ? 32768
                        : (int)((long)(region.XfoutHiVel - velocity) * 32768 / (region.XfoutHiVel - region.XfoutLoVel));
            gain = Math.Min(gain, outGain);
        }

        return gain;
    }

    /// <summary>SFZ08: a static low-pass (SFZ <c>cutoff</c>/<c>fil_type lpf_1p</c>/<c>lpf_2p</c>), reusing the existing integer one-pole filter (<see cref="AudioEffects.LowPass"/>) instead of new filter DSP. No caching (the cutoff is per region, not per sample file): correctness over render speed for this first cut.
    /// <paramref name="resonanceDb"/> (SFZ <c>resonance</c>) is an approximation - a gain bump in the band just below the cutoff (the difference
    /// between the cutoff lowpass and a lower one, the same band-carving technique the <c>eq</c> block's "mid" already uses), not a true resonant
    /// pole with the classic self-oscillating peak; see docs/samples.md "SFZ sets".</summary>
    private static short[] ApplyFilter(short[] samples, int cutoffHz, int poles, int sampleRate, int resonanceDb = 0)
    {
        int[] x = [.. samples.Select(s => (int)s)];
        int[] y = AudioEffects.LowPass(x, cutoffHz, sampleRate);
        if (poles >= 2)
        {
            y = AudioEffects.LowPass(y, cutoffHz, sampleRate);
        }

        if (resonanceDb > 0)
        {
            int belowHz = Math.Clamp(cutoffHz * 2 / 3, 20, cutoffHz);
            int[] below = AudioEffects.LowPass(x, belowHz, sampleRate);
            long boostQ15 = FixedAudio.GainFromDbWide(Math.Clamp(resonanceDb, 0, FixedAudio.WideMaxDb)) - 32768;
            for (int i = 0; i < y.Length; i++)
            {
                y[i] = FixedAudio.Clip(y[i] + ((y[i] - below[i]) * boostQ15 >> 15));
            }
        }

        return [.. y.Select(v => FixedAudio.Clip(v))];
    }

    /// <summary>One note of the sample-set player with its expression (pan, fine, release, cut, a slide, a pitch LFO, a filter envelope) as its hits (W21).</summary>
    internal static void PlayExpressiveNote(
        HitSink sink, Instrument instrument, int pitch, int velocity, int counter, int start, int held, int amp, RenderRequest request,
        SampleNoteExpression expression, IReadOnlyList<(int Start, int End, int Pitch)> path, bool legato = false)
    {
        int inputAmp = amp;
        Region region = RegionResolver.Pick(instrument, pitch, velocity, counter, legato)!;
        // SFZ08 fileg_*: a time-varying cutoff cannot be pre-baked into the sample buffer the way a static one is
        // (ApplyFilter below) - it needs a fresh coefficient every frame, done inline in the loop instead.
        bool hasFilterEnvelope = region.FilterEnvelope is not null;
        short[] source = region.FilterCutoffHz > 0 && !hasFilterEnvelope ? ApplyFilter(region.Sample.Samples, EffectiveCutoffHz(region, velocity), region.FilterPoles, request.SampleRate, region.ResonanceDb) : region.Sample.Samples;
        int filterEnvelopeBaseHz = EffectiveCutoffHz(region, velocity);
        // S08: a region envelope applies only when the note itself does not already carry an explicit release (expression.Rel >= 0 always wins - a
        // per-note override is more specific than the sample's own authored envelope); unchanged (today's fixed hold+linear-release) otherwise.
        IntegerEnvelope? regionEnvelope = expression.Rel < 0 ? region.Envelope : null;
        int release = expression.Rel < 0 ? request.SampleRate * 12 / 100 : Math.Max(1, expression.Rel * request.SampleRate / 1000);
        int tail = regionEnvelope is { } re ? re.TotalLength(held) : Math.Max(1, held + release);
        LoopPlayer? loop = region.LoopMode == "sustain" ? new LoopPlayer(source, region.LoopStart, region.LoopEnd, region.LoopCrossfade) : null;
        int pan = Math.Clamp(expression.Pan, -100, 100) * PanTable.Range / 100;
        if (expression.Pan != 0 && request.Probe is { } probe) probe.Seen = true;
        int panGain = request.SampleChannel == 2 ? PanTable.RightGain(pan) : PanTable.LeftGain(pan);
        amp = (int)((long)amp * region.GainQ15 >> 15);
        if (region.VelCurve is { } curve) amp = (int)((long)amp * curve[Math.Clamp(velocity * 127 / 32768, 0, 127)] >> 15);
        amp = (int)((long)amp * XfadeGainQ15(region, velocity) >> 15);
        if (expression.Pan != 0) amp = (int)((long)amp * panGain >> 15);
        int alpha = Math.Clamp(expression.Cut * 32767 / 100, 128, 32767);
        int rate = request.SampleRate;
        ExpressiveVoice voice = new(source, loop, region, filterEnvelopeBaseHz, alpha, amp, held, release, regionEnvelope, rate, expression.Fine, path);
        sink.Add(new ExpressiveHit(start, tail, pitch, voice));

        // S08: a release-triggered companion (<name>_rel.wav, or SFZ trigger=release) plays at note-off.
        if (RegionResolver.PickRelease(instrument, pitch, velocity, counter) is { } releaseRegion)
        {
            short[] relSample = SampleSet.ShiftCents(releaseRegion.Sample.Samples, ((pitch - releaseRegion.Root) * 100) - releaseRegion.Tune);
            int relAmp = (int)((long)inputAmp * releaseRegion.GainQ15 >> 15);
            sink.Add(new MixHit(start + held, relSample, relAmp, relSample.Length, Math.Min(request.SampleRate * 12 / 100, relSample.Length), pitch));
        }
    }

    /// <summary>What an expressive note plays (W21): the source or its loop, the region, the filters, the level, the release and the slide path.</summary>
    internal sealed record ExpressiveVoice(
        short[] Source, LoopPlayer? Loop, Region Region, int FilterEnvelopeBaseHz, int Alpha, int Amp, int Held, int Release, IntegerEnvelope? RegionEnvelope,
        int Rate, int Fine, IReadOnlyList<(int Start, int End, int Pitch)> Path);

    /// <summary>
    /// One expressive note of the sample-set player, a frame at a time (W21): the source read at a moving phase (fine, slide, pitch LFO), the filter
    /// envelope, the one-pole cut, the envelope and the level. Build and the streaming twin step the same code; once the source is played out (without a
    /// loop) the note gives 0, which adds nothing, as Build stopped there.
    /// </summary>
    internal sealed class ExpressiveHit(long start, int tail, int pitch, ExpressiveVoice v) : ToneHit(start, tail, pitch)
    {
        private long phase;
        private long filtered;
        private long pole1;
        private long pole2;
        private double wideFiltered;
        private double widePole1;
        private double widePole2;
        private bool ended;

        protected override int Sample(int frame)
        {
            if (ended || (v.Loop is null && phase >> 16 >= v.Source.Length - 1))
            {
                ended = true;
                return 0;
            }

            Region region = v.Region;
            int index = (int)(phase >> 16);
            int fraction = (int)(phase & 65535);
            long value = v.Loop is { } lp
                ? ((long)lp.At(index) * (65536 - fraction) + (long)lp.At(index + 1) * fraction) >> 16
                : ((long)v.Source[index] * (65536 - fraction) + (long)v.Source[index + 1] * fraction) >> 16;
            if (region.FilterEnvelope is { } filterEnvelope)
            {
                long envGain = filterEnvelope.Gain(frame, v.Held);
                long cutoffCents = (long)region.FilterEnvelopeDepthCents * envGain / 32768;
                long hz = (long)v.FilterEnvelopeBaseHz * InstrumentMath.CentsToRatioQ16(cutoffCents) >> 16;
                int frameCutoffHz = (int)Math.Clamp(hz, 1, v.Rate / 2 - 1);
                long envAlpha = AudioEffects.Coefficient(frameCutoffHz, v.Rate);
                pole1 += (value - pole1) * envAlpha >> 15;
                value = region.FilterPoles >= 2 ? (pole2 += (pole1 - pole2) * envAlpha >> 15) : pole1;
            }

            filtered += (value - filtered) * v.Alpha >> 15;
            long envelope = v.RegionEnvelope is { } re2
                ? re2.Gain(frame, v.Held)
                : frame < v.Held ? 32768 : (long)(Total - frame) * 32768 / v.Release;
            long sample = filtered * v.Amp * envelope / (32768L * 32768);
            long lfoCents = 0;
            if (region.LfoFreqMilliHz != 0 && frame >= region.LfoDelaySamples)
            {
                long lfoFrame = frame - region.LfoDelaySamples;
                long lfoPhaseQ16 = lfoFrame * region.LfoFreqMilliHz % (1000L * v.Rate) * 65536 / (1000L * v.Rate);
                lfoCents = (long)region.LfoDepthCents * LfoTriangleQ15(lfoPhaseQ16) / 32768;
            }

            int at = (int)(Start + frame);
            long cents = ((long)(Pitch - region.Root) * 100) - region.Tune + v.Fine + NoteGlide.Cents(Pitch, at, v.Path) + lfoCents;
            phase += Math.Max(1, InstrumentMath.CentsToRatioQ16(cents));
            return Bound(sample);
        }

        // ample 3: the same voice with the filters, the interpolation and the envelope in double (no shift, no truncation); the phase stays the exact integer position
        protected override double SampleWide(int frame)
        {
            if (ended || (v.Loop is null && phase >> 16 >= v.Source.Length - 1))
            {
                ended = true;
                return 0;
            }

            Region region = v.Region;
            int index = (int)(phase >> 16);
            double fraction = phase & 65535;
            double value = v.Loop is { } lp
                ? (((double)lp.At(index) * (65536 - fraction)) + ((double)lp.At(index + 1) * fraction)) / 65536.0
                : (((double)v.Source[index] * (65536 - fraction)) + ((double)v.Source[index + 1] * fraction)) / 65536.0;
            if (region.FilterEnvelope is { } filterEnvelope)
            {
                long envGain = filterEnvelope.Gain(frame, v.Held);
                long cutoffCents = (long)region.FilterEnvelopeDepthCents * envGain / 32768;
                long hz = (long)v.FilterEnvelopeBaseHz * InstrumentMath.CentsToRatioQ16(cutoffCents) >> 16;
                int frameCutoffHz = (int)Math.Clamp(hz, 1, v.Rate / 2 - 1);
                double envAlpha = AudioEffects.Coefficient(frameCutoffHz, v.Rate) / 32768.0;
                widePole1 += (value - widePole1) * envAlpha;
                if (region.FilterPoles >= 2) widePole2 += (widePole1 - widePole2) * envAlpha;
                value = region.FilterPoles >= 2 ? widePole2 : widePole1;
            }

            wideFiltered += (value - wideFiltered) * (v.Alpha / 32768.0);
            long envelope = v.RegionEnvelope is { } re2
                ? re2.Gain(frame, v.Held)
                : frame < v.Held ? 32768 : (long)(Total - frame) * 32768 / v.Release;
            double sample = wideFiltered * v.Amp * envelope / (32768.0 * 32768);
            long lfoCents = 0;
            if (region.LfoFreqMilliHz != 0 && frame >= region.LfoDelaySamples)
            {
                long lfoFrame = frame - region.LfoDelaySamples;
                long lfoPhaseQ16 = lfoFrame * region.LfoFreqMilliHz % (1000L * v.Rate) * 65536 / (1000L * v.Rate);
                lfoCents = (long)region.LfoDepthCents * LfoTriangleQ15(lfoPhaseQ16) / 32768;
            }

            int at = (int)(Start + frame);
            long cents = ((long)(Pitch - region.Root) * 100) - region.Tune + v.Fine + NoteGlide.Cents(Pitch, at, v.Path) + lfoCents;
            phase += Math.Max(1, InstrumentMath.CentsToRatioQ16(cents));
            return sample;
        }

        protected override void Restart()
        {
            phase = 0;
            filtered = 0;
            pole1 = 0;
            pole2 = 0;
            wideFiltered = 0;
            widePole1 = 0;
            widePole2 = 0;
            ended = false;
        }
    }

    /// <summary>SFZ09: a deterministic integer triangle wave, one period per 65536 (Q16) of <paramref name="phaseQ16"/>, range -32768..32767 (Q15).
    /// Triangle is SFZ's own default wave and the only one this first cut supports; any other <c>lfoN_wave</c> value is kept-and-warned and still
    /// renders as a triangle (an honest approximation, not a silently wrong shape).</summary>
    private static int LfoTriangleQ15(long phaseQ16)
    {
        long t = ((phaseQ16 % 65536) + 65536) % 65536;
        long v = t < 32768 ? (-32768 + (t * 2)) : (32768 - ((t - 32768) * 2));
        return (int)Math.Clamp(v, -32768, 32767);
    }

    /// <summary>A piano (or any pitched instrument) from a sample folder: every note that arrives plays at its place and length, from the nearest recorded note moved to the right pitch.</summary>
    public static ValueTask<IReadOnlyList<RenderOutput>> Keys(RenderRequest r, string folder)
    {
        if (InstrumentOut.Floats(r.Block.Type, r))
        {
            double[] sum = new double[r.BarCount * r.SamplesPerBar];
            KeysInto(r, folder, new HitSink(null, sum, r.Stop));
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", InstrumentOut.Float(sum, null, sum.Length, r.SampleRate))]);
        }

        short[] buf = new short[r.BarCount * r.SamplesPerBar];
        KeysInto(r, folder, new HitSink(buf, stop: r.Stop));
        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", Wav.Encode(buf, r.SampleRate))]);
    }

    /// <summary>The notes of a piano from a sample folder as their hits, in the order Build adds them (W21).</summary>
    /// <param name="r">The request (one channel of the files).</param>
    /// <param name="folder">The set.</param>
    /// <param name="sink">Where the hits go.</param>
    internal static void KeysInto(RenderRequest r, string folder, HitSink sink)
    {
        Instrument notes = Pitched(Set(r, folder), folder);
        int gain = FixedAudio.GainFromCentiDb(Math.Max(-2400, Ample.Language.Decibels.Hundredths(Param(r, "gain", string.Empty), 0)));
        Dictionary<(string, int), short[]> shifted = [];
        RoundRobins robins = new(r.Seed);
        Humanizer human = new(r.Seed, Humanize(r), r.SampleRate);
        bool joinTies = !TieJoin.Restrikes(r);   // ample 2: a tied piece goes on with the note before it (ample 1 struck it again)
        var expressionPlan = SampleNoteExpression.Plan(SampleNoteExpression.Read(r), r.SampleRate, joinTies);
        // SFZ09: a pitch LFO needs the per-frame expressive playback path; force it for the whole block when any
        // region has one configured, since which region a given note picks (and so whether it has an LFO) is only
        // known after RegionResolver.Pick runs, too late to decide per note before this branch.
        bool expressive = expressionPlan.Voices.Any(n => n.Pan != 0 || n.Fine != 0 || n.Rel >= 0 || n.Cut != 100) || expressionPlan.Paths.Count > 0 || notes.NeedsPerFrameModulation;
        // SFZ12 trigger=first/legato: only worth tracking "is a previous note still sounding" when some region
        // actually reads it; a plain (all-attack) instrument never pays for this. The notes of each loop below
        // already arrive in non-decreasing start order, so a single running "previous note's end" is enough -
        // the offline equivalent of "was anything held when this note began" (no live performer, no ambiguity).
        int previousEnd = int.MinValue;
        if (expressive)
        {
            for (int i = 0; i < expressionPlan.Voices.Count; i++)
            {
                SampleNoteExpression note = expressionPlan.Voices[i];
                (int offset, int loud) = human.Next();
                int amp = (int)((long)gain * 11000 / 32768 * note.Velocity / 96 * loud >> 15);
                bool legato = notes.HasTriggerVariants && note.Start < previousEnd;
                if (notes.HasTriggerVariants) previousEnd = Math.Max(previousEnd, note.Start + note.Held);
                IReadOnlyList<(int Start, int End, int Pitch)> path = expressionPlan.Paths.GetValueOrDefault(i) ?? [];
                PlayExpressiveNote(sink, notes, note.Pitch, MidiVelocity(note.Velocity), robins.Next("notes"), note.Start + offset, note.Held, amp, r, note, path, legato);
            }

            if (expressionPlan.Voices.Count > 0)
            {
                return;
            }
            // No explicit note-expression list at all (plain chords-driven content): fall through to the ordinary
            // note-event loop below, still played through PlayExpressiveNote so an LFO still applies.
        }

        List<(int Pitch, int Velocity, int At, int Held)> pieces = [];
        List<(long Start, long End, int Pitch, bool Tied, int Channel)> spans = [];
        foreach (int bar in r.ActiveBars.Where(b => b >= r.FirstBar && b < r.FirstBar + r.BarCount).Order())
        {
            foreach ((int pitch, double beat, double beats, int vel, bool tied, int channel) in BuiltInRenderers.TiedNoteEvents(r, bar))
            {
                int at = ((bar - r.FirstBar) * r.SamplesPerBar) + (int)(beat * r.SamplesPerBar / r.BeatsPerBar);
                int held = Math.Max(1, (int)(beats * r.SamplesPerBar / r.BeatsPerBar));
                pieces.Add((pitch, vel, at, held));
                spans.Add((at, at + held, pitch, tied, channel));
            }
        }

        // a tied piece that goes on with an earlier one makes that note longer and is not struck (ample 2, TieJoin)
        int[] heads = joinTies ? TieJoin.Heads(spans) : [.. Enumerable.Repeat(-1, pieces.Count)];
        long[] ends = [.. spans.Select(s => s.End)];
        for (int i = 0; i < pieces.Count; i++)
        {
            if (heads[i] >= 0) ends[heads[i]] = Math.Max(ends[heads[i]], spans[i].End);
        }

        for (int i = 0; i < pieces.Count; i++)
        {
            if (heads[i] >= 0) continue;
            (int pitch, int vel, int at, _) = pieces[i];
            (int offset, int loud) = human.Next();
            int start = at + offset;
            int length = (int)(ends[i] - at) + (r.SampleRate / 4);
            int amp = (int)((long)gain * 11000 / 32768 * vel / 96 * loud >> 15);
            bool legato = notes.HasTriggerVariants && start < previousEnd;
            if (notes.HasTriggerVariants) previousEnd = Math.Max(previousEnd, start + length);
            if (notes.NeedsPerFrameModulation)
            {
                SampleNoteExpression neutral = NeutralExpression(start, length, pitch, vel);
                PlayExpressiveNote(sink, notes, pitch, MidiVelocity(vel), robins.Next("notes"), start, length, amp, r, neutral, [], legato);
            }
            else PlayNote(sink, notes, shifted, pitch, MidiVelocity(vel), robins.Next("notes"), start, length, amp, r.SampleRate, legato);
        }
    }

    /// <summary>A neutral <see cref="SampleNoteExpression"/> (no pan/fine/release/cut change) used to force a note through <see cref="PlayExpressiveNote"/>
    /// purely for a region's pitch LFO, when the block has no actual note-expression data of its own.</summary>
    private static SampleNoteExpression NeutralExpression(int start, int held, int pitch, int velocity) => new(start, held, pitch, velocity, 0, 0, 0, -1, 100, false, false, -1);

    /// <summary>A bass from a sample folder: the root of each bar (an octave under the lowest note that arrives) on every beat.</summary>
    public static ValueTask<IReadOnlyList<RenderOutput>> Bass(RenderRequest r, string folder)
    {
        if (InstrumentOut.Floats(r.Block.Type, r))
        {
            double[] sum = new double[r.BarCount * r.SamplesPerBar];
            BassInto(r, folder, new HitSink(null, sum, r.Stop));
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", InstrumentOut.Float(sum, null, sum.Length, r.SampleRate))]);
        }

        short[] buf = new short[r.BarCount * r.SamplesPerBar];
        BassInto(r, folder, new HitSink(buf, stop: r.Stop));
        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", Wav.Encode(buf, r.SampleRate))]);
    }

    /// <summary>
    /// How often a bass without slides strikes in a bar (#2563): once per beat of the song's meter from ample 3; ample 1 and 2 struck four times in every meter,
    /// so in 3/4 the fourth strike fell on the next bar.
    /// </summary>
    /// <param name="r">The request.</param>
    /// <param name="bar">The bar of the block, from 1.</param>
    /// <returns>The strikes in that bar.</returns>
    internal static int BassStrikes(RenderRequest r, int bar) =>
        AmpleVersions.OfBlock(r.Block, r.AmpleVersion) >= 3 ? Math.Max(1, (int)Math.Ceiling(r.BeatsOf(bar) - 1e-9)) : 4;

    /// <summary>The notes of a bass from a sample folder as their hits, in the order Build adds them (W21).</summary>
    /// <param name="r">The request (one channel of the files).</param>
    /// <param name="folder">The set.</param>
    /// <param name="sink">Where the hits go.</param>
    internal static void BassInto(RenderRequest r, string folder, HitSink sink)
    {
        Instrument notes = Pitched(Set(r, folder), folder);
        int gain = FixedAudio.GainFromCentiDb(Math.Max(-2400, Ample.Language.Decibels.Hundredths(Param(r, "gain", string.Empty), 0)));
        Dictionary<(string, int), short[]> shifted = [];
        RoundRobins robins = new(r.Seed);
        BarGrid grid = new(r, 1);
        RenderRequest inBars = BarGrid.InBars(r);
        Humanizer human = new(r.Seed, Humanize(r), r.SampleRate);
        var expressionPlan = SampleNoteExpression.Plan(SampleNoteExpression.Read(r), r.SampleRate);
        // with slides every note is played as written: in ample 2 a tied piece goes on with the note before it (ample 1 or ties restrike struck it again);
        // without slides the bass plays its pattern and the plan only lends each bar its expression, so the pieces stay apart there
        if (expressionPlan.Paths.Count > 0 && !TieJoin.Restrikes(r)) expressionPlan = SampleNoteExpression.Plan(SampleNoteExpression.Read(r), r.SampleRate, joinTies: true);
        bool expressive = expressionPlan.Voices.Any(n => n.Pan != 0 || n.Fine != 0 || n.Rel >= 0 || n.Cut != 100) || expressionPlan.Paths.Count > 0 || notes.NeedsPerFrameModulation;
        if (expressionPlan.Paths.Count > 0)
        {
            for (int i = 0; i < expressionPlan.Voices.Count; i++)
            {
                SampleNoteExpression note = expressionPlan.Voices[i];
                (int offset, int loud) = human.Next();
                int amp = (int)((long)gain * 20000 / 32768 * note.Velocity / 96 * loud >> 15);
                IReadOnlyList<(int Start, int End, int Pitch)> path = expressionPlan.Paths.GetValueOrDefault(i)?.Select(p => (p.Start, p.End, p.Pitch - 12)).ToArray() ?? [];
                PlayExpressiveNote(sink, notes, note.Pitch - 12, MidiVelocity(note.Velocity), robins.Next("notes"), note.Start + offset, note.Held, amp, r, note, path);
            }
            return;
        }
        foreach (int bar in grid.Bars(before: false))
        {
            (int Pitch, double Beat, double Beats, int Velocity)[] events = [.. BuiltInRenderers.NoteEventsOf(inBars, bar)];
            if (events.Length == 0)
            {
                continue;
            }

            (int Pitch, double Beat, double Beats, int Velocity) low = events.OrderBy(e => e.Pitch).First();
            SampleNoteExpression? expression = expressive ? expressionPlan.Voices.Where(n => grid.BarOf(n.Start) == bar).OrderBy(n => n.Pitch).FirstOrDefault() : null;
            int strikes = BassStrikes(r, bar);
            for (int b = 0; b < strikes; b++)
            {
                (int offset, int loud) = human.Next();
                int on = BarGrid.Beat(r, bar, b), beat = r.Span is null ? (int)(r.SamplesPerBar / r.BeatsPerBar) : Math.Max(1, BarGrid.Beat(r, bar, b + 1) - on);
                int at = on + offset;
                int amp = (int)((long)gain * 20000 / 32768 * low.Velocity / 96 * loud >> 15);
                int pitch = low.Pitch - 12, velocity = MidiVelocity(low.Velocity);
                if (expression is null && !notes.NeedsPerFrameModulation)
                {
                    PlayNote(sink, notes, shifted, pitch, velocity, robins.Next("notes"), at, beat + (r.SampleRate / 8), amp, r.SampleRate);
                }
                else
                {
                    SampleNoteExpression played = expression ?? NeutralExpression(at, beat, pitch, velocity);
                    PlayExpressiveNote(sink, notes, pitch, velocity, robins.Next("notes"), at, beat, amp, r, played, []);
                }
            }
        }
    }

    /// <summary>The guitar: a strum pattern over the chords that arrive as notes, played from recorded notes pitched to the nearest sample.</summary>
    public sealed class Guitar : IBlockRenderer
    {
        internal static readonly Dictionary<char, (bool Down, int Velocity)> Strokes = new() { ['D'] = (true, 32768), ['d'] = (true, 20000), ['U'] = (false, 26000), ['u'] = (false, 16000) };

        /// <inheritdoc />
        public string BlockType => "guitar";

        /// <inheritdoc />
        public string Id => "builtin.guitar";

        /// <inheritdoc />
        public string Version => "9";   // 8: name_vN without _rN is round robin 1, name_rN alone is round robin N; 9: without steps a bar has four steps
        // per beat in ample 2 (ample 1 writes steps 16 in other meters)

        /// <inheritdoc />
        public string Determinism => "exact";

        /// <inheritdoc />
        public string ToolprintJson => JsonSerializer.Serialize(new { engine = "ample-sampler", dsp = "integer" });

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(r);
            r = r with { Stop = cancellationToken };
            string folder = Param(r, "set", string.Empty);
            if (!folder.Contains('/', StringComparison.Ordinal))
            {
                throw new AmpleException("AMP5350", "The guitar needs a sample folder: set samples/<folder> (a folder of WAV files named by note: e2.wav, a2.wav, c3.wav, eb3.wav...).");
            }

            if (r.Probe is null && r.SampleChannel == 0) return Warned(r, Stereo(r, pass => RenderAsync(pass, cancellationToken)));
            if (InstrumentOut.Floats("guitar", r))
            {
                double[] sum = new double[r.BarCount * r.SamplesPerBar];
                Into(r, folder, new HitSink(null, sum, r.Stop));
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", InstrumentOut.Float(sum, null, sum.Length, r.SampleRate))]);
            }

            short[] buf = new short[r.BarCount * r.SamplesPerBar];
            Into(r, folder, new HitSink(buf, stop: r.Stop));
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", Wav.Encode(buf, r.SampleRate, cancellationToken))]);
        }

        // a strum that is longer than a bar of another meter is cut there (AMP7133), said once for both channels
        private static async ValueTask<IReadOnlyList<RenderOutput>> Warned(RenderRequest r, ValueTask<IReadOnlyList<RenderOutput>> made)
        {
            IReadOnlyList<RenderOutput> outputs = await made.ConfigureAwait(false);
            if (r.Span is null) return outputs;
            DrumSong song = DrumSong.Parse(Param(r, "patterns", string.Empty), Param(r, "song", string.Empty), []);
            int longest = song.Patterns.Values.Append(Param(r, "strum", "D...D...D.u.D.u.")).SelectMany(s => s.Split(['|', ' '], StringSplitOptions.RemoveEmptyEntries))
                .Select(s => s.Length).DefaultIfEmpty(0).Max();
            return new BarGrid(r, DrumSteps(r)).Warned(outputs, longest);
        }

        /// <summary>The strums of the guitar as their hits, in the order Build adds them (W21).</summary>
        /// <param name="r">The request (one channel of the files).</param>
        /// <param name="folder">The set.</param>
        /// <param name="sink">Where the hits go.</param>
        internal static void Into(RenderRequest r, string folder, HitSink sink)
        {
            SampleSet set = Set(r, folder);
            Instrument notes = Pitched(set, folder);

            string strum = Param(r, "strum", "D...D...D.u.D.u.");
            string voicing = Param(r, "voicing", "open");
            if (voicing is not ("open" or "triad" or "power"))
            {
                throw new AmpleException("AMP5351", $"voicing must be open, triad or power (found '{voicing}').");
            }

            // named strums and the section song (plan patterns): each section plays one of them, the word pattern is the plain strum parameter
            DrumSong song = DrumSong.Parse(Param(r, "patterns", string.Empty), Param(r, "song", string.Empty), []);
            IReadOnlyList<string> sequence = song.Expand();
            string[] bars = strum.Split(['|', ' '], StringSplitOptions.RemoveEmptyEntries);
            if (bars.Length == 0 || bars.Any(b => b.Any(c => c is not ('.' or 'x' or 'D' or 'd' or 'U' or 'u'))))
            {
                throw new AmpleException("AMP5351", $"The strum pattern '{strum}' may only hold D d U u x and . (D down, U up, capitals loud, x mute, . let it ring), "
                    + "four steps for every beat (16 in 4/4, 12 in 3/4, or the steps parameter), bars separated by |.");
            }

            // a strum of a whole number of bars (32 characters in a bar of 16 steps) goes on over the next bars, as a drum grid does; any other length plays as before
            int strumSteps = DrumSteps(r);
            static string[] Cut(string[] strums, int steps) => [.. strums.SelectMany(b => b.Length > steps && b.Length % steps == 0 ? Enumerable.Range(0, b.Length / steps).Select(i => b.Substring(i * steps, steps)) : new[] { b })];
            bars = Cut(bars, strumSteps);
            Dictionary<string, string[]> strumBars = new(StringComparer.Ordinal) { [DrumSong.MainName] = bars };
            foreach ((string name, string text) in song.Patterns)
            {
                string[] own = text.Split(['|', ' '], StringSplitOptions.RemoveEmptyEntries);
                if (own.Length == 0 || own.Any(b => b.Any(c => c is not ('.' or 'x' or 'D' or 'd' or 'U' or 'u'))))
                {
                    throw new AmpleException("AMP5351", $"The strum pattern '{name}' ('{text}') may only hold D d U u x and . (D down, U up, capitals loud, x mute, . let it ring), "
                        + "four steps for every beat (16 in 4/4, 12 in 3/4, or the steps parameter), bars separated by |.");
                }

                strumBars[name] = Cut(own, strumSteps);
            }

            int staggerSamples = Ample.Language.Fine.Samples(Math.Clamp(Ample.Language.Decibels.Hundredths(Param(r, "stagger", string.Empty), 2200), 0, 8000), r.SampleRate);
            int gainQ15 = FixedAudio.GainFromCentiDb(Math.Max(-2400, Ample.Language.Decibels.Hundredths(Param(r, "gain", string.Empty), 0)));
            int stepsPerBar = DrumSteps(r);   // the steps parameter, else four for every beat
            BarGrid grid = new(r, stepsPerBar);
            RenderRequest inBars = BarGrid.InBars(r);
            int first = r.Span is null ? r.FirstBar : 1;
            int total = r.BarCount * r.SamplesPerBar;
            List<(int At, int[] Chord, bool Down, int Velocity, bool Mute)> events = [];
            foreach (int bar in grid.Bars(before: false))
            {
                int[] chord = Voice(Pitches(inBars, bar), voicing);
                if (chord.Length == 0)
                {
                    continue;
                }

                if (song.IsRest(DrumSong.NameAtBar(sequence, bar - first))) continue;
                string[] of = strumBars[DrumSong.NameAtBar(sequence, bar - first)];
                string pattern = sequence.Count == 0 ? bars[(bar - 1) % bars.Length] : of[(bar - first) % of.Length];
                for (int s = 0, inBar = grid.Count(bar); s < inBar; s++)
                {
                    char c = pattern[s % pattern.Length];
                    int at = grid.At(bar, s);
                    if (c == 'x')
                    {
                        events.Add((at, [], true, 0, true));
                    }
                    else if (Strokes.TryGetValue(c, out (bool Down, int Velocity) stroke))
                    {
                        events.Add((at, chord, stroke.Down, stroke.Velocity, false));
                    }
                }
            }

            Dictionary<(string, int), short[]> shifted = [];
            RoundRobins robins = new(r.Seed);
            Humanizer human = new(r.Seed, Humanize(r), r.SampleRate);
            var expressionPlan = SampleNoteExpression.Plan(SampleNoteExpression.Read(r), r.SampleRate);
            // before a gap between its clips, or between those of the clip that gives its chords, the last strum stops at the bar line, as it does at the end of the last clip (GapNotes);
            // up to ample 3 it rang until the next one
            IReadOnlySet<int> placed = r.Span?.Active ?? r.ActiveBars, stops = PlayedNotes.StopsOf(inBars.Inputs.GetValueOrDefault("notes"));
            bool ownGap = GapNotes.Silences(r.Block);
            int lastPlaced = ownGap || stops.Count > 0 ? placed.DefaultIfEmpty(0).Max() : 0;
            int RingsUntil(int next, int bar)
            {
                while (++bar <= lastPlaced && grid.Start(bar) < next)
                {
                    if (stops.Contains(bar) || (ownGap && !placed.Contains(bar))) return grid.Start(bar);
                }

                return next;
            }

            for (int e = 0; e < events.Count; e++)
            {
                (int at, int[] chord, bool down, int velocity, bool mute) = events[e];
                if (mute)
                {
                    continue;
                }

                int next = e + 1 < events.Count ? events[e + 1].At : total, until = RingsUntil(next, grid.BarOf(at));
                int held = until < next ? r.SampleRate / 8 : 0;   // a note with an expression adds its release behind its length: at a gap that begins at the bar line
                int[] order = down ? chord : [.. Enumerable.Reverse(chord)];   // not chord.Reverse(): newer compilers pick the in-place span Reverse, which returns nothing
                for (int i = 0; i < order.Length; i++)
                {
                    int midi = order[i];
                    (int offset, int loud) = human.Next();
                    int start = at + (i * staggerSamples) + offset;
                    int length = Math.Max(1, until - start + (r.SampleRate / 8));
                    int amp = (int)((long)velocity * gainQ15 / 32768 * 11 / 25 * loud >> 15);
                    int barHere = grid.BarOf(at);
                    int sourceIndex = Enumerable.Range(0, expressionPlan.Voices.Count)
                        .Where(j => grid.BarOf(expressionPlan.Voices[j].Start) == barHere)
                        .OrderBy(j => Math.Abs(expressionPlan.Voices[j].Pitch % 12 - midi % 12)).DefaultIfEmpty(-1).First();
                    SampleNoteExpression? expression = sourceIndex < 0 ? null : expressionPlan.Voices[sourceIndex];
                    (int Start, int End, int Pitch)[] path = sourceIndex < 0
                        ? []
                        : expressionPlan.Paths.GetValueOrDefault(sourceIndex)?.Select(p => (p.Start, p.End, p.Pitch + midi - expression!.Pitch)).ToArray() ?? [];
                    if (!notes.NeedsPerFrameModulation && (expression is null || expression.Pan == 0 && expression.Fine == 0 && expression.Rel < 0 && expression.Cut == 100 && path.Length == 0))
                        PlayNote(sink, notes, shifted, midi, velocity, robins.Next("notes"), start, length, amp, r.SampleRate);
                    else PlayExpressiveNote(sink, notes, midi, velocity, robins.Next("notes"), start, Math.Max(1, length - held), amp, r,
                        expression ?? NeutralExpression(start, length, midi, velocity), path);
                }
            }
        }

        private static int[] Pitches(RenderRequest r, int bar)
        {
            if (!r.Inputs.TryGetValue("notes", out byte[]? data))
            {
                return [];
            }

            static bool Slides(JsonElement n) => n.TryGetProperty("slide", out JsonElement slide) && slide.ValueKind == JsonValueKind.True;
            return [.. NotesByBar.Of(data, bar).Where(n => !Slides(n)).Select(n => n.GetProperty("pitch").GetInt32())];
        }

        /// <summary>Builds the strings of a chord from its notes (root first): open (five strings from the low root), triad (root, third, fifth around middle C) or power (root, fifth, octave).</summary>
        internal static int[] Voice(int[] notes, string voicing)
        {
            if (notes.Length == 0)
            {
                return [];
            }

            int root = notes[0] % 12;
            int third = notes.Length > 1 ? ((notes[1] - notes[0]) % 12 + 12) % 12 : 4;
            int low = 40 + (((root - 40) % 12) + 12) % 12;                    // the root between E2 and D#3
            return voicing switch
            {
                "power" => [low, low + 7, low + 12],
                "triad" => [48 + (((root - 48) % 12) + 12) % 12, 48 + (((root - 48) % 12) + 12) % 12 + third, 48 + (((root - 48) % 12) + 12) % 12 + 7],
                _ => [low, low + 7, low + 12, low + 12 + third, low + 19],
            };
        }
    }
}
