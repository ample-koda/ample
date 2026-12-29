// After OpenMPT soundlib/Load_xm.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
using Ample.Tracker.Foundations;
using Ample.Tracker.Playing;

namespace Ample.Tracker.Formats;

/// <summary>A module that fits a flavour, and what a writer cannot see in it.</summary>
internal sealed class FittedModule
{
    /// <summary>Makes it.</summary>
    internal FittedModule(TrackerModule module, int[] owned)
    {
        Module = module;
        Owned = owned;
    }

    /// <summary>The module.</summary>
    internal TrackerModule Module { get; }

    /// <summary>For XM: how many of the samples, in their order, belong to each instrument.</summary>
    internal int[] Owned { get; }
}

/// <summary>Makes of a module exactly what a file of a flavour will hold, and lists everything that this changes. The writers write the
/// result without another decision, and a reader gives it back.</summary>
internal sealed class TargetFit
{
    private const int MostText = 65000;
    private readonly TrackerModule source;
    private readonly TrackerModule m;
    private readonly FlavourRules rules;
    private readonly LossList losses;
    private readonly CancellationToken token;
    private readonly ModuleDraft d;
    private readonly string name;
    private readonly bool own;
    private readonly bool isIt;
    private readonly CodePage page;
    private double tempoFactor = 1;
    private TrackerProfile wanted;

    private TargetFit(TrackerModule source, TrackerModule converted, FlavourRules rules, LossList losses, CancellationToken token)
    {
        this.source = source;
        m = converted;
        this.rules = rules;
        this.losses = losses;
        this.token = token;
        name = FormatRules.Of(rules.Format).Name;
        own = source.Profile.Format == rules.Format;
        isIt = rules.Format is TrackerFormat.It or TrackerFormat.Mptm;
        page = FitText.PageOf(rules, m.Profile);
        wanted = m.Profile;
        d = new ModuleDraft(m.Profile) { MadeWith = m.MadeWith, SavedWith = m.SavedWith };
        d.Channels.AddRange(m.Channels);
        d.Patterns.AddRange(m.Patterns);
    }

    /// <summary>Fits a module.</summary>
    /// <param name="source">The module as it is.</param>
    /// <param name="converted">The same with the effects, notes and rules of the target format.</param>
    /// <param name="rules">The flavour.</param>
    /// <param name="sequence">Which sequence is written where a file holds one.</param>
    /// <param name="losses">The list that grows.</param>
    /// <param name="token">Stops the work.</param>
    internal static FittedModule Fit(TrackerModule source, TrackerModule converted, FlavourRules rules, int sequence, LossList losses, CancellationToken token) =>
        new TargetFit(source, converted, rules, losses, token).Run(sequence);

    private string Dialect => $"{name} ({rules.Flavour})";

    private static TrackerPlace Song => TrackerPlace.None;

    private FittedModule Run(int sequence)
    {
        Sequences(sequence);
        Texts();
        Parts();
        Width();
        ModStart();
        Samples();
        Instruments();
        token.ThrowIfCancellationRequested();
        if (rules.Format == TrackerFormat.S3m) RateFit.Run(d, losses);
        Cells();
        if (rules.Format == TrackerFormat.S3m) MixedChannels();
        PatternSettings();
        if (rules.Format != TrackerFormat.Mptm) Orders(sequence);
        ModEnd();
        if (rules.Format != TrackerFormat.Mod) Keep(ProfileFit.Of(d.Profile, rules));
        Strips();
        Limits();
        Extras();
        return new FittedModule(d.Build() with { RawPeriods = [.. Periods()] }, [.. d.Owned]);
    }

    private void Keep(TrackerProfile next)
    {
        ProfileFit.Tell(d.Profile, next, Dialect, m, losses);
        d.Profile = next;
    }

    // A MOD has no name of its rules: the mark that its channels give says which they are. What the samples need of them is asked first.
    private void ModStart()
    {
        if (rules.Format != TrackerFormat.Mod) return;
        wanted = d.Profile;
        string next = ProfileFit.ModName(wanted.Name, d.Channels.Count, d.Patterns.Count);
        TrackerProfile made = Profiles.Of(next)! with { SamplePreAmp = ModReader.Gain(d.Channels.Count) };
        d.Profile = Profiles.With(made, Quirk.ModOneShotLoops, next == "protracker-2.3" && wanted.Quirks.Has(Quirk.ModOneShotLoops));
    }

