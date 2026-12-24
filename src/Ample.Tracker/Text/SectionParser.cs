using Ample.Tracker.Formats;
using Ample.Tracker.Foundations;

namespace Ample.Tracker.Text;

/// <summary>Reads one statement.</summary>
internal static class SectionParser
{
    /// <summary>What a statement says; the format decides what the letters in the cells mean.</summary>
    internal static SectionResult Read(TextSection s, TrackerFormat format)
    {
        SectionResult r = new SectionResult(TextWords.IsSongKey(s.Keyword) ? "song" : s.Keyword);
        if (!TextWords.IsStatement(s.Keyword))
        {
            NoStatement(s, r);
            return r;
        }

        if (s.Keyword == "pattern")
        {
            PatternParser.Read(s, r, format);
        }
        else
        {
            WordCursor c = new WordCursor(s.Text, s.Keyword, r.Issues);
            if (r.Kind != "song") c.Take();
            Statement(s.Keyword, c, r);
            c.Finish();
        }

        if (!s.Closed && r.Issues.Count < 50)
        {
            string what = $"The {s.Keyword} is not closed: a brace is missing at its end.";
            r.Issues.Add(new TrackerIssue("AMP7005", TrackerSeverity.Error, what, WordCursor.PlaceOf(s.Text, 0, s.Keyword.Length), "add a line with } behind it"));
        }

        return r;
    }

    private static void NoStatement(TextSection s, SectionResult r)
    {
        int end = 0;
        while (end < s.Text.Length && !Lexer.IsSpace(s.Text[end]) && s.Text[end] != '\n') end++;
        string word = s.Text.Substring(0, end), near = TextWords.Near(word, [.. TextWords.Statements, .. TextWords.SongKeys]);
        TrackerPlace place = WordCursor.PlaceOf(s.Text, 0, end);
        if (word == "fill")
        {
            r.Issues.Add(new TrackerIssue("AMP7015", TrackerSeverity.Error, "This fill line is expanded by AMPLE before the tracker reads the text; here it was not.", place));
            return;
        }

        string message = $"{word} starts no statement{(near.Length > 0 ? $"; {near} was meant?" : ". A statement starts with a word such as pattern, sample or title.")}";
        r.Issues.Add(new TrackerIssue("AMP7000", TrackerSeverity.Error, message, place, near.Length > 0 ? $"write {near}" : null));
    }

    private static void Statement(string word, WordCursor c, SectionResult r)
    {
        switch (word)
        {
            case "tracker":
                r.At = c.Peek;
                r.Number = c.Int("The version", 0, 999, 1);
                break;
            case "title":
            case "artist":
                r.Text = c.Text($"The {word}");
                break;
            case "made-with":
                r.Text = c.Text("The program");
                if (c.TakeIf("saved-with")) r.Second = c.Text("The program");
                break;
            case "origin":
                Origin(c, r);
                break;
            case "format":
                r.At = c.Peek;
                r.Number = c.Choice("The format", TextWords.Formats);
                break;
            case "profile":
                Profile(c, r);
                break;
            case "flags":
                Flags(c, r);
                break;
            case "message":
            case "history":
                Lines(c, r);
                break;
            case "channel":
                Channel(c, r);
                break;
            case "sample":
                Sample(c, r);
                break;
            case "instrument":
                InstrumentParser.Read(c, r);
                break;
            case "sequence":
                Sequence(c, r);
                break;
            case "tuning":
                Tuning(c, r);
                break;
            case "plugin":
                Plugin(c, r);
                break;
            case "macros":
                Macros(c, r);
                break;
            case "midi-map":
                r.Data = c.Base64("The MIDI map");
                break;
            case "chunk":
                Chunk(c, r);
                break;
            case "raw-periods":
                RawPeriods(c, r);
                break;
            default:
                Song(c, r);
                break;
        }
    }

    private static void Origin(WordCursor c, SectionResult r)
    {
        string file = c.Text("The file"), hash = "", dialect = "";
        long bytes = 0;
        bool edited = false;
        while (!c.Done)
        {
            if (c.TakeIf("sha256")) hash = c.Hash();
            else if (c.TakeIf("bytes")) bytes = (long)c.Number("The length", 0, 4294967295, 0);
            else if (c.TakeIf("dialect")) dialect = c.Text("The dialect");
            else if (c.TakeIf("edited")) edited = true;
            else c.Unknown("origin");
        }

        r.Origin = new TrackerProvenance(file, hash, bytes, dialect, edited);
    }

