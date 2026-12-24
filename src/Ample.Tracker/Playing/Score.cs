using System.Collections.Immutable;

namespace Ample.Tracker.Playing;

/// <summary>An envelope as flat lists.</summary>
internal sealed class ScoreEnvelope
{
    /// <summary>The ticks of the points; empty without points.</summary>
    internal readonly int[] Ticks;

    /// <summary>The values of the points.</summary>
    internal readonly int[] Values;

    internal readonly bool On;
    internal readonly bool Carry;
    internal readonly bool IsFilter;

    /// <summary>The first tick of the loop, or -1.</summary>
    internal readonly int LoopStart = -1;
    internal readonly int LoopEnd = -1;

    /// <summary>The first tick of the loop of the held key, or -1.</summary>
    internal readonly int HoldStart = -1;
    internal readonly int HoldEnd = -1;

    /// <summary>The tick and the value where the release starts, or -1.</summary>
    internal readonly int ReleaseTick = -1;
    internal readonly int ReleaseValue = -1;

    internal ScoreEnvelope(TrackerEnvelope envelope)
    {
        int n = envelope.Points.Length;
        Ticks = new int[n];
        Values = new int[n];
        for (int i = 0; i < n; i++)
        {
            Ticks[i] = envelope.Points[i].Tick;
            Values[i] = envelope.Points[i].Value;
        }

        On = envelope.On && n > 0;
        Carry = envelope.Carry;
        IsFilter = envelope.IsFilter;
        EnvelopeRange loop = envelope.Loop ?? new EnvelopeRange(0, -1);
        if (loop.End < n && loop.Start <= loop.End)
        {
            LoopStart = Ticks[loop.Start];
            LoopEnd = Ticks[loop.End];
        }

        EnvelopeRange hold = envelope.Sustain ?? new EnvelopeRange(0, -1);
        if (hold.End < n && hold.Start <= hold.End)
        {
            HoldStart = Ticks[hold.Start];
            HoldEnd = Ticks[hold.End];
        }

        int node = envelope.ReleaseNode ?? -1;
        if (node >= 0 && node < n)
        {
            ReleaseTick = Ticks[node];
            ReleaseValue = Values[node];
        }
    }

    /// <summary>The last tick, or -1.</summary>
    internal int LastTick => Ticks.Length == 0 ? -1 : Ticks[Ticks.Length - 1];

    /// <summary>The value of the last point.</summary>
    internal int LastValue => Values.Length == 0 ? 0 : Values[Values.Length - 1];

    /// <summary>The value at a tick, on the line between its two points, in so many parts of one as it is counted in: 4 for a volume, 1 for a
    /// pan and 8 for a pitch (ModInstrument.cpp, GetValueFromPosition).</summary>
    internal double At(int tick, int parts)
    {
        int n = Ticks.Length;
        if (n == 0) return 0;
        if (tick >= Ticks[n - 1]) return Values[n - 1];
        int i = 0;
        while (i < n - 1 && tick > Ticks[i]) i++;
        if (i == 0 || tick == Ticks[i]) return Values[i];
        int from = Ticks[i - 1], to = Ticks[i];
        long value = Values[i - 1] * 1024L + (tick - from) * (Values[i] - Values[i - 1]) * 1024L / (to - from);
        // rounded as a number from 0 to 64, so a half goes up below the middle as well
        return (double)((value * 64 * parts + 32768) >> 16) / parts;
    }
}

/// <summary>A sample as the voices read it.</summary>
internal sealed class ScoreSample
{
    /// <summary>The frames, interleaved.</summary>
    internal readonly ReadOnlyMemory<short> Data;
    internal readonly bool Stereo;

    /// <summary>What makes a value of the data -1 to 1.</summary>
    internal readonly double Scale;
    internal readonly int Length;

    /// <summary>The loop; the end is 0 without one.</summary>
    internal readonly int LoopStart;
    internal readonly int LoopEnd;
    internal readonly bool PingPong;
    internal readonly bool OneShot;

    /// <summary>The loop of the held key; the end is 0 without one.</summary>
    internal readonly int HoldStart;
    internal readonly int HoldEnd;
    internal readonly bool HoldPingPong;
    internal readonly bool IsOpl;

