using Ample.Tracker.Formats;
using Ample.Tracker.Foundations;

namespace Ample.Tracker.Text;

/// <summary>Makes a module of the statements of a text.</summary>
internal sealed class TextAssembler
{
    private static readonly string[] Once = ["tracker", "title", "artist", "made-with", "origin", "format", "profile", "message", "macros", "midi-map", "history"];

    private readonly List<TextSection> sections;
    private readonly TrackerFormat format;
    private readonly TrackerSampleSource samples;
    private readonly TrackerLimits limits;
    private readonly IssueList issues;
    private readonly FormatRules rules;
    private readonly HashSet<string> seen = [];
    private readonly List<TextSection> patterns = [];
    private readonly List<TextSection> channels = [];
    private readonly List<TextSection> sampleSections = [];
    private readonly List<TextSection> instruments = [];
    private readonly List<TextSection> sequences = [];
    private readonly List<TextSection> tunings = [];
    private readonly List<TextSection> plugins = [];
    private readonly List<TrackerExtra> extras = [];
    private readonly List<RawPeriod> periods = [];
    private TrackerProfile profile;
    private int speed = 6;
    private int tempo = 1250000;
    private string title = "";
    private string artist = "";
    private string message = "";
    private string madeWith = "";
    private string savedWith = "";
    private TrackerMidiMacros macros = ModuleFacts.Macros;
    private byte[] midiMap = [];
    private List<string> history = [];
    private TrackerProvenance? origin;

    /// <summary>Makes it for the statements of a text.</summary>
    internal TextAssembler(List<TextSection> sections, TrackerFormat format, TrackerSampleSource samples, TrackerLimits limits, IssueList issues)
    {
        this.sections = sections;
        this.format = format;
        this.samples = samples;
        this.limits = limits;
        this.issues = issues;
        rules = FormatRules.Of(format);
        profile = Profiles.Of(Profiles.DefaultName(format))!;
    }

    // An issue of a statement with its place in the whole text.
    private void Pass(TextSection s, TrackerIssue i)
    {
        int right = i.Place.Line == 0 ? s.Indent : 0;
        issues.Put(i with { Place = i.Place with { Line = i.Place.Line + s.Line, Column = i.Place.Column + right, EndColumn = i.Place.EndColumn + right } });
    }

    private void Put(TextSection s, string code, TrackerSeverity severity, string what, Word? at, string? fix = null)
    {
        TrackerPlace place = at is null ? WordCursor.PlaceOf(s.Text, 0, s.Keyword.Length) : WordCursor.PlaceOf(s.Text, at.Start, at.End);
        Pass(s, new TrackerIssue(code, severity, what, place, fix));
    }

    /// <summary>The module.</summary>
    internal TrackerModule Make(CancellationToken token)
    {
        Version();
        foreach (TextSection s in sections)
        {
            if (s.Keyword == "profile" && s.Result!.Number >= 0) profile = Profiles.Of(Profiles.Names[s.Result.Number])! with { Format = format };
        }

        foreach (TextSection s in sections)
        {
            foreach (TrackerIssue i in s.Result!.Issues) Pass(s, i);
            if (Twice(s)) continue;
            Take(s, s.Result);
        }

        return Build(token);
    }

    private void Version()
    {
        if (sections.Count == 0 || sections[0].Keyword != "tracker")
        {
            TrackerPlace first = new(sections.Count == 0 ? 1 : sections[0].Line, 1, 2);
            issues.Error("AMP7001", "The first line of a tracker text is: tracker 1", first, "write tracker 1 as the first line");
            return;
        }

        int version = sections[0].Result!.Number;
        string wrong = version > TrackerText.Version
            ? $"This text is version {version}, made by a newer AMPLE; this one reads version {TrackerText.Version}."
            : $"There is no version {version} of the tracker text; it is tracker 1.";
        if (version > TrackerText.Version || version < 1) Put(sections[0], "AMP7002", TrackerSeverity.Error, wrong, sections[0].Result!.At);
    }

    // Whether a statement is there for the second time.
    private bool Twice(TextSection s)
    {
        bool numbered = s.Keyword is "pattern" or "channel" or "sample" or "instrument" or "sequence" or "tuning" or "plugin" or "raw-periods";
        if (!numbered && Array.IndexOf(Once, s.Keyword) < 0) return false;
        string name = numbered ? $"{s.Keyword} {s.Result!.Number}" : s.Keyword;
        if (numbered && s.Result!.Number < 0) return true;
        if (seen.Add(name)) return false;
        Put(s, "AMP7006", TrackerSeverity.Error, $"{name} is there twice; the first one counts.", s.Result!.At);
        return true;
    }