    // With the cells and the samples as they will stand in the file, the rules are those that a reader finds in them.
    private void ModEnd()
    {
        if (rules.Format != TrackerFormat.Mod) return;
        int channels = d.Channels.Count;
        string next = d.Profile.Name, mark = ModRules.Mark(next, channels, d.Patterns.Count);
        bool first = d.Profile.Quirks.Has(Quirk.ModOneShotLoops);
        ModFacts facts = Facts(mark);
        if (facts.SevenBit)
        {
            // players double a pan that never goes past the middle; the short form of the effect they leave alone
            ShortPans();
            facts = Facts(mark);
        }

        TrackerPlace? changed = ModRules.Mean(d.Patterns, next, mark, facts);
        if (changed is not null)
        {
            string what = next == "startrekker" ? "Extended effects and tempos: StarTrekker does not have them."
                : "Pattern breaks to another row than the first: in a file with so few kinds of effects players take them for those of NoiseTracker.";
            losses.Add(what, changed.Value, true);
            facts = Facts(mark);
        }

        if (ModRules.IsByScreen(mark, facts, d.Patterns, d.Orders)) next = "protracker-vblank";
        TrackerProfile made = ModRules.Of(next, mark, channels, ModRules.Restart(d.Restart, channels, first), facts);
        d.Profile = wanted;
        Keep(made);
        if (first && !made.Quirks.Has(Quirk.ModOneShotLoops)) Samples();
    }

    private ModFacts Facts(string mark)
    {
        ModFacts facts = new ModFacts();
        facts.Cells(d.Patterns, mark == "FLT8");
        foreach (TrackerSample s in d.Samples) facts.Sample(s.Frames / 2, 1, s.Volume);
        return facts;
    }

    private void ShortPans()
    {
        for (int n = 0; n < d.Patterns.Count; n++)
        {
            TrackerPattern p = d.Patterns[n];
            TrackerCell[] cells = [.. p.Cells];
            for (int i = 0; i < cells.Length; i++)
            {
                if (cells[i].Effect != TrackerEffect.Panning8) continue;
                cells[i] = cells[i] with { Effect = TrackerEffect.ModExtended, Param = (ushort)(0x80 | Math.Min(15, (cells[i].Param + 8) / 17)) };
                losses.Add("Pans that never go right of the middle are written in 16 steps: players take the fine ones for those of an old program and double them.",
                    new TrackerPlace(Pattern: n, Row: i / p.Channels, Channel: i % p.Channels + 1), true);
            }

            d.Patterns[n] = p with { Cells = [.. cells] };
        }
    }

    // ---- Sequences and the start of the song ----

    private void Sequences(int sequence)
    {
        if (rules.Format == TrackerFormat.Mptm)
        {
            for (int i = 0; i < m.Sequences.Length; i++)
            {
                TrackerSequence s = m.Sequences[i];
                TrackerPlace place = new TrackerPlace(Sequence: i);
                if (s.Orders.Length > rules.Orders) losses.Refuse($"Sequence {i} has {s.Orders.Length} orders; {name} holds at most {rules.Orders}.", place);
                string kept = FitText.Unicode(s.Name, 4096);
                if (kept != s.Name) losses.Add("Names that are too long or have letters that the format does not know are cut or get question marks.", place, false);
                d.Sequences.Add(s with { Name = kept, Restart = s.Restart < s.Orders.Length ? s.Restart : 0, Speed = Math.Clamp(s.Speed, 1, 255) });
            }

            if (d.Sequences.Count > ModelLimits.Sequences) losses.Refuse($"{d.Sequences.Count} sequences are more than {name} holds: at most {ModelLimits.Sequences}.", Song);
            return;
        }

        if (sequence < 0 || sequence >= Math.Max(1, m.Sequences.Length))
        {
            losses.Refuse($"The song has no sequence {sequence}.", new TrackerPlace(Sequence: sequence));
            return;
        }

        if (m.Sequences.Length == 0) return;
        for (int i = 0; i < m.Sequences.Length; i++)
        {
            if (i != sequence) losses.Add($"Other sequences: {name} holds one song. Each of them can be written to a file of its own.", new TrackerPlace(Sequence: i), false);
        }

        TrackerSequence chosen = m.Sequences[sequence];
        if (chosen.Name.Length > 0) losses.Add($"The name of a sequence: {name} does not have it.", new TrackerPlace(Sequence: sequence), false);
        d.Orders.AddRange(chosen.Orders);
        d.Restart = chosen.Restart;
        d.Speed = chosen.Speed;
        d.Tempo = chosen.Tempo;
        Clock(sequence);
    }