    internal readonly TrackerSample Source;

    internal ScoreSample(TrackerSample sample, bool clearFirst)
    {
        Source = sample;
        IsOpl = sample.Opl is not null;
        Stereo = sample.Channels == 2;
        Scale = sample.Encoding == SampleEncoding.Pcm8 ? 1.0 / 128 : 1.0 / 32768;
        Length = Math.Min(sample.Frames, sample.Data.Length / Math.Max(1, sample.Channels));
        Data = clearFirst && Length >= 2 && !Stereo ? Cleared(sample.Data) : sample.Data;
        TrackerLoop loop = sample.Loop ?? new TrackerLoop(0, 0);
        if (loop.Start >= 0 && loop.Start < loop.End && loop.Start < Length)
        {
            LoopStart = loop.Start;
            LoopEnd = Math.Min(loop.End, Length);
            PingPong = loop.Kind == LoopKind.PingPong;
            OneShot = loop.OneShotFirst;
        }

        TrackerLoop hold = sample.Sustain ?? new TrackerLoop(0, 0);
        if (hold.Start >= 0 && hold.Start < hold.End && hold.Start < Length)
        {
            HoldStart = hold.Start;
            HoldEnd = Math.Min(hold.End, Length);
            HoldPingPong = hold.Kind == LoopKind.PingPong;
        }
    }

    /// <summary>Whether it sounds at all.</summary>
    internal bool HasSound => Length > 0 || IsOpl;

    //js-skip
    private static ReadOnlyMemory<short> Cleared(ReadOnlyMemory<short> data)
    {
        short[] copy = data.ToArray();
        copy[0] = 0;
        copy[1] = 0;
        return copy;
    }

    //js: // A copy with its first two values silent, as ProTracker leaves them.
    //js: static cleared(data) {
    //js:   const copy = Int16Array.from(data);
    //js:   copy[0] = 0;
    //js:   copy[1] = 0;
    //js:   return copy;
    //js: }
}

/// <summary>An instrument with its envelopes.</summary>
internal sealed class ScoreInstrument
{
    internal readonly TrackerInstrument Source;
    internal readonly ScoreEnvelope Volume;
    internal readonly ScoreEnvelope Pan;
    internal readonly ScoreEnvelope Pitch;

    /// <summary>The slot of a plugin that plays its notes, or 0.</summary>
    internal readonly int Plugin;

    /// <summary>Whether its notes go to a plugin: its own, or by an old behaviour that of the channel.</summary>
    internal readonly bool Midi;

    internal ScoreInstrument(TrackerInstrument instrument, bool byChannel)
    {
        Source = instrument;
        Volume = new ScoreEnvelope(instrument.VolumeEnvelope);
        Pan = new ScoreEnvelope(instrument.PanEnvelope);
        Pitch = new ScoreEnvelope(instrument.PitchEnvelope);
        Plugin = instrument.MidiChannel > 0 ? instrument.Plugin : 0;
        Midi = instrument.MidiChannel > 0 && (instrument.Plugin != 0 || byChannel);
    }
}

/// <summary>A module and its options as the engine reads them: numbers and flat lists, made once and shared by all players of a plan.</summary>
internal sealed class Score
{
    /// <summary>What a channel of a MOD plays before it had a number: two frames of silence that go round (Load_mod.cpp 870-880, ModChannel.cpp 22 of
    /// OpenMPT). A number alone gives it a volume, and its sample takes over where the silence ends.</summary>
    private static readonly TrackerSample Silence = new() { Frames = 2, Data = new short[2], Volume = 0, Loop = new TrackerLoop(0, 2) };

    /// <summary>The virtual channels of notes from outside, at most.</summary>
    internal const int MostOutside = 64;

    /// <summary>The most cents that a note from outside is bent, up or down.</summary>
    internal const int MostCents = 12000;

    /// <summary>What <see cref="TrackerPlayer.EngineRevision"/> gives.</summary>
    internal const int Revision = 1;

    internal readonly TrackerModule Module;
    internal readonly TrackerPlayOptions Options;
    internal readonly TrackerLimits Limits;
    internal readonly TrackerProfile Profile;
    internal readonly TrackerQuirks Quirks;
    internal readonly int Rate;