    private void Take(TextSection s, SectionResult r)
    {
        switch (r.Kind)
        {
            case "title":
                title = r.Text;
                break;
            case "artist":
                artist = r.Text;
                break;
            case "made-with":
                madeWith = r.Text;
                savedWith = r.Second;
                break;
            case "origin":
                origin = r.Origin;
                break;
            case "message":
                message = string.Join("\n", r.Lines);
                break;
            case "history":
                history = r.Lines;
                break;
            case "midi-map":
                midiMap = r.Data;
                break;
            case "macros":
                macros = r.Macros ?? macros;
                break;
            case "profile":
                foreach (SongValue v in r.Values) profile = Profiles.With(profile, (int)v.Number, v.Key == "+");
                break;
            case "flags":
                foreach (SongValue v in r.Values) Flag(s, v);
                break;
            case "song":
                foreach (SongValue v in r.Values) Song(s, v);
                break;
            case "pattern":
                if (r.Pattern is not null) patterns.Add(s);
                break;
            case "channel":
                channels.Add(s);
                break;
            case "sample":
                sampleSections.Add(s);
                break;
            case "instrument":
                instruments.Add(s);
                break;
            case "sequence":
                sequences.Add(s);
                break;
            case "tuning":
                tunings.Add(s);
                break;
            case "plugin":
                if (r.Plugin is not null) plugins.Add(s);
                break;
            case "chunk":
                extras.Add(r.Extra! with { Data = Bytes(s, r) });
                break;
            case "raw-periods":
                foreach (RawPeriod p in r.Periods) periods.Add(p);
                break;
            default:
                break;
        }
    }

    // The bytes of a part, from the text or from its file.
    private byte[] Bytes(TextSection s, SectionResult r)
    {
        if (r.DataPath.Length == 0) return r.Data;
        TrackerSampleBytes? file = samples(r.DataPath);
        if (file is not null) return file.Wav.ToArray();
        Put(s, "AMP7021", TrackerSeverity.Error, $"The file {r.DataPath} is not there.", null, "put the file back");
        return [];
    }

    private void Flag(TextSection s, SongValue v)
    {
        bool on = v.Number != 0;
        if (!seen.Add("flag " + v.Key)) Put(s, "AMP7006", TrackerSeverity.Error, $"The flag {v.Key} is there twice.", v.At);
        switch (v.Key)
        {
            case "stereo":
                profile = profile with { Stereo = on };
                break;
            case "linear-slides":
                bool xm = format == TrackerFormat.Xm;
                profile = profile with { Pitch = on ? (xm ? PitchLaw.Ft2Linear : PitchLaw.ItLinear) : (xm ? PitchLaw.Ft2Amiga : PitchLaw.ItPeriods) };
                break;
            case "amiga-limits":
                profile = profile with { AmigaLimits = on };
                break;
            case "fast-volume-slides":
                profile = profile with { FastVolumeSlides = on };
                break;
            case "old-effects":
                profile = profile with { OldEffects = on };
                break;
            case "compatible-gxx":
                profile = profile with { CompatibleGxx = on };
                break;
            case "extended-filter":
                profile = profile with { ExtendedFilterRange = on };
                break;
            case "vblank":
                profile = profile with { VBlank = on };
                break;
            case "instruments":
                profile = profile with { InstrumentMode = on };
                break;
            default:
                profile = profile with { PlayZeroVolume = on };
                break;
        }
    }

    private void Song(TextSection s, SongValue v)
    {
        string key = v.Key == "sample-gain" ? "mix" : v.Key;
        int n = (int)v.Number;
        if (!seen.Add("song " + key)) Put(s, "AMP7006", TrackerSeverity.Error, $"{key} is there twice; the last one counts.", v.At);
        switch (key)
        {
            case "speed":
                speed = n;
                break;
            case "tempo":
                tempo = n;
                if (n < rules.LowTempo * 10000 || n > rules.HighTempo * 10000 || (n % 10000 != 0 && format < TrackerFormat.Xm))
                {
                    string range = $"{rules.Name} files hold whole tempos from {rules.LowTempo} to {rules.HighTempo}";
                    Put(s, "AMP7004", TrackerSeverity.Warning, $"{range}; AMPLE plays {Num.Shortest(n / 10000.0)}, an export changes it.", v.At);
                }

                break;
            case "volume":
                profile = profile with { GlobalVolume = n };
                break;
            case "mix":
                profile = profile with { SamplePreAmp = n };
                break;
            case "synth-gain":
                profile = profile with { SynthPreAmp = n };
                break;
            case "separation":
                profile = profile with { PanSeparation = n };
                break;
            case "rows-per-beat":
                profile = profile with { RowsPerBeat = n };
                break;
            case "rows-per-measure":
                profile = profile with { RowsPerMeasure = n };
                break;
            case "tempo-mode":
                profile = profile with { Tempo = (TempoMode)n };
                break;
            case "mix-levels":
                profile = profile with { Mix = (MixLaw)n };
                break;
            case "resampling":
                profile = profile with { Resampling = (ResamplingChoice)n };
                break;
            case "pitch-law":
                profile = profile with { Pitch = (PitchLaw)n };
                break;
            case "ramp":
                profile = profile with { Ramp = (RampLaw)n };
                break;
            case "pitch-wheel":
                profile = profile with { PitchWheelDepth = n };
                break;
            default:
                profile = profile with { Swing = [.. Weights(v.Word)] };
                break;
        }
    }