    private static void Profile(WordCursor c, SectionResult r)
    {
        r.At = c.Peek;
        r.Number = c.Choice("The profile", [.. Profiles.Names]);
        while (!c.Done)
        {
            Word w = c.Take();
            string sign = w.Value.Length > 0 ? w.Value.Substring(0, 1) : "", name = w.Value.Length > 1 ? w.Value.Substring(1) : "";
            if (sign != "+" && sign != "-")
            {
                c.Error("AMP7007", $"Behind the profile stand behaviours with + or - in front, not {w.Value}.", w, $"write +{w.Value}");
                continue;
            }

            if (name.Length == 0 && c.Peek.Kind == WordKind.Word) name = c.Take().Value;
            int quirk = Quirk.Of(name);
            if (quirk >= 0)
            {
                r.Values.Add(new SongValue(sign, quirk, name, w));
                continue;
            }

            string near = TextWords.Near(name, [.. Quirk.Names]);
            c.Error("AMP7007", $"{name} is no behaviour that AMPLE knows{(near.Length > 0 ? $"; {near} was meant?" : ".")}", w, near.Length > 0 ? $"write {sign}{near}" : null);
        }
    }

    private static void Flags(WordCursor c, SectionResult r)
    {
        while (!c.Done)
        {
            Word w = c.Take();
            bool on = !w.Value.StartsWith("no-", StringComparison.Ordinal);
            string name = on ? w.Value : w.Value.Substring(3);
            int flag = w.Kind == WordKind.Word ? Array.IndexOf(TextWords.Flags, name) : -1;
            if (flag >= 0)
            {
                r.Values.Add(new SongValue(name, on ? 1 : 0, w.Value, w));
                continue;
            }

            string near = TextWords.Near(name, TextWords.Flags);
            c.Error("AMP7007", $"{w.Value} is no flag{(near.Length > 0 ? $"; {near} was meant?" : $". The flags are: {string.Join(", ", TextWords.Flags)}; no- in front switches one off.")}", w,
                near.Length > 0 ? $"write {near}" : null);
        }
    }

    private static void Lines(WordCursor c, SectionResult r)
    {
        if (!c.Open($"The {r.Kind}")) return;
        while (c.Inside())
        {
            Word w = c.Take();
            if (w.Kind == WordKind.Line) r.Lines.Add(w.Value);
            else c.Error("AMP7011", $"Every line of the {r.Kind} starts with a bar |.", w, "put | in front of the line");
        }
    }

    private static void Song(WordCursor c, SectionResult r)
    {
        while (!c.Done)
        {
            Word w = c.Peek;
            string key = w.Value, word = "";
            if (w.Kind != WordKind.Word || !TextWords.IsSongKey(key))
            {
                c.Unknown("");
                continue;
            }

            c.Take();
            Word value = c.Peek;
            double number = 0;
            switch (key)
            {
                case "speed":
                    number = c.Int("The speed", 1, 255, 6);
                    break;
                case "tempo":
                    number = c.Tempo("The tempo", 1250000);
                    break;
                case "volume":
                    number = c.Int("The global volume", 0, 256, 256);
                    break;
                case "mix":
                case "sample-gain":
                case "synth-gain":
                    number = c.Int("The gain", 0, 2000, 48);
                    break;
                case "separation":
                    number = c.Int("The separation", 0, 128, 128);
                    break;
                case "rows-per-beat":
                    number = c.Int("Rows per beat", 0, ModelLimits.Rows, 4);
                    break;
                case "rows-per-measure":
                    number = c.Int("Rows per measure", 0, ModelLimits.Rows, 16);
                    break;
                case "highlight":
                    c.Take();
                    int slash = value.Value.IndexOf('/', StringComparison.Ordinal);
                    int beat = slash > 0 ? Num.Int(value.Value.Substring(0, slash), -1) : -1;
                    int measure = slash > 0 ? Num.Int(value.Value.Substring(slash + 1), -1) : -1;
                    if (beat < 0 || measure < 0 || beat > ModelLimits.Rows || measure > ModelLimits.Rows) c.Error("AMP7003", "The highlight is two numbers with a slash, such as 4/16.", value);
                    r.Values.Add(new SongValue("rows-per-beat", Math.Clamp(beat, 0, ModelLimits.Rows), "", value));
                    r.Values.Add(new SongValue("rows-per-measure", Math.Clamp(measure, 0, ModelLimits.Rows), "", value));
                    continue;
                case "tempo-mode":
                    number = c.Choice("The tempo mode", TextWords.Tempos);
                    break;
                case "mix-levels":
                    number = c.Choice("The mix levels", TextWords.Mixes);
                    break;
                case "resampling":
                    number = c.Choice("The resampling", TextWords.Resamplings);
                    break;
                case "pitch-law":
                    number = c.Choice("The pitch law", TextWords.Pitches);
                    break;
                case "ramp":
                    number = c.Choice("The ramp", TextWords.Ramps);
                    break;
                case "pitch-wheel":
                    number = c.Int("The pitch wheel", 0, 255, 0);
                    break;
                default:
                    word = Joined(c.Swing("The swing"));
                    break;
            }

            if (number >= 0) r.Values.Add(new SongValue(key, number, word, w));
        }
    }