    internal readonly bool IsMod;
    internal readonly bool IsS3m;
    internal readonly bool IsXm;

    /// <summary>IT and MPTM.</summary>
    internal readonly bool IsIt;
    internal readonly bool IsMptm;

    /// <summary>ProTracker itself: its first tick, its limits, its arpeggio.</summary>
    internal readonly bool IsPt;

    /// <summary>Slides are ratios (IT) or have equal steps per semitone (FT2).</summary>
    internal readonly bool Linear;

    /// <summary>The period is a frequency.</summary>
    internal readonly bool Hertz;

    /// <summary>The lowest and the highest period.</summary>
    internal readonly int MinPeriod;
    internal readonly int MaxPeriod;
    internal readonly bool ByInstruments;

    /// <summary>From 1; 0 is a sample without sound.</summary>
    internal readonly ScoreSample[] Samples;

    /// <summary>From 1; 0 is an empty instrument.</summary>
    internal readonly ScoreInstrument[] Instruments;

    /// <summary>The orders: patterns, <see cref="TrackerSequence.Skip"/> and <see cref="TrackerSequence.End"/>.</summary>
    internal readonly int[] Orders;

    /// <summary>The order where the song starts again, or -1 for the first.</summary>
    internal readonly int Restart;
    internal readonly int FirstSpeed;
    internal readonly int FirstTempo;

    /// <summary>Channels of the module.</summary>
    internal readonly int Channels;

    /// <summary>Channels of the module and of the notes from outside.</summary>
    internal readonly int Players;

    /// <summary>The first voice for notes that a person strikes, 64 of them.</summary>
    internal readonly int Ear;

    /// <summary>The first voice in the background.</summary>
    internal readonly int Spare;

    /// <summary>All voices.</summary>
    internal readonly int Voices;

    /// <summary>The kernel of a voice whose instrument does not say one.</summary>
    internal readonly int Kernel;

    /// <summary>True when the options choose the kernel for all voices.</summary>
    internal readonly bool KernelForAll;

    /// <summary>The Amiga: 0 none, 1 a 500, 2 a 1200, 3 the bare chip.</summary>
    internal readonly int Amiga;
    internal readonly bool HasOpl;
    internal readonly bool HasPaula;

    /// <summary>1 or 0 per channel: muted at the start.</summary>
    internal readonly byte[] Muted;

    /// <summary>1 or 0 per instrument number: plays without sound.</summary>
    internal readonly byte[] Silent;

    /// <summary>What the options do to the pitch.</summary>
    internal readonly double PitchFactor;

    /// <summary>The gain of a voice at full volume, before its pan.</summary>
    internal readonly double Loudness;

    /// <summary>How pan becomes two gains: 0 a line, 1 a line with a full middle, 2 the square root of FT2.</summary>
    internal readonly int Law;

    /// <summary>The global volume moves the whole mix, with its plugins and its FM chip; the two oldest mix laws move the samples only.</summary>
    internal readonly bool ByMaster;

    /// <summary>Frames that a volume needs to rise and to fall, 0 to jump.</summary>
    internal readonly int RampUp;
    internal readonly int RampDown;

    /// <summary>The same for the global volume on the whole mix: FastTracker 2 glides slower with its voices only (ProcessGlobalVolume, Sndmix.cpp 2816 of OpenMPT).</summary>
    internal readonly int MasterUp;
    internal readonly int MasterDown;

    /// <summary>Only a volume that goes to 0 glides (Paula).</summary>
    internal readonly bool CutsOnly;

    /// <summary>The macros of SF0 to SFF, then those of Z80 to ZFF.</summary>
    internal readonly int[][] Macros;

    /// <summary>What the rows before the first one leave behind, when the song starts in the middle; empty else. Set once by the scan.</summary>
    internal int[] Chase = [];

    /// <summary>The same for the slots; null without plugins, or when the song starts at its start.</summary>
    internal PluginChase? PlugChase;