    // The speed and the tempo in the numbers that the head of the file, or an effect, can have.
    private void Clock(int sequence)
    {
        TrackerProfile p = m.Profile;
        double tempo = d.Tempo / 10000.0;
        if (!rules.Extended && p.Tempo != TempoMode.Classic)
        {
            int beat = p.RowsPerBeat == 0 ? 4 : p.RowsPerBeat;
            tempoFactor = p.Tempo == TempoMode.Alternative ? 2.5 : d.Speed * beat / 24.0;
            tempo *= tempoFactor;
            string way = p.Tempo == TempoMode.Alternative ? "alternative" : "modern";
            losses.Song($"The {way} way to count the tempo: {Dialect} has the old one only, so the tempos are worked out for the speed at the start.", true);
        }

        if (!rules.Extended && p.Swing.Length > 0) losses.Song($"The swing of the rows: {Dialect} does not have it, so all rows are as long.", true);
        if (rules.Extended && p.Swing.Length > 0 && Math.Max(1, p.RowsPerBeat) % p.Swing.Length != 0)
        {
            losses.Song($"The swing of the rows: {Dialect} has one weight for each row of a beat, so the pattern of the weights starts again at every beat.", true);
        }

        int most = rules.Format switch
        {
            TrackerFormat.S3m => 254,
            TrackerFormat.Mod => 31,
            TrackerFormat.Xm => own ? 255 : 31,
            _ => 255,
        };
        int speed = Math.Clamp(d.Speed, 1, most);
        if (speed != d.Speed) losses.Song($"The speed {d.Speed} becomes {speed}: {name} has 1 to {most}.", true);
        d.Speed = speed;
        int low = rules.Extended ? 1 : rules.Format == TrackerFormat.S3m ? 33 : rules.Format == TrackerFormat.It ? 31 : 32;
        int high = rules.Extended || rules.Format == TrackerFormat.Xm ? 1000 : 255;
        double nearest = rules.Extended ? Math.Floor(tempo * 10000 + 0.5) / 10000 : Math.Floor(tempo + 0.5), written = Math.Clamp(nearest, low, high);
        d.Tempo = (int)Math.Floor(written * 10000 + 0.5);
        if (written == tempo) return;
        long drift = Drift(sequence, tempo, written);
        string has = $"{Dialect} has whole numbers from {low} to {high}";
        losses.Song($"The tempo {Num.Fixed(tempo, 4)} becomes {Num.Text((long)written)}: {has}. The song gets {drift} ms longer or shorter.", true);
    }

    // How much the length of the song changes when all of it goes at another tempo.
    private long Drift(int sequence, double before, double after)
    {
        TrackerPlan plan = TrackerPlayer.Prepare(source, new TrackerPlayOptions { Sequence = sequence }, TrackerLimits.Default, token);
        return (long)Math.Floor(Math.Abs(plan.SongFrames / 44.1 * (before / after - 1)) + 0.5);
    }

    private void Orders(int sequence)
    {
        OrderFit fit = new OrderFit(rules, d, source.Profile.Format is TrackerFormat.Mod or TrackerFormat.S3m, losses);
        fit.Run();
        if (rules.Format == TrackerFormat.S3m || (rules.Format == TrackerFormat.It && !rules.Extended)) fit.WriteRestart();
        if (rules.Format == TrackerFormat.Mod && d.Restart == 120 && d.Channels.Count == 4)
        {
            losses.Song("The song starts again at order 120, which means the start in a MOD.", true);
            d.Restart = 0;
        }

        if (rules.Format == TrackerFormat.Mod)
        {
            if (d.Speed != 6 && !fit.WriteStart(TrackerEffect.Speed, d.Speed)) NoStart("speed", sequence);
            if (d.Tempo != 1250000 && !fit.WriteStart(TrackerEffect.Tempo, d.Tempo / 10000)) NoStart("tempo", sequence);
            d.Speed = 6;
            d.Tempo = 1250000;
        }

        if (rules.Format != TrackerFormat.Xm || rules.Extended || d.Profile.GlobalVolume == 256) return;
        if (d.Profile.GlobalVolume % 4 != 0) losses.Song($"The global volume at the start is rounded to the 65 steps of {name}.", true);
        if (!fit.WriteStart(TrackerEffect.GlobalVolume, Math.Min(64, (d.Profile.GlobalVolume + 2) / 4))) NoStart("global volume", sequence);
        d.Profile = d.Profile with { GlobalVolume = 256 };
    }

    private void NoStart(string what, int sequence) =>
        losses.Add($"The {what} at the start: {Dialect} has it as an effect only, and the first row has no free place for it.", new TrackerPlace(Sequence: sequence, Order: 0, Row: 0), true);

    // ---- Texts and the parts of the song ----

    private void Texts()
    {
        int length = rules.Format switch
        {
            TrackerFormat.S3m => 28,
            TrackerFormat.It or TrackerFormat.Mptm => 26,
            _ => 20,
        };
        d.Title = FitText.Field(m.Title, length, page, losses, new TrackerPlace(Field: "title"));
        if (rules.Extended) d.Artist = FitText.Unicode(m.Artist, MostText);
        else if (m.Artist.Length > 0) losses.Song($"The name of the artist: {Dialect} does not have it.", false);
        if (isIt || rules.Extended) d.Message = FitText.Message(m.Message, page, MostText, losses);
        else if (m.Message.Length > 0) losses.Song($"The message of the song: {Dialect} does not have it.", false);
        if (isIt) d.EditHistory.AddRange(History());
        else if (m.EditHistory.Length > 0) losses.Song($"The edit history: {name} does not have it.", false);
    }