    /// <summary>Weights as they are written.</summary>
    internal static string Joined(ReadOnlySpan<uint> weights)
    {
        string text = "";
        for (int i = 0; i < weights.Length; i++) text += (i > 0 ? "," : "") + Num.Text(weights[i]);
        return text;
    }

    /// <summary>The number and the name behind the first word of a statement.</summary>
    internal static string Heading(WordCursor c, SectionResult r, string what, int from, int to)
    {
        r.At = c.Peek;
        r.Number = c.Int($"The number of the {what}", from, to, -1);
        return c.Peek.Kind == WordKind.Text ? c.Take().Value : "";
    }

    private static void Channel(WordCursor c, SectionResult r)
    {
        string name = Heading(c, r, "channel", 1, ModelLimits.Channels);
        TrackerChannel channel = new TrackerChannel(name);
        while (!c.Done)
        {
            if (c.TakeIf("pan"))
            {
                if (c.TakeIf("surround")) channel = channel with { Surround = true };
                else channel = channel with { Pan = c.Int("The pan", 0, 256, 128) };
            }
            else if (c.TakeIf("surround")) channel = channel with { Surround = true };
            else if (c.TakeIf("volume")) channel = channel with { Volume = c.Int("The volume of a channel", 0, 64, 64) };
            else if (c.TakeIf("muted")) channel = channel with { Muted = true };
            else if (c.TakeIf("plugin")) channel = channel with { Plugin = c.Int("The plugin", 0, ModelLimits.Plugins, 0) };
            else if (c.TakeIf("color")) channel = channel with { Color = c.Color() };
            else if (c.TakeIf("s3m-type")) channel = channel with { S3mType = (byte)c.Int("The S3M type", 0, 255, 255) };
            else c.Unknown("channel");
        }

        r.Channel = channel;
    }