    internal Score(TrackerModule module, TrackerPlayOptions options, TrackerLimits limits)
    {
        Module = module;
        Options = options;
        Limits = limits;
        Profile = Resolve(module, options);
        Quirks = Profile.Quirks;
        Rate = options.SampleRate;
        TrackerFormat format = Profile.Format;
        IsMod = format == TrackerFormat.Mod;
        IsS3m = format == TrackerFormat.S3m;
        IsXm = format == TrackerFormat.Xm;
        IsIt = format is TrackerFormat.It or TrackerFormat.Mptm;
        IsMptm = format == TrackerFormat.Mptm;
        IsPt = IsMod && Quirks.Has(Quirk.PtNoTick0Vibrato);
        Linear = Profile.Pitch is PitchLaw.ItLinear or PitchLaw.HertzPeriods or PitchLaw.Ft2Linear;
        Hertz = IsIt && (Quirks.Has(Quirk.PeriodsAreHertz) || Profile.Pitch == PitchLaw.HertzPeriods);
        MinPeriod = IsMod ? (Profile.Name == "soundtracker-15" ? 452 : 56) : IsXm ? 1 : IsS3m && !Profile.Quirks.Has(Quirk.S3mLowPeriods) ? 64 : 1;
        MaxPeriod = IsMod ? 13696 : IsXm ? 31999 : IsS3m ? 32767 : 0x3FFFFFFF;
        ByInstruments = Profile.InstrumentMode && module.Instruments.Length > 0;
        bool clear = Quirks.Has(Quirk.PtClearFirstWord);
        Samples = new ScoreSample[module.Samples.Length + 1];
        Samples[0] = new ScoreSample(IsMod ? Silence : TrackerSample.Empty, false);
        bool opl = false;
        for (int i = 0; i < module.Samples.Length; i++)
        {
            Samples[i + 1] = new ScoreSample(module.Samples[i], clear);
            opl = opl || Samples[i + 1].IsOpl;
        }

        HasOpl = opl;
        Instruments = new ScoreInstrument[ByInstruments ? module.Instruments.Length + 1 : 1];
        Instruments[0] = new ScoreInstrument(TrackerInstrument.Empty, false);
        bool byChannel = Quirks.Has(Quirk.MidiNotesFromChannelPlugin);
        for (int i = 1; i < Instruments.Length; i++) Instruments[i] = new ScoreInstrument(module.Instruments[i - 1], byChannel);
        TrackerSequence? sequence = options.Sequence < module.Sequences.Length ? module.Sequences[options.Sequence] : null;
        Orders = OrdersOf(sequence);
        Restart = sequence is null ? -1 : sequence.Restart;
        FirstSpeed = sequence is null || sequence.Speed < 1 ? 6 : sequence.Speed;
        FirstTempo = sequence is null || sequence.Tempo < 1 ? 1_250_000 : sequence.Tempo;
        Channels = module.Channels.Length;
        int outside = 0;
        foreach (TrackerOutsideNote note in options.Notes) outside = Math.Max(outside, note.Channel);
        Players = Channels + outside;
        Ear = Players;
        Spare = Players + MostOutside;
        Voices = Spare + Math.Clamp(limits.MaxVoices - Players, 0, 1024);
        Kernel = KernelOf(options.Interpolation, Profile);
        KernelForAll = options.Interpolation != TrackerInterpolation.Song;
        bool paula = Kernel == 5;
        foreach (ScoreInstrument i in Instruments) paula = paula || (!KernelForAll && i.Source.Resampling == ResamplingChoice.Amiga);
        HasPaula = paula;
        Amiga = !paula ? 0 : options.Interpolation == TrackerInterpolation.Amiga500 ? 1 : IsMod || options.Interpolation == TrackerInterpolation.Amiga1200 ? 2 : 3;
        Muted = MutedOf(module, options);
        Silent = new byte[256];
        for (int i = 1; i < 256; i++) Silent[i] = (byte)(HasBit(options.SilentInstruments, i - 1) ? 1 : 0);
        PitchFactor = options.PitchFactor.Value;
        Loudness = Levels.Of(Profile, Channels);
        Law = Profile.Mix == MixLaw.CompatibleFt2 ? 2 : Profile.Mix == MixLaw.Rc3 ? 1 : 0;
        ByMaster = Profile.Mix != MixLaw.Original && Profile.Mix != MixLaw.Rc1;
        bool slow = options.Ramping == TrackerRamping.Long || (options.Ramping == TrackerRamping.Song && (Profile.Ramp == RampLaw.Ft2 || Quirks.Has(Quirk.Ft2Ramping)));
        CutsOnly = options.Ramping == TrackerRamping.Song && Profile.Ramp == RampLaw.None;
        RampUp = options.Ramping == TrackerRamping.Off ? 0 : slow ? Rate / 200 : FramesOf(363);
        RampDown = options.Ramping == TrackerRamping.Off ? 0 : slow ? Rate / 200 : FramesOf(952);
        MasterUp = options.Ramping == TrackerRamping.Song ? FramesOf(363) : RampUp;
        MasterDown = options.Ramping == TrackerRamping.Song ? FramesOf(952) : RampDown;
        Macros = new int[144][];
        for (int i = 0; i < 144; i++) Macros[i] = Macro.Compile(MacroText(module.Macros, i));
    }