    private static uint[] Weights(string text)
    {
        if (text.Length == 0) return [];
        string[] parts = text.Split(',');
        uint[] weights = new uint[parts.Length];
        for (int i = 0; i < parts.Length; i++) weights[i] = (uint)Num.Parse(parts[i]);
        return weights;
    }

    private static int Highest(List<TextSection> of)
    {
        int most = 0;
        foreach (TextSection s in of) most = Math.Max(most, s.Result!.Number);
        return most;
    }

    private void Over(string? sentence)
    {
        if (sentence is not null) issues.Error("AMP7030", sentence, TrackerPlace.None);
    }

    private TrackerModule Build(CancellationToken token)
    {
        int width = Math.Max(1, Highest(channels)), rows = 0, count = patterns.Count == 0 ? 0 : Highest(patterns) + 1;
        foreach (TextSection s in patterns)
        {
            width = Math.Max(width, s.Result!.Pattern!.Channels);
            rows += s.Result.Pattern.Rows;
        }

        string? over = ModelLimits.Over(count, 0, width, 0, 0, (rows + (count - patterns.Count) * 64L) * width, 0, limits);
        Over(over);
        TrackerPattern[] grids = new TrackerPattern[over is null ? count : 0];
        foreach (TextSection s in patterns)
        {
            SectionResult r = s.Result!;
            if (over is not null) break;
            if (r.Wide is null || r.Wide.Channels != width) r.Wide = ModuleDraft.Widen(r.Pattern!, width);
            grids[r.Number] = r.Wide;
            if (r.Pattern!.Rows < rules.LowRows || r.Pattern.Rows > rules.HighRows)
            {
                string most = rules.LowRows == rules.HighRows ? $"{rules.LowRows}" : $"{rules.LowRows} to {rules.HighRows}";
                Put(s, "AMP7004", TrackerSeverity.Warning, $"{rules.Name} patterns have {most} rows, not {r.Pattern.Rows}: it plays, an export has to change it.", r.At);
            }
        }

        for (int i = 0; i < grids.Length; i++) grids[i] ??= new TrackerPattern(64, width, [.. new TrackerCell[64 * width]]) { Exists = false };
        if (width > rules.Channels) issues.Warn("AMP7004", $"{width} channels are more than a {rules.Name} file has ({rules.Channels}).", TrackerPlace.None);
        if (count > rules.Patterns) issues.Warn("AMP7004", $"{count} patterns are more than a {rules.Name} file has ({rules.Patterns}).", TrackerPlace.None);
        TrackerChannel[] strips = new TrackerChannel[width];
        for (int i = 0; i < width; i++) strips[i] = new TrackerChannel();
        foreach (TextSection s in channels) strips[s.Result!.Number - 1] = s.Result.Channel!;
        TrackerSample[] sounds = Samples(token);
        TrackerInstrument[] played = new TrackerInstrument[Highest(instruments)];
        for (int i = 0; i < played.Length; i++) played[i] = TrackerInstrument.Empty;
        foreach (TextSection s in instruments) played[s.Result!.Number - 1] = s.Result.Instrument!;
        if (instruments.Count > 0 && !profile.InstrumentMode && rules.Format is TrackerFormat.It or TrackerFormat.Mptm)
        {
            Put(instruments[0], "AMP7031", TrackerSeverity.Warning, "Without \"flags instruments\" the numbers in the patterns are samples, and no instrument is used.", null, "flags instruments");
        }

        TrackerTuning[] scales = new TrackerTuning[Highest(tunings)];
        for (int i = 0; i < scales.Length; i++) scales[i] = new TrackerTuning("", TuningKind.General, 0, [], 0, 0, 0, []);
        foreach (TextSection s in tunings) scales[s.Result!.Number - 1] = s.Result.Tuning!;
        Uses(played.Length, sounds.Length);
        return new TrackerModule
        {
            Title = title,
            Artist = artist,
            Message = message,
            MadeWith = madeWith,
            SavedWith = savedWith,
            Profile = profile,
            Channels = [.. strips],
            Samples = [.. sounds],
            Instruments = [.. played],
            Patterns = [.. grids],
            Sequences = [.. Sequences(grids)],
            Plugins = [.. Plugins()],
            Tunings = [.. scales],
            Macros = macros,
            RawPeriods = [.. periods],
            MidiMappings = midiMap,
            EditHistory = [.. history],
            Extras = [.. extras],
            Provenance = origin,
        };
    }