    private static void Sample(WordCursor c, SectionResult r)
    {
        string name = Heading(c, r, "sample", 1, ModelLimits.Samples);
        SampleText t = new SampleText();
        TrackerSample s = new TrackerSample { Name = name };
        int deep = 0;
        while (!c.Done)
        {
            if (c.TakeKind(WordKind.Open))
            {
                deep++;
            }
            else if (deep > 0 && c.TakeKind(WordKind.Close))
            {
                deep--;
            }
            else if (c.TakeIf("file"))
            {
                t.At = c.Peek;
                t.Path = c.Text("The sample file");
                string wrong = SamplePaths.Wrong(t.Path);
                if (wrong.Length > 0) c.Error("AMP7020", wrong, t.At);
                if (wrong.Length > 0) t.Path = "";
            }
            else if (c.TakeIf("sha256")) t.Hash = c.Hash();
            else if (c.TakeIf("file-name") || c.TakeIf("name")) s = s with { FileName = c.Text("The file name") };
            else if (c.TakeIf("opl"))
            {
                Word at = c.Peek;
                byte[] bytes = c.Hex();
                if (bytes.Length is 12 or 24 or 11) s = s with { Encoding = SampleEncoding.Opl, Opl = new OplPatch([.. bytes, .. new byte[bytes.Length == 11 ? 1 : 0]]) };
                else c.Error("AMP7026", $"An FM patch is 12 bytes of two hex digits, or 24 for four operators; here are {bytes.Length}.", at);
            }
            else if (c.TakeIf("external")) s = s with { ExternalPath = c.Text("The file outside"), Missing = true };
            else if (c.TakeIf("empty")) t.Path = "";
            else if (c.TakeIf("missing")) s = s with { Missing = true };
            else if (c.TakeIf("stereo")) s = s with { Channels = 2 };
            else if (c.TakeIf("bits"))
            {
                int bits = c.Choice("The bits", ["8", "16"]);
                t.Bits = bits == 0 ? 8 : 16;
                if (s.Encoding != SampleEncoding.Opl) s = s with { Encoding = bits == 0 ? SampleEncoding.Pcm8 : SampleEncoding.Pcm16 };
            }
            else if (c.TakeIf("rate"))
            {
                s = s with { C5Rate = c.Int("The rate", 1, ModelLimits.Rate, 8363) };
                t.HasRate = true;
            }
            else if (c.TakeIf("transpose")) s = s with { RelativeNote = (sbyte)c.Int("The transpose", -128, 127, 0) };
            else if (c.TakeIf("finetune")) s = s with { Finetune = (sbyte)c.Int("The finetune", -128, 127, 0) };
            else if (c.TakeIf("volume")) s = s with { Volume = c.Int("The volume of a sample", 0, 64, 64) };
            else if (c.TakeIf("global")) s = s with { GlobalVolume = c.Int("The global volume of a sample", 0, 64, 64) };
            else if (c.TakeIf("pan")) s = s with { Pan = c.Int("The pan", 0, 256, 128) };
            else if (c.TakeIf("loop"))
            {
                s = s with { Loop = Loop(c, "The loop") };
                t.HasLoop = true;
            }
            else if (c.TakeIf("sustain"))
            {
                s = s with { Sustain = Loop(c, "The sustain loop") };
                t.HasLoop = true;
            }
            else if (c.TakeIf("vibrato")) s = s with { Vibrato = Vibrato(c) };
            else if (c.TakeIf("cues"))
            {
                List<int> cues = [];
                while (c.Peek.Kind == WordKind.Word && c.Peek.Value[0] >= '0' && c.Peek.Value[0] <= '9' && cues.Count < 9) cues.Add(c.Int("A cue point", 0, (int)ModelLimits.Frames, 0));
                s = s with { Cues = [.. cues] };
            }
            else if (c.TakeIf("stored"))
            {
                int storage = Math.Max(0, c.Choice("The way it is stored", TextWords.Storages));
                bool plain = c.TakeIf("unsigned"), swapped = c.TakeIf("big-endian");
                s = s with { Source = new SampleSource((SampleStorage)storage, plain, swapped) };
            }
            else c.Unknown("sample");
        }

        t.Sample = s;
        r.Sample = t;
    }

    private static TrackerLoop? Loop(WordCursor c, string what)
    {
        int[]? range = c.Range(what, (int)ModelLimits.Frames);
        bool pingPong = c.TakeIf("ping-pong"), whole = c.TakeIf("first-whole");
        return range is null ? null : new TrackerLoop(range[0], range[1], pingPong ? LoopKind.PingPong : LoopKind.Forward, whole);
    }

    private static AutoVibrato Vibrato(WordCursor c)
    {
        int speed = 0, depth = 0, sweep = 0, wave = 0;
        while (true)
        {
            if (c.TakeIf("speed")) speed = c.Int("The speed of the vibrato", 0, 255, 0);
            else if (c.TakeIf("depth")) depth = c.Int("The depth of the vibrato", 0, 255, 0);
            else if (c.TakeIf("sweep")) sweep = c.Int("The sweep of the vibrato", 0, 255, 0);
            else if (c.TakeIf("wave")) wave = Math.Max(0, c.Choice("The wave", TextWords.Waves));
            else break;
        }

        return new AutoVibrato((byte)speed, (byte)depth, (byte)sweep, (VibratoWave)wave);
    }

    private static void Sequence(WordCursor c, SectionResult r)
    {
        string name = Heading(c, r, "sequence", 1, ModelLimits.Sequences);
        List<ushort> orders = [];
        int restart = 0, tempo = 0, speed = 0;
        if (c.Open("A sequence"))
        {
            while (c.Inside())
            {
                Word w = c.Peek;
                r.Orders.Add(w);
                if (c.TakeIf("+")) orders.Add(TrackerSequence.Skip);
                else if (c.TakeIf("-")) orders.Add(TrackerSequence.End);
                else if (c.IsNumber) orders.Add((ushort)c.Int("An order", 0, ModelLimits.Patterns - 1, 0));
                else c.Unknown("sequence");
            }

            if (orders.Count > ModelLimits.Orders) c.Error("AMP7030", $"A sequence has at most {ModelLimits.Orders} orders; here are {orders.Count}.", r.At!);
        }

        while (!c.Done)
        {
            if (c.TakeIf("restart")) restart = c.Int("The restart", -1, ModelLimits.Orders, 0);
            else if (c.TakeIf("tempo")) tempo = c.Tempo("The tempo", 1250000);
            else if (c.TakeIf("speed")) speed = c.Int("The speed", 1, 255, 6);
            else c.Unknown("sequence");
        }

        r.Sequence = new TrackerSequence(name, [.. orders], restart, tempo, speed);
    }