    /// <summary>The frames of a number of microseconds, at least 1.</summary>
    private int FramesOf(int microseconds) => Math.Max(1, (int)(((long)Rate * microseconds + 500_000) / 1_000_000));

    private static string MacroText(TrackerMidiMacros macros, int number)
    {
        if (number < 16) return number < macros.Parametered.Length ? macros.Parametered[number] : "";
        return number - 16 < macros.Fixed.Length ? macros.Fixed[number - 16] : "";
    }

    /// <summary>The profile that plays: the module's own, or the one of the options with the values that belong to the song.</summary>
    internal static TrackerProfile Resolve(TrackerModule module, TrackerPlayOptions options)
    {
        TrackerProfile own = module.Profile;
        if (options.Profile == "auto" || options.Profile == own.Name) return own;
        TrackerProfile? other = Profiles.Of(options.Profile);
        if (other is null) return own;
        return other with
        {
            Pitch = other.Format == own.Format ? own.Pitch : other.Pitch,
            RowsPerBeat = own.RowsPerBeat,
            RowsPerMeasure = own.RowsPerMeasure,
            Swing = own.Swing,
            Tempo = own.Tempo,
            GlobalVolume = own.GlobalVolume,
            SamplePreAmp = own.SamplePreAmp,
            SynthPreAmp = own.SynthPreAmp,
            PanSeparation = own.PanSeparation,
            PitchWheelDepth = own.PitchWheelDepth,
            Stereo = own.Stereo,
            OldEffects = own.OldEffects,
            CompatibleGxx = own.CompatibleGxx,
            InstrumentMode = own.InstrumentMode,
        };
    }

    /// <summary>Whether a number is that of no sample at all; number 0 of a MOD is silence that plays.</summary>
    internal bool NoSample(int sample) => sample == 0 && !IsMod;

    private static int[] OrdersOf(TrackerSequence? sequence)
    {
        if (sequence is null) return [];
        int[] orders = new int[sequence.Orders.Length];
        for (int i = 0; i < orders.Length; i++) orders[i] = sequence.Orders[i];
        return orders;
    }

    private static int KernelOf(TrackerInterpolation choice, TrackerProfile profile) => choice switch
    {
        TrackerInterpolation.None => 0,
        TrackerInterpolation.Linear => 1,
        TrackerInterpolation.Cubic => 2,
        TrackerInterpolation.Sinc8 => 4,
        TrackerInterpolation.Amiga500 => 5,
        TrackerInterpolation.Amiga1200 => 5,
        _ => KernelNumber(profile.Resampling, 4),
    };

    /// <summary>The number of a kernel that a module names.</summary>
    internal static int KernelNumber(ResamplingChoice choice, int otherwise) => choice switch
    {
        ResamplingChoice.Nearest => 0,
        ResamplingChoice.Linear => 1,
        ResamplingChoice.Cubic => 2,
        ResamplingChoice.Sinc8 => 3,
        ResamplingChoice.Sinc8LowPass => 4,
        ResamplingChoice.Amiga => 5,
        _ => otherwise,
    };