    private List<string> History()
    {
        List<string> kept = [];
        foreach (string line in m.EditHistory)
        {
            string back = ItHistory.Back(line);
            if (back.Length > 0) kept.Add(back);
            if (back != line) losses.Song("Lines of the edit history that are no date, time and number of seconds as IT has them.", false);
        }

        return kept;
    }

    private void Parts()
    {
        if (rules.Extended)
        {
            foreach (TrackerPlugin p in m.Plugins)
            {
                if (p.Magic == 0 && p.Id == 0) continue;
                TrackerPlace place = new TrackerPlace(Field: $"plugin {p.Slot}");
                bool far = p.Output > 128;
                if (far) losses.Add($"The output of a plugin to a slot over 128: {name} has no number for it, so it goes to the mix.", place, true);
                string title = FitText.Field(p.Name, 32, CodePage.Windows, losses, place), library = FitText.Field(p.Library, 64, CodePage.Windows, losses, place);
                d.Plugins.Add(p with { Output = far ? 0 : p.Output, Name = title, Library = library });
            }

            d.MidiMappings = m.MidiMappings.ToArray();
            if (d.MidiMappings.Length > 65535) losses.Refuse($"The MIDI mappings are too large for {name}.", Song);
        }
        else
        {
            foreach (TrackerPlugin p in m.Plugins) losses.Add($"Plugins: {Dialect} does not have them.", new TrackerPlace(Field: $"plugin {p.Slot}"), true);
            if (m.MidiMappings.Length > 0) losses.Song($"The MIDI mappings: {Dialect} does not have them.", false);
        }

        if (isIt || rules.Extended)
        {
            d.Macros = new TrackerMidiMacros([.. Macros(m.Macros.Global)], [.. Macros(m.Macros.Parametered)], [.. Macros(m.Macros.Fixed)]);
        }
        else if (!SameMacros(m.Macros, ModuleFacts.Macros) || (rules.Format == TrackerFormat.Xm && ProfileFit.HasMacroEffects(m)))
        {
            // the reader makes the macros of a file of FastTracker 2 silent, as OpenMPT does (Load_xm.cpp 1058-1063)
            if (rules.Format == TrackerFormat.Xm) d.Macros = ModuleDraft.Quiet(ModuleFacts.Macros, m.Patterns);
            losses.Song($"The macros of the effects Zxx: {Dialect} does not have them.", true);
        }

        if (rules.Format != TrackerFormat.Mptm)
        {
            for (int i = 0; i < m.Tunings.Length; i++) losses.Add($"Tunings: {name} does not have them.", new TrackerPlace(Field: $"tuning {i + 1}"), true);
            return;
        }

        List<string> names = [];
        foreach (TrackerTuning t in m.Tunings) d.Tunings.Add(Tuning(t, names));
    }

    private List<string> Macros(IReadOnlyList<string> all)
    {
        List<string> kept = [];
        foreach (string text in all)
        {
            string back = TextCodec.Decode(TextCodec.Encode(text, CodePage.Latin1, 32).Data, CodePage.Latin1);
            if (back != text) losses.Song("Macros of more than 32 letters are cut.", true);
            kept.Add(back);
        }

        return kept;
    }

    /// <summary>Whether two sets of macros say the same.</summary>
    internal static bool SameMacros(TrackerMidiMacros a, TrackerMidiMacros b) =>
        SameTexts(a.Global, b.Global) && SameTexts(a.Parametered, b.Parametered) && SameTexts(a.Fixed, b.Fixed);