    private static void Tuning(WordCursor c, SectionResult r)
    {
        string name = Heading(c, r, "tuning", 1, ModelLimits.Tunings);
        int kind = 0, first = 0, group = 0, fine = 0;
        double ratio = 0;
        List<double> ratios = [];
        List<TuningName> names = [];
        while (!c.Done && c.Peek.Kind != WordKind.Open)
        {
            if (c.TakeIf("type")) kind = Math.Max(0, c.Choice("The type of a tuning", TextWords.Tunings));
            else if (c.TakeIf("first")) first = c.Int("The first note", -32768, 32767, 0);
            else if (c.TakeIf("group")) group = c.Int("The group", 0, 32767, 0);
            else if (c.TakeIf("ratio")) ratio = (float)c.Number("The ratio of a group", 0, 1000000, 2);
            else if (c.TakeIf("fine")) fine = c.Int("The fine steps", 0, 1000, 0);
            else if (c.TakeIf("name"))
            {
                int note = c.Int("The note", -32768, 32767, 0);
                names.Add(new TuningName(note, c.Text("The name of the note")));
            }
            else c.Unknown("tuning");
        }

        if (c.Open("A tuning"))
        {
            while (c.Inside())
            {
                if (c.Peek.Kind == WordKind.Text && ratios.Count > 0) names.Add(new TuningName(ratios.Count - 1, c.Take().Value));
                else if (c.IsNumber) ratios.Add((float)c.Number("A ratio", 0, 1000000, 1));
                else c.Unknown("tuning");
            }
        }

        if (ratios.Count > 1024) c.Error("AMP7030", $"A tuning has at most 1024 ratios; here are {ratios.Count}.", r.At!);
        r.Tuning = new TrackerTuning(name, (TuningKind)kind, first, [.. ratios], group, ratio, fine, [.. ModuleDraft.SortNames(names)]);
    }

    private static void Plugin(WordCursor c, SectionResult r)
    {
        string name = Heading(c, r, "plugin", 1, ModelLimits.Plugins);
        TrackerPlugin p = new TrackerPlugin(Math.Max(1, r.Number), 0, 0) { Name = name };
        if (!c.Open("A plugin")) return;
        while (c.Inside())
        {
            if (c.TakeIf("id"))
            {
                Word at = c.Peek;
                long magic = Num.Hex(c.Take().Value), id = Num.Hex(c.Take().Value);
                if (magic < 0 || id < 0) c.Error("AMP7026", "The id of a plugin is two numbers of 8 hex digits.", at);
                p = p with { Magic = (uint)Math.Max(0, magic), Id = (uint)Math.Max(0, id) };
            }
            else if (c.TakeIf("library")) p = p with { Library = c.Text("The library") };
            else if (c.TakeIf("to")) p = p with { Output = c.TakeIf("master") ? 0 : c.Int("The slot it goes to", 0, ModelLimits.Plugins, 0) };
            else if (c.TakeIf("mix")) p = p with { MixMode = (byte)c.Int("The mix mode", 0, 255, 0) };
            else if (c.TakeIf("gain")) p = p with { Gain = (byte)c.Int("The gain", 0, 255, 10) };
            else if (c.TakeIf("routing")) p = p with { Routing = (byte)Routing(c) };
            else if (c.TakeIf("dry")) p = p with { DryWet = (float)c.Number("The dry part", -1000000, 1000000, 0) };
            else if (c.TakeIf("program")) p = p with { Program = c.Int("The program", 0, 999999999, 0) };
            else if (c.TakeIf("reserved")) p = p with { Reserved = c.Hex() };
            else if (c.TakeIf("values")) p = p with { Data = Values(c) };
            else if (c.TakeIf("data"))
            {
                if (c.TakeIf("file")) r.DataPath = DataFile(c);
                else p = p with { Data = c.Base64("The data of a plugin") };
            }
            else c.Unknown("plugin");
        }

        r.Plugin = p;
    }