    private static byte[] MutedOf(TrackerModule module, TrackerPlayOptions options)
    {
        byte[] muted = new byte[module.Channels.Length];
        bool solo = false;
        for (int c = 0; c < muted.Length; c++) solo = solo || HasBit(options.SoloChannels, c);
        for (int c = 0; c < muted.Length; c++)
        {
            bool off = module.Channels[c].Muted || HasBit(options.MutedChannels, c) || (solo && !HasBit(options.SoloChannels, c));
            muted[c] = (byte)(off ? 1 : 0);
        }

        return muted;
    }

    //js-skip
    /// <summary>One bit of a mask.</summary>
    internal static bool HasBit(ulong[] mask, int bit) => bit >= 0 && bit / 64 < mask.Length && ((mask[bit / 64] >> (bit % 64)) & 1) != 0;

    //js: // One bit of a mask: an array of BigInt words, or of the numbers that have a bit.
    //js: static hasBit(mask, bit) {
    //js:   const word = Math.trunc(bit / 64);
    //js:   return bit >= 0 && word < mask.length && ((BigInt(mask[word]) >> BigInt(bit % 64)) & 1n) !== 0n;
    //js: }

    /// <summary>What makes a state belong to this module and these options: the SHA-256 of both, in hex.</summary>
    internal string Fingerprint => fingerprint ??= MakeFingerprint();

    private string MakeFingerprint() => Hashing.OfText($"{ModuleFacts.ContentHash(Module)}\n{OptionRules.Text(Options)}\n{Voices}\n{Revision}");

    private string? fingerprint;

    /// <summary>The first random number of a plugin slot, never 0.</summary>
    internal int SaltOf(int slot)
    {
        int mixed = Engine.SeedOf(Options.Seed) ^ (slot * 0x01010101);
        return mixed == 0 ? slot : mixed;
    }

    /// <summary>The rows of a pattern number, 0 when there is no such pattern.</summary>
    internal int RowsOf(int pattern) => pattern >= 0 && pattern < Module.Patterns.Length ? Module.Patterns[pattern].Rows : 0;

    /// <summary>The weight of a row in 1/2^24.</summary>
    internal long WeightOf(int pattern, int row)
    {
        ImmutableArray<uint> swing = Profile.Swing;
        if (pattern >= 0 && pattern < Module.Patterns.Length && Module.Patterns[pattern].Swing.Length > 0) swing = Module.Patterns[pattern].Swing;
        return swing.Length == 0 ? 1L << 24 : Math.Max(1L, swing[row % swing.Length]);
    }

    /// <summary>The rows of a beat in a pattern.</summary>
    internal int BeatOf(int pattern)
    {
        int rows = pattern >= 0 && pattern < Module.Patterns.Length ? Module.Patterns[pattern].RowsPerBeat : 0;
        return Math.Max(1, rows > 0 ? rows : Profile.RowsPerBeat);
    }

    /// <summary>The sample that a note plays: through the map of the instrument, or the number itself without instruments. 0 is none.</summary>
    internal int SampleOf(int instrument, int note)
    {
        if (!ByInstruments) return instrument > 0 && instrument < Samples.Length ? instrument : 0;
        if (instrument <= 0 || instrument >= Instruments.Length || note < 1 || note > 120) return 0;
        ImmutableArray<NoteMapEntry> map = Instruments[instrument].Source.Map;
        if (note > map.Length) return 0;
        int sample = map[note - 1].Sample;
        return sample < Samples.Length ? sample : 0;
    }

    /// <summary>The note that a key plays by the map of the instrument.</summary>
    internal int NoteOf(int instrument, int note)
    {
        if (!ByInstruments || instrument <= 0 || instrument >= Instruments.Length || note < 1 || note > 120) return note;
        ImmutableArray<NoteMapEntry> map = Instruments[instrument].Source.Map;
        if (note > map.Length) return note;
        int mapped = map[note - 1].Note;
        return mapped == 0 ? note : mapped;
    }

    /// <summary>The tuning of an instrument, or null.</summary>
    internal TrackerTuning? TuningOf(int instrument)
    {
        if (!IsMptm || instrument <= 0 || instrument >= Instruments.Length) return null;
        int number = Instruments[instrument].Source.Tuning ?? 0;
        return number > 0 && number <= Module.Tunings.Length ? Module.Tunings[number - 1] : null;
    }
}