    private TrackerSample[] Samples(CancellationToken token)
    {
        TrackerSample[] sounds = new TrackerSample[Highest(sampleSections)];
        for (int i = 0; i < sounds.Length; i++) sounds[i] = TrackerSample.Empty;
        long bytes = 0;
        foreach (TextSection s in sampleSections)
        {
            token.ThrowIfCancellationRequested();
            SampleText t = s.Result!.Sample!;
            TrackerSample sound = SampleLoader.Load(s.Text, t, samples);
            foreach (TrackerIssue i in t.Issues) Pass(s, i);
            bytes += sound.Data.Length * 2L;
            if (bytes > limits.MaxSampleBytes)
            {
                Over(ModelLimits.Over(0, 0, 0, 0, 0, 0, bytes, limits));
                break;
            }

            sounds[s.Result.Number - 1] = sound;
        }

        if (sounds.Length > rules.Samples) issues.Warn("AMP7004", $"{sounds.Length} samples are more than a {rules.Name} file has ({rules.Samples}).", TrackerPlace.None);
        return sounds;
    }

    private List<TrackerPlugin> Plugins()
    {
        List<TrackerPlugin> slots = [];
        foreach (TextSection s in plugins)
        {
            TrackerPlugin p = s.Result!.Plugin!;
            if (s.Result.DataPath.Length > 0) p = p with { Data = Bytes(s, s.Result) };
            int at = slots.Count;
            while (at > 0 && slots[at - 1].Slot > p.Slot) at--;
            slots.Insert(at, p);
        }

        return slots;
    }

    private List<TrackerSequence> Sequences(TrackerPattern[] grids)
    {
        List<TrackerSequence> made = [];
        for (int i = 0; i < Highest(sequences); i++) made.Add(new TrackerSequence("", [], 0, tempo, speed));
        foreach (TextSection s in sequences)
        {
            SectionResult r = s.Result!;
            TrackerSequence q = r.Sequence!;
            made[r.Number - 1] = q with { Tempo = q.Tempo == 0 ? tempo : q.Tempo, Speed = q.Speed == 0 ? speed : q.Speed };
            for (int i = 0; i < q.Orders.Length; i++)
            {
                if (q.Orders[i] >= TrackerSequence.Skip || q.Orders[i] < grids.Length) continue;
                Put(s, "AMP7013", TrackerSeverity.Warning, $"There is no pattern {q.Orders[i]}: this order plays as 64 empty rows or is passed over, as the format does it.", r.Orders[i]);
            }
        }

        if (made.Count > 0) return made;

        // A text without a sequence plays its patterns by number.
        List<ushort> orders = [];
        for (int i = 0; i < grids.Length; i++)
        {
            if (grids[i].Exists) orders.Add((ushort)i);
        }

        made.Add(new TrackerSequence("", [.. orders], 0, tempo, speed));
        return made;
    }

    // Numbers without a definition, each once.
    private void Uses(int instrumentCount, int sampleCount)
    {
        bool byInstrument = profile.InstrumentMode && instrumentCount > 0;
        int most = byInstrument ? instrumentCount : sampleCount;
        foreach (TextSection s in patterns)
        {
            foreach (SongValue v in s.Result!.Uses)
            {
                if (v.Number <= most || !seen.Add("use " + Num.Text((long)v.Number))) continue;
                Put(s, "AMP7014", TrackerSeverity.Warning, $"There is no {(byInstrument ? "instrument" : "sample")} {Num.Text((long)v.Number)}: its notes are silent.", v.At);
            }
        }

        foreach (TextSection s in instruments)
        {
            foreach (SongValue v in s.Result!.Uses)
            {
                if (v.Number > sampleCount) Put(s, "AMP7014", TrackerSeverity.Warning, $"There is no sample {Num.Text((long)v.Number)}: these keys are silent.", v.At);
            }
        }
    }
}