    private static bool SameTexts(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i] != b[i]) return false;
        }

        return true;
    }

    // Instruments find their tuning by its name: two of one name would be one.
    private TrackerTuning Tuning(TrackerTuning t, List<string> names)
    {
        TrackerTuning low = TuningRatios.FromLowest(t);
        string kept = FitText.Unicode(t.Name, 200);
        for (int n = 2; names.IndexOf(kept) >= 0; n++) kept = $"{FitText.Unicode(t.Name, 200)} ({n})";
        if (kept != t.Name) losses.Add("Names of tunings that are too long or used twice get another name.", new TrackerPlace(Field: $"tuning {names.Count + 1}"), false);
        names.Add(kept);
        List<double> ratios = [];
        foreach (double r in low.Ratios) ratios.Add((float)r);
        List<TuningName> words = [];
        foreach (TuningName w in t.NoteNames) words.Add(new TuningName(w.Index, FitText.Unicode(w.Name, 255)));
        return low with { Name = kept, Ratios = [.. ratios], GroupRatio = (float)t.GroupRatio, NoteNames = [.. ModuleDraft.SortNames(words)] };
    }

    // ---- Sounds ----

    private void Samples()
    {
        List<TrackerSample> all = [.. m.Samples];
        while (all.Count > rules.Samples && IsNothing(all[all.Count - 1])) all.RemoveAt(all.Count - 1);
        SampleFit fit = new SampleFit(rules, d.Profile, own, losses) { Four = d.Channels.Count == 4 };
        d.Samples.Clear();
        for (int i = 0; i < all.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            d.Samples.Add(fit.Fit(all[i], i + 1));
        }

        if (rules.Format != TrackerFormat.Mod) return;
        int rate = FormatConversion.ModRate(d.Profile.Name);
        while (d.Samples.Count < 31) d.Samples.Add(new TrackerSample { C5Rate = rate });
        for (int i = 0; i < d.Samples.Count; i++) d.Samples[i] = d.Samples[i] with { C5Rate = rate };
    }

    private static bool IsNothing(TrackerSample s) => s.Frames == 0 && s.Opl is null && s.ExternalPath is null && s.Name.Length == 0;

    private void Instruments()
    {
        if (rules.Instruments == 0) return;
        List<TrackerInstrument> all = [.. m.Instruments];
        while (all.Count > rules.Instruments && all[all.Count - 1].Map.Length == 0 && all[all.Count - 1].Name.Length == 0) all.RemoveAt(all.Count - 1);
        d.Instruments.AddRange(all);
        new InstrumentFit(rules, d, losses).Run();
    }

    // ---- Patterns ----

    // The highest channel with something in it, counted from 1.
    private int Used()
    {
        int used = 0;
        foreach (TrackerPattern p in d.Patterns)
        {
            for (int i = 0; i < p.Cells.Length; i++)
            {
                TrackerCell c = p.Cells[i];
                if (c.Note == 0 && c.Instrument == 0 && c.VolumeCommand == VolumeCommand.None && c.Effect == TrackerEffect.None && c.Param == 0) continue;
                used = Math.Max(used, i % p.Channels + 1);
            }
        }

        return used;
    }

    private void Width()
    {
        int count = d.Channels.Count, used = Used();
        if (count > rules.Channels) count = Math.Max(used, rules.Channels);
        if (count > rules.Channels)
        {
            losses.Refuse($"{count} channels are more than {Dialect} holds: at most {rules.Channels}.", new TrackerPlace(Channel: rules.Channels + 1));
            count = rules.Channels;
        }

        if (rules.Format == TrackerFormat.Mod && rules.Flavour == "pt") count = 4;
        if (rules.Format == TrackerFormat.Xm && !rules.Extended && !own) count += count % 2;
        if (rules.Format == TrackerFormat.It && !rules.Extended && count == 64) count = Math.Max(used, Unlike());
        count = Math.Max(count, 1);
        d.NeedChannels(count);
        while (d.Channels.Count > count) d.Channels.RemoveAt(d.Channels.Count - 1);
        for (int p = 0; p < d.Patterns.Count; p++) d.Patterns[p] = ModuleDraft.Widen(d.Patterns[p], count);
    }

    // An IT file with settings for all 64 channels: the last ones that are all alike do not count when they are empty.
    private int Unlike()
    {
        int count = 64;
        while (count > 1 && Same(d.Channels[count - 1], d.Channels[63])) count--;
        return count;
    }

    private static bool Same(TrackerChannel a, TrackerChannel b) => a.Pan == b.Pan && a.Volume == b.Volume && a.Surround == b.Surround && a.Muted == b.Muted;

    private void Cells()
    {
        for (int p = 0; p < d.Patterns.Count; p++)
        {
            token.ThrowIfCancellationRequested();
            TrackerPattern old = d.Patterns[p];
            TrackerCell[]? cells = null;
            for (int i = 0; i < old.Cells.Length; i++)
            {
                TrackerCell c = old.Cells[i];
                if (c.Note == 0 && c.Instrument == 0 && c.VolumeCommand == VolumeCommand.None && c.Volume == 0 && c.Effect == TrackerEffect.None && c.Param == 0) continue;
                TrackerCell made = Cell(c, new TrackerPlace(Pattern: p, Row: i / old.Channels, Channel: i % old.Channels + 1));
                if (made == c) continue;
                if (cells is null) cells = [.. old.Cells];
                cells[i] = made;
            }

            if (cells is not null) d.Patterns[p] = old with { Cells = [.. cells] };
        }
    }

    // Scream Tracker 3 gives a channel to samples or to the FM chip. The file holds both and other players play both, so this is said and nothing changes.
    private void MixedChannels()
    {
        int[] first = new int[d.Channels.Count];
        for (int p = 0; p < d.Patterns.Count; p++)
        {
            TrackerPattern pattern = d.Patterns[p];
            for (int i = 0; i < pattern.Cells.Length; i++)
            {
                int number = pattern.Cells[i].Instrument, channel = i % pattern.Channels;
                if (number < 1 || number > d.Samples.Count) continue;
                TrackerSample sample = d.Samples[number - 1];
                if (sample.Opl is null && sample.Frames == 0) continue;
                int kind = sample.Opl is null ? 1 : 2;
                if (first[channel] == 0) first[channel] = kind;
                if (first[channel] == kind || first[channel] == 3) continue;
                first[channel] = 3;
                losses.Add("Channels that play samples and FM instruments: Scream Tracker 3 does not support that. OpenMPT plays them.",
                    new TrackerPlace(Pattern: p, Row: i / pattern.Channels, Channel: channel + 1), false);
            }
        }
    }

    private TrackerCell Cell(TrackerCell cell, TrackerPlace place)
    {
        TrackerCell c = CellBytes.Tidy(rules.Format, cell);
        if (TrackerNote.IsParameter(c.Note) && rules.Format == TrackerFormat.Mptm)
            return new TrackerCell(c.Note, c.Instrument, VolumeCommand.None, (ushort)Math.Min((int)c.Volume, 999), TrackerEffect.None, (ushort)Math.Min((int)c.Param, 999));
        if (tempoFactor != 1 && c.Effect == TrackerEffect.Tempo && c.Param >= 32) c = c with { Param = (ushort)Math.Clamp((int)Math.Floor(c.Param * tempoFactor + 0.5), 32, 255) };
        if (!own && rules.Flavour == "pt" && TrackerNote.IsNote(c.Note) && (c.Note < FlavourRules.LowPaula || c.Note > FlavourRules.HighPaula))
        {
            losses.Add("Notes outside C-4 to B-6, which ProTracker does not have, are left out.", place, true);
            c = c with { Note = TrackerNote.None, Instrument = 0 };
        }

        TrackerCell back = CellBytes.Back(rules.Format, CellBytes.Of(rules.Format, c));
        if (back != c) losses.Add($"Cells with a note, a number or a command that {name} has no bytes for: that part is left out.", place, true);
        return back;
    }

    private void PatternSettings()
    {
        bool all = rules.Format == TrackerFormat.Mptm;
        for (int i = 0; i < d.Patterns.Count; i++)
        {
            TrackerPattern p = d.Patterns[i];
            TrackerPlace place = new TrackerPlace(Pattern: i);
            string kept = rules.Extended ? FitText.Field(p.Name, 32, page, losses, place) : "";
            if (!rules.Extended && p.Name.Length > 0) losses.Add($"The names of patterns: {Dialect} does not have them.", place, false);
            if (!all && (p.Color is not null || p.RowsPerBeat != 0 || p.RowsPerMeasure != 0)) losses.Add($"The colour and the beat of patterns: {name} does not have them.", place, false);
            if (!all && p.Swing.Length > 0) losses.Add($"The swing of patterns: {name} does not have it.", place, true);
            bool there = p.Exists || !isIt || p.Rows != 64 || !IsEmpty(p);
            int beat = p.RowsPerBeat, measure = p.RowsPerMeasure;
            if (all && (beat != 0 || measure != 0 || p.Swing.Length > 0) && (beat == 0 || measure < beat))
            {
                // OpenMPT takes a beat only with a measure that is not shorter, and a swing only with a beat
                if (beat == 0) beat = Math.Max(1, d.Profile.RowsPerBeat);
                if (measure == 0) measure = d.Profile.RowsPerMeasure;
                measure = Math.Max(measure, beat);
                losses.Add($"The beat of patterns: {name} has it only together with a measure, so both are written.", place, false);
            }

            if (kept == p.Name && all && there == p.Exists && beat == p.RowsPerBeat && measure == p.RowsPerMeasure) continue;
            d.Patterns[i] = new TrackerPattern(p.Rows, p.Channels, p.Cells)
            {
                Name = kept,
                Exists = there,
                Color = all ? p.Color : null,
                RowsPerBeat = all ? beat : 0,
                RowsPerMeasure = all ? measure : 0,
                Swing = all ? p.Swing : [],
            };
        }
    }

    private static bool IsEmpty(TrackerPattern p)
    {
        foreach (TrackerCell c in p.Cells)
        {
            if (c.Note != 0 || c.Instrument != 0 || c.VolumeCommand != VolumeCommand.None || c.Effect != TrackerEffect.None || c.Param != 0) return false;
        }

        return true;
    }

    // Whether a period stands later in a file than another one.
    private static bool Behind(RawPeriod a, RawPeriod b) =>
        a.Pattern != b.Pattern ? a.Pattern > b.Pattern : a.Row != b.Row ? a.Row > b.Row : a.Channel > b.Channel;

    // The periods of a MOD that no note of the table has, where the cell still has the note that they are nearest to.
    private List<RawPeriod> Periods()
    {
        List<RawPeriod> kept = [];
        if (rules.Format != TrackerFormat.Mod || !own) return kept;
        foreach (RawPeriod r in m.RawPeriods)
        {
            if (r.Pattern >= d.Patterns.Count || r.Channel < 1 || r.Channel > d.Channels.Count) continue;
            int note = d.Patterns[r.Pattern].Cells[r.Row * d.Channels.Count + r.Channel - 1].Note, period = r.Value & 0xFFF;
            if (note != (period == 0 ? 0 : ModReader.NoteOf(period))) continue;
            if (ModReader.PeriodOf(note) == period && (r.Value & 0xE000) == 0) continue;
            int at = kept.Count;
            while (at > 0 && Behind(kept[at - 1], r)) at--;
            kept.Insert(at, r);
        }

        return kept;
    }

    // ---- Channels ----

    // What only an unused channel has is let go without a word.
    private void Strips()
    {
        int used = Used();
        for (int i = 0; i < d.Channels.Count; i++)
        {
            TrackerChannel c = d.Channels[i];
            TrackerPlace place = new TrackerPlace(Channel: i + 1);
            bool plays = i < used;
            string kept = rules.Extended ? FitText.Field(c.Name, 20, page, losses, place) : "";
            if (!rules.Extended && c.Name.Length > 0) losses.Add($"The names of channels: {Dialect} does not have them.", place, false);
            if (!rules.Extended && c.Color is not null) losses.Add($"The colours of channels: {Dialect} does not have them.", place, false);
            if (!rules.Extended && c.Plugin != 0) losses.Add($"The plugins of channels: {Dialect} does not have them.", place, true);
            TrackerChannel made = Strip(c, i, place, plays) with { Name = kept, Color = rules.Extended ? c.Color : null, Plugin = rules.Extended ? c.Plugin : 0 };
            if (made.Volume != c.Volume && plays) losses.Add($"The volume of channels: {name} does not have it.", place, true);
            if (made.Surround != c.Surround && plays) losses.Add($"The surround of channels: {name} does not have it.", place, true);
            if (made.Muted != c.Muted && plays) losses.Add($"Channels that are off: {name} has no such setting, so they play.", place, true);
            d.Channels[i] = made;
        }
    }

    private TrackerChannel Strip(TrackerChannel c, int index, TrackerPlace place, bool plays)
    {
        switch (rules.Format)
        {
            case TrackerFormat.Mod:
                int side = index % 4 is 0 or 3 ? 0 : 256;
                if (plays && c.Pan != side) losses.Add($"The pan of channels: in a {name} the first and the last of every four are left and the others right.", place, true);
                return new TrackerChannel("", side);
            case TrackerFormat.Xm:
                if (plays && own && c.Pan != 128) losses.Add($"The pan of channels: {name} does not have it.", place, true);
                return new TrackerChannel();
            case TrackerFormat.S3m:
                return S3mStrip(c, index, place, plays);
            default:
                int pan = c.Surround ? 128 : (c.Pan + 2) / 4 * 4;
                if (plays && pan != c.Pan && !c.Surround) losses.Add($"The pan of channels is rounded to the 65 places of {name}.", place, true);
                return new TrackerChannel("", pan, Math.Clamp(c.Volume, 0, 64), c.Surround, c.Muted);
        }
    }

    private TrackerChannel S3mStrip(TrackerChannel c, int index, TrackerPlace place, bool plays)
    {
        int type = c.S3mType;
        if (type == 255 && (!c.Muted || !plays)) type = index % 16;
        type = c.Muted ? type | 128 : type & 127;
        int pan = S3mPan.Nearest(c.Pan, type, m.Profile.Stereo);
        if (plays && pan != c.Pan) losses.Add($"The pan of channels is rounded to the 16 places of {name}.", place, true);
        return new TrackerChannel("", pan, 64, false, c.Muted, 0, null, (byte)type);
    }

    // ---- Limits ----

    private void Over(int count, string what, int most, TrackerPlace place)
    {
        if (count > most) losses.Refuse($"{count} {what} are more than {Dialect} holds: at most {most}.", place);
    }

    private void Limits()
    {
        while (d.Patterns.Count > rules.Patterns && IsEmpty(d.Patterns[d.Patterns.Count - 1]) && !IsOrdered(d.Patterns.Count - 1)) d.Patterns.RemoveAt(d.Patterns.Count - 1);
        Over(d.Patterns.Count, "patterns", rules.Patterns, new TrackerPlace(Pattern: rules.Patterns));
        Over(d.Orders.Count, "orders", rules.Orders, new TrackerPlace(Sequence: 0, Order: rules.Orders));
        Over(d.Samples.Count, "samples", rules.Samples, new TrackerPlace(Field: $"sample {rules.Samples + 1}"));
        Over(d.Instruments.Count, "instruments", rules.Instruments, new TrackerPlace(Field: $"instrument {rules.Instruments + 1}"));
        long bytes = 0;
        foreach (TrackerSample s in d.Samples) bytes += (long)s.Frames * s.Channels * 2;
        if (bytes > 1L << 30) losses.Refuse("The samples are too large for one file.", Song);
        if (rules.Format == TrackerFormat.Mod) Unordered();
    }

    private bool IsOrdered(int pattern) => d.Orders.IndexOf((ushort)pattern) >= 0;

    // A MOD has as many patterns as the highest number among its 128 orders says: the ones behind the song have to name it.
    private void Unordered()
    {
        int highest = 0;
        foreach (ushort o in d.Orders) highest = Math.Max(highest, o);
        if (d.Orders.Count < 128) return;
        while (d.Patterns.Count > highest + 1)
        {
            int last = d.Patterns.Count - 1;
            if (!IsEmpty(d.Patterns[last]))
                losses.Add("Patterns that the song does not play: a MOD with 128 orders has no place to name them.", new TrackerPlace(Pattern: last), false);
            d.Patterns.RemoveAt(d.Patterns.Count - 1);
        }
    }

    // ---- What AMPLE does not know ----

    private void Extras()
    {
        foreach (TrackerExtra e in source.Extras)
        {
            if (own && Holds(e)) continue;
            losses.Add($"Parts of the file that AMPLE does not know: {Dialect} has no place for them.", new TrackerPlace(Chunk: e.Id), false);
        }

        if (!own) return;
        ExtraPlace[] places = [ExtraPlace.Reserved, ExtraPlace.Instruments, ExtraPlace.Song, ExtraPlace.Container, ExtraPlace.End];
        foreach (ExtraPlace place in places)
        {
            List<TrackerExtra> here = [];
            foreach (TrackerExtra e in source.Extras)
            {
                if (e.Place == place && Holds(e)) here.Add(e);
            }

            int first = d.Extras.Count;
            foreach (TrackerExtra e in here)
            {
                if (IsEarly(e)) d.Extras.Add(Current(e));
            }

            foreach (TrackerExtra e in here)
            {
                if (!IsEarly(e)) d.Extras.Add(e);
            }

            for (int i = first; i < d.Extras.Count; i++)
            {
                if (d.Extras[i].Id != "current sequence") d.Extras[i] = d.Extras[i] with { Order = i - first };
            }
        }
    }

    // The ones that a file has among the parts that are known, and so before the others.
    private static bool IsEarly(TrackerExtra e) => (e.Id == ".FSM" && e.Place == ExtraPlace.Song) || (e.Place == ExtraPlace.Container && e.Id is "0" or "current sequence");

    private bool Holds(TrackerExtra e)
    {
        switch (e.Place)
        {
            case ExtraPlace.Reserved:
                return rules.Format is TrackerFormat.S3m or TrackerFormat.It or TrackerFormat.Mptm && !WriterMark.IsNeeded(m.Profile);
            case ExtraPlace.Instruments:
                return rules.Extended && d.Instruments.Count == source.Instruments.Length;
            case ExtraPlace.Song:
                return rules.Extended;
            case ExtraPlace.Container:
                if (e.Id == "0" && d.Tunings.Count > 0) return false;
                if (e.Id == "current sequence") return rules.Format == TrackerFormat.Mptm && e.Data.Length > 0 && e.Data.Span[0] < d.Sequences.Count;
                return rules.Format == TrackerFormat.Mptm;
            case ExtraPlace.End:
                return rules.Format != TrackerFormat.Mptm;
            default:
                return false;
        }
    }

    // The bits of behaviour that AMPLE does not know stay, the others follow the profile.
    private TrackerExtra Current(TrackerExtra e)
    {
        if (e.Id != ".FSM") return e;
        byte[] bits = e.Data.ToArray(), known = Profiles.StoredBits(m.Profile.Quirks);
        for (int q = 0; q < Quirk.Stored && q / 8 < bits.Length; q++)
        {
            int mark = 1 << (q % 8);
            bits[q / 8] = (byte)((bits[q / 8] & ~mark) | (known[q / 8] & mark));
        }

        return e with { Data = bits };
    }
}