    private static string DataFile(WordCursor c)
    {
        Word at = c.Peek;
        string path = c.Text("The file"), wrong = SamplePaths.Wrong(path);
        if (wrong.Length == 0) return path;
        c.Error("AMP7020", wrong, at);
        return "";
    }

    private static int Routing(WordCursor c)
    {
        int bits = 0;
        while (c.Peek.Kind == WordKind.Word)
        {
            int bit = Array.IndexOf(TextWords.Routings, c.Peek.Value), number = Num.Int(c.Peek.Value, -1);
            if (bit >= 0) bits |= 1 << bit;
            else if (number >= 0 && number < 256) bits |= number;
            else break;
            c.Take();
        }

        return bits;
    }

    // The data of a built-in effect: a zero, then a number of 32 bits for each parameter.
    private static byte[] Values(WordCursor c)
    {
        List<byte> data = [0, 0, 0, 0];
        while (c.Peek.Kind == WordKind.Word && !double.IsNaN(Num.Parse(c.Peek.Value)))
        {
            int bits = BitConverter.SingleToInt32Bits((float)c.Number("A value", -1000000, 1000000, 0));
            for (int i = 0; i < 4; i++) data.Add((byte)(bits >> (i * 8)));
        }

        return data.ToArray();
    }

    private static void Macros(WordCursor c, SectionResult r)
    {
        TrackerMidiMacros standard = ModuleFacts.Macros;
        string[] global = [.. standard.Global], parametered = [.. standard.Parametered], single = [.. standard.Fixed];
        if (!c.Open("The macros")) return;
        while (c.Inside())
        {
            if (c.TakeIf("global"))
            {
                int which = c.Choice("The macro", TextWords.Globals);
                string text = c.Text("The macro");
                if (which >= 0) global[which] = text;
            }
            else if (c.TakeIf("sfx") || c.Peek.Value == "zxx")
            {
                bool sfx = c.Peek.Kind != WordKind.Word || c.Peek.Value != "zxx";
                if (!sfx) c.Take();
                Word w = c.Take();
                long n = Num.Hex(w.Value);
                string text = c.Text("The macro");
                if (sfx && n >= 0 && n < 16) parametered[(int)n] = text;
                else if (!sfx && n >= 128 && n < 256) single[(int)n - 128] = text;
                else c.Error("AMP7003", sfx ? "The number of an sfx macro is 0 to F." : "The number of a zxx macro is 80 to FF.", w);
            }
            else c.Unknown("macros");
        }

        r.Macros = new TrackerMidiMacros([.. global], [.. parametered], [.. single]);
    }

    private static void Chunk(WordCursor c, SectionResult r)
    {
        string id = c.Text("The name of the part");
        int place = 0, order = 0;
        bool data = false;
        while (!c.Done && !data)
        {
            if (c.TakeIf("at")) place = Math.Max(0, c.Choice("The place", TextWords.Places));
            else if (c.TakeIf("order")) order = c.Int("The order", 0, 999999, 0);
            else if (c.TakeIf("file"))
            {
                r.DataPath = DataFile(c);
                data = true;
            }
            else if (c.Peek.Kind == WordKind.Open)
            {
                r.Data = c.Base64("A part of a file");
                data = true;
            }
            else c.Unknown("chunk");
        }

        r.Extra = new TrackerExtra(id, (ExtraPlace)place, order, r.Data);
    }

    private static void RawPeriods(WordCursor c, SectionResult r)
    {
        r.At = c.Peek;
        r.Number = c.Int("The pattern", 0, ModelLimits.Patterns - 1, -1);
        if (!c.Open("The raw periods")) return;
        while (c.Inside())
        {
            Word w = c.Take();
            int colon = w.Value.IndexOf(':', StringComparison.Ordinal);
            int row = colon > 0 ? Num.Int(w.Value.Substring(0, colon), -1) : -1, channel = colon > 0 ? Num.Int(w.Value.Substring(colon + 1), -1) : -1;
            bool equals = c.TakeKind(WordKind.Equals);
            int value = equals ? Num.Int(c.Take().Value, -1) : -1;
            if (row >= 0 && row < 64 && channel >= 1 && channel <= ModelLimits.Channels && value >= 0 && value < 4096) r.Periods.Add(new RawPeriod(Math.Max(0, r.Number), row, channel, value));
            else c.Error("AMP7003", "A raw period is row:channel=value with a value below 4096, such as 0:1=429.", w);
        }
    }
}
