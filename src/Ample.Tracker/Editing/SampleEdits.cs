using Ample.Tracker.Formats;
using Ample.Tracker.Foundations;
using Ample.Tracker.Text;

namespace Ample.Tracker.Editing;

/// <summary>Changes the samples of a module: their files, settings, loops and cue points.</summary>
internal static class SampleEdits
{
    /// <summary>The most cue points of a sample.</summary>
    private const int MostCues = 9;

    /// <summary>The most parts of one cut.</summary>
    private const int MostParts = 256;

    // How many frames on each side of a loop point are compared.
    private const int Near = 16;

    // A plain tone: the bytes of an FM sound that starts from nothing.
    private static readonly byte[] PlainTone = [0x21, 0x21, 0x1F, 0x00, 0xF2, 0xF2, 0x25, 0x25, 0x00, 0x00, 0x00, 0x00];

    private static bool IsNothing(TrackerSample s) => SoundWriter.Sample(1, s, s.TextPath, false) == "sample 1 empty" && !Statements.IsAway(s);

    // Puts a sample at a free number, or behind the last; its number, or 0 and refused.
    private static int Put(EditState state, TrackerSample s, int? at)
    {
        int count = state.Now.Samples.Length, number = at ?? count + 1;
        if (number < 1 || number > ModelLimits.Samples)
        {
            state.Over($"Samples have the numbers 1 to {ModelLimits.Samples}.");
            return 0;
        }

        if (number <= count && !IsNothing(state.Now.Samples[number - 1]))
        {
            state.Bad($"Sample {number} is there already.");
            return 0;
        }

        List<TrackerSample> all = [.. state.Now.Samples];
        while (all.Count < number) all.Add(TrackerSample.Empty);
        all[number - 1] = s;
        state.Now = state.Now with { Samples = [.. all] };
        return number;
    }

    /// <summary>Adds a sample file of the project.</summary>
    internal static void Add(EditState state, string path, string name, int? at)
    {
        if (!EditRun.IsLine(state, "A name", name)) return;
        TrackerSample? s = state.Take(path, name);
        if (s is not null) Put(state, Tuned(state.Format, s, s.C5Rate), at);
    }

    /// <summary>A sample whose middle C plays at a rate. The programs with a transpose and a finetune of their own play by
    /// those, not by the rate.</summary>
    internal static TrackerSample Tuned(TrackerFormat format, TrackerSample s, int rate)
    {
        if (format != TrackerFormat.Xm) return s with { C5Rate = rate };
        int steps = (int)Math.Floor(Logs.Log2(rate / 8363.0) * 1536 + 0.5), transpose = (int)Math.Floor((steps + 64) / 128.0);
        transpose = Math.Clamp(transpose, -128, 127);
        return s with { C5Rate = rate, RelativeNote = (sbyte)transpose, Finetune = (sbyte)Math.Clamp(steps - transpose * 128, -128, 127) };
    }

    private static TrackerLoop? Cut(TrackerLoop? loop, int frames) => loop is null || loop.Value.Start >= frames ? null : loop.Value with { End = Math.Min(loop.Value.End, frames) };

    private static int[] CutCues(TrackerSample s, int frames)
    {
        List<int> cues = [];
        foreach (int cue in s.Cues) cues.Add(Math.Min(cue, frames));
        return [.. cues];
    }

    /// <summary>Puts another file behind a sample and keeps its settings; loops and cue points are cut to the new length.</summary>
    internal static void Replace(EditState state, int sample, string path)
    {
        if (state.Sample(sample) is null || !state.Load(sample, replaced: true)) return;
        TrackerSample old = state.Now.Samples[sample - 1];
        TrackerSample? file = state.Take(path, old.Name);
        if (file is null) return;
        TrackerSample made = file with
        {
            FileName = old.FileName,
            Volume = old.Volume,
            GlobalVolume = old.GlobalVolume,
            Pan = old.Pan,
            Vibrato = old.Vibrato,
            Source = old.Source,
            Cues = [.. CutCues(old, file.Frames)],
        };
        if (old.Frames > 0 || old.Loop is not null || old.Sustain is not null)
        {
            made = made with
            {
                C5Rate = old.C5Rate,
                RelativeNote = old.RelativeNote,
                Finetune = old.Finetune,
                Loop = Cut(old.Loop, file.Frames),
                Sustain = Cut(old.Sustain, file.Frames),
            };
            if (Shorter(old.Loop, made.Loop) || Shorter(old.Sustain, made.Sustain))
            {
                state.Issues.Add(new TrackerIssue("AMP7094", TrackerSeverity.Warning, $"{path} has {file.Frames} frames: the loop of sample {sample} is cut to them.", TrackerPlace.None));
            }
        }
        else
        {
            made = Tuned(state.Format, made, file.C5Rate);
        }

        state.SetSample(sample, Bare(state, made));
    }

    private static bool Shorter(TrackerLoop? old, TrackerLoop? made) => old is not null && (made is null || made.Value.End != old.Value.End);

    // A sample without a loop, whose file has one: the text cannot say that there is none, so the sound goes to a file of its own.
    private static TrackerSample Bare(EditState state, TrackerSample s)
    {
        if (s.Loop is not null || s.Sustain is not null || s.TextPath.Length == 0) return s;
        TrackerSampleBytes? file = state.File(s.TextPath);
        if (file is null) return s;
        WavSound wav = WavFile.Read(file.Wav.ToArray());
        return wav.Loop is null && wav.Sustain is null ? s : state.Write(s, s.TextPath);
    }

    private static bool Plays(TrackerInstrument i, int sample)
    {
        for (int k = 0; k < i.Map.Length; k++)
        {
            if (i.Map[k].Sample == sample) return true;
        }

        return false;
    }

    /// <summary>Empties a sample number.</summary>
    internal static void Delete(EditState state, int sample)
    {
        if (state.Sample(sample) is null) return;
        int uses = 0;
        foreach (TrackerInstrument i in state.Now.Instruments) uses += Plays(i, sample) ? 1 : 0;
        if (uses > 0) state.StillUsed($"{uses} {(uses == 1 ? "instrument plays" : "instruments play")} sample {sample}, which is empty now.");
        if (!InstrumentEdits.InCells(state.Now)) InstrumentEdits.SayUses(state, "sample", sample);
        state.SetSample(sample, TrackerSample.Empty);
    }

    /// <summary>Adds a copy behind the last; both play the same file.</summary>
    internal static void Duplicate(EditState state, int sample)
    {
        if (state.Sample(sample) is null || !state.Load(sample)) return;
        Put(state, state.Now.Samples[sample - 1], null);
    }

    /// <summary>Swaps two sample numbers, in the maps of the instruments and, where cells name samples, in the cells.</summary>
    internal static void Move(EditState state, int sample, int to)
    {
        TrackerSample? a = state.Sample(sample), b = state.Sample(to);
        if (a is null || b is null || sample == to) return;
        state.Move("sample", InstrumentEdits.Swapped(state.Now.Samples.Length, sample, to));
        state.SetSample(sample, b);
        state.SetSample(to, a);
        for (int n = 1; n <= state.Now.Instruments.Length; n++)
        {
            TrackerInstrument i = state.Now.Instruments[n - 1];
            if (!Plays(i, sample) && !Plays(i, to)) continue;
            NoteMapEntry[] map = [.. i.Map];
            for (int k = 0; k < map.Length; k++)
            {
                if (map[k].Sample == sample) map[k] = map[k] with { Sample = (ushort)to };
                else if (map[k].Sample == to) map[k] = map[k] with { Sample = (ushort)sample };
            }

            state.SetInstrument(n, i with { Map = [.. map] });
        }

        if (!InstrumentEdits.InCells(state.Now)) InstrumentEdits.SwapInCells(state, sample, to);
    }

    /// <summary>The fields that a person can set.</summary>
    internal static readonly string[] Fields = ["name", "file-name", "rate", "transpose", "finetune", "volume", "global", "pan", "vibrato", "stored"];

    // The rate that stands in the file of a sample.
    private static int FileRate(EditState state, TrackerSample s)
    {
        TrackerSampleBytes? file = s.TextPath.Length == 0 ? null : state.File(s.TextPath);
        if (file is null) return 8363;
        WavSound wav = WavFile.Read(file.Wav.ToArray());
        return wav.Error.Length > 0 ? 8363 : Math.Max(1, wav.Rate);
    }

    /// <summary>Sets one field with the words of the text; an empty value puts the default back.</summary>
    internal static void Set(EditState state, int sample, string field, string value)
    {
        if (state.Sample(sample) is null || state.Choice("The field", field, Fields) < 0) return;
        if ((field == "name" || field == "file-name") && !EditRun.IsLine(state, "A name", value)) return;
        if (!state.Load(sample)) return;
        TrackerSample s = state.Now.Samples[sample - 1];
        if (field == "name" || field == "file-name")
        {
            state.SetSample(sample, field == "name" ? s with { Name = value } : s with { FileName = value });
            return;
        }

        string word = value.Trim();
        SectionResult? r = EditRun.Parsed(state, "sample", word.Length == 0 ? "sample 1" : $"sample 1 {field} {word}");
        if (r is null) return;
        TrackerSample said = r.Sample!.Sample;
        TrackerSample made = field switch
        {
            "rate" => Tuned(state.Format, s, word.Length == 0 ? FileRate(state, s) : said.C5Rate),
            "transpose" => s with { RelativeNote = said.RelativeNote },
            "finetune" => s with { Finetune = said.Finetune },
            "volume" => s with { Volume = said.Volume },
            "global" => s with { GlobalVolume = said.GlobalVolume },
            "pan" => s with { Pan = said.Pan },
            "vibrato" => s with { Vibrato = said.Vibrato },
            _ => s with { Source = said.Source },
        };
        if (state.Format == TrackerFormat.Xm && (field == "transpose" || field == "finetune")) made = made with { C5Rate = XmReader.RateOf(made.RelativeNote, made.Finetune) };
        state.SetSample(sample, made);
    }

    /// <summary>The sound of a sample that has one in frames; null and refused for an empty one and for FM.</summary>
    internal static TrackerSample? Sound(EditState state, int sample)
    {
        if (state.Sample(sample) is null || !state.Load(sample)) return null;
        TrackerSample s = state.Now.Samples[sample - 1];
        if (s.Opl is not null) state.Bad($"Sample {sample} is an FM sound: it has no frames.");
        else if (s.Frames == 0) state.Bad($"Sample {sample} has no sound.");
        return state.Refused ? null : s;
    }

    /// <summary>Sets the loop or the sustain loop; an end of 0 takes it away.</summary>
    internal static void SetLoop(EditState state, int sample, int start, int end, bool pingPong, bool sustain, bool firstWhole)
    {
        TrackerSample? s = Sound(state, sample);
        if (s is null) return;
        if (end == 0)
        {
            state.SetSample(sample, Bare(state, sustain ? s with { Sustain = null } : s with { Loop = null }));
            return;
        }

        if (!state.Within("The start of a loop", start, 0, s.Frames - 1) || !state.Within("The end of a loop", end, start + 1, s.Frames)) return;
        TrackerLoop loop = new TrackerLoop(start, end, pingPong ? LoopKind.PingPong : LoopKind.Forward, firstWhole);
        state.SetSample(sample, sustain ? s with { Sustain = loop } : s with { Loop = loop });
    }

    // Both sides of a sound together, a value for each frame.
    private static int[] Together(TrackerSample s)
    {
        ReadOnlySpan<short> data = s.Data.Span;
        int[] sum = new int[s.Frames];
        for (int i = 0; i < sum.Length; i++) sum[i] = s.Channels == 2 ? data[i * 2] + data[i * 2 + 1] : data[i];
        return sum;
    }

    // The frame where the sound comes up through zero, nearest to a frame; -1 when there is none that near.
    private static int Rising(int[] sound, int at, int within)
    {
        for (int d = 0; d <= within; d++)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                int i = at + d * side;
                if (i == 0 || (i > 0 && i < sound.Length && sound[i - 1] < 0 && sound[i] >= 0)) return i;
            }
        }

        return -1;
    }

    // The frame where the sound stands stillest, nearest to a frame first: a ping-pong loop turns there without a corner.
    private static int Stillest(int[] sound, int at, int within, int low, int high)
    {
        int best = at, least = int.MaxValue;
        for (int d = 0; d <= within; d++)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                int i = at + d * side;
                if (i < low || i > high || i < 1 || i >= sound.Length) continue;
                int step = Math.Abs(sound[i] - sound[i - 1]);
                if (step >= least) continue;
                least = step;
                best = i;
            }
        }

        return best;
    }

    // How much the sound round one frame differs from that round another: the sum of the squares over the frames that both have.
    // Stops when it is more than another pair of frames had.
    private static double Differs(int[] sound, int start, int end, double most)
    {
        double sum = 0;
        for (int k = -Near; k < Near; k++)
        {
            if (start + k < 0 || end + k >= sound.Length) continue;
            double d = sound[start + k] - sound[end + k];
            sum += d * d;
            if (sum > most) return sum;
        }

        return sum;
    }

    private static int Compared(int length, int start, int end) => Near + Math.Min(Near, start) - Math.Max(0, end + Near - length);

    /// <summary>Moves both ends of a loop to a better place near them.</summary>
    internal static void FindLoop(EditState state, int sample, int within, string method, bool sustain)
    {
        TrackerSample? s = Sound(state, sample);
        if (s is null || state.Choice("The method", method, ["match", "zero"]) < 0 || !state.Within("The number of frames to look in", within, 1, 2048)) return;
        TrackerLoop? old = sustain ? s.Sustain : s.Loop;
        if (old is null)
        {
            state.NotThere($"{(sustain ? "sustain loop" : "loop")} in sample {sample}");
            return;
        }

        TrackerLoop loop = old.Value;
        int[] sound = Together(s);
        int half = Math.Max(1, (loop.End - loop.Start) / 2);
        if (method == "zero")
        {
            int start = Rising(sound, loop.Start, within), end = Rising(sound, loop.End, within);
            if (start < 0 || end < 0 || end - start < half)
            {
                state.Bad($"There is no crossing of zero within {within} frames of both ends of the loop.");
                return;
            }

            loop = loop with { Start = start, End = end };
        }
        else if (loop.Kind == LoopKind.PingPong)
        {
            int start = Stillest(sound, loop.Start, within, 0, loop.End - half), end = Stillest(sound, loop.End, within, start + half, s.Frames);
            loop = loop with { Start = start, End = end };
        }
        else
        {
            loop = BestMatch(sound, loop, within, half);
        }

        state.SetSample(sample, sustain ? s with { Sustain = loop } : s with { Loop = loop });
    }

    // The two frames near the ends of a loop round which the sound is most alike; the least moved of equals.
    private static TrackerLoop BestMatch(int[] sound, TrackerLoop loop, int within, int half)
    {
        int bestStart = loop.Start, bestEnd = loop.End, bestCount = Math.Max(1, Compared(sound.Length, bestStart, bestEnd)), bestMoved = 0;
        double best = Differs(sound, bestStart, bestEnd, double.MaxValue);
        for (int start = Math.Max(0, loop.Start - within); start <= loop.Start + within; start++)
        {
            for (int end = Math.Max(start + half, loop.End - within); end <= Math.Min(sound.Length, loop.End + within); end++)
            {
                int count = Compared(sound.Length, start, end), moved = Math.Abs(start - loop.Start) + Math.Abs(end - loop.End);
                if (count < Near) continue;
                double most = best * count / bestCount, now = Differs(sound, start, end, most);
                if (now > most || (now == most && moved >= bestMoved)) continue;
                best = now;
                bestCount = count;
                bestMoved = moved;
                bestStart = start;
                bestEnd = end;
            }
        }

        return loop with { Start = bestStart, End = bestEnd };
    }

    /// <summary>Sets the cue points; none puts the default back.</summary>
    internal static void SetCues(EditState state, int sample, int[] cues)
    {
        TrackerSample? s = Sound(state, sample);
        if (s is null) return;
        if (cues.Length > MostCues)
        {
            state.Over($"A sample has at most {MostCues} cue points.");
            return;
        }

        foreach (int cue in cues)
        {
            if (!state.Within("A cue point", cue, 0, s.Frames)) return;
        }

        state.SetSample(sample, s with { Cues = [.. cues] });
    }

    // Where a sample is cut, without its start and end; null and refused when that cannot be.
    private static List<int>? Cuts(EditState state, TrackerSample s, int[] at, int parts)
    {
        List<int> cuts = [];
        if (at.Length > 0)
        {
            foreach (int frame in at)
            {
                if (!state.Within("A frame to cut at", frame, 1, s.Frames - 1)) return null;
                if (!cuts.Contains(frame)) cuts.Add(frame);
            }

            cuts.Sort();
        }
        else if (state.Within("The number of parts", parts, 2, Math.Min(MostParts, s.Frames)))
        {
            for (int i = 1; i < parts; i++) cuts.Add((int)((long)s.Frames * i / parts));
        }

        if (cuts.Count >= MostParts) state.Over($"One cut makes at most {MostParts} parts.");
        return state.Refused ? null : cuts;
    }

    /// <summary>Cuts a sample at frames, or in equal parts, into samples, instruments or cue points. The sample itself stays.</summary>
    internal static void Slice(EditState state, int sample, int[] at, int parts, string to)
    {
        TrackerSample? s = Sound(state, sample);
        if (s is null || state.Choice("What it becomes", to, ["samples", "instruments", "cues"]) < 0) return;
        List<int>? cuts = Cuts(state, s, at, parts);
        if (cuts is null) return;
        if (to == "cues")
        {
            SetCues(state, sample, [.. cuts]);
            return;
        }

        if (to == "instruments" && !InstrumentEdits.InCells(state.Now))
        {
            state.Bad("The cells of this module name samples: make it a module with instruments first.");
            return;
        }

        cuts.Add(s.Frames);
        int from = 0, number = 0;
        foreach (int end in cuts)
        {
            number++;
            TrackerSample part = s with
            {
                Name = s.Name.Length > 0 ? $"{s.Name} {number}" : "",
                Data = s.Data.Slice(from * s.Channels, (end - from) * s.Channels),
                Frames = end - from,
                Loop = null,
                Sustain = null,
                Cues = [],
            };
            from = end;
            int made = Put(state, state.Write(part, s.TextPath), null);
            if (made > 0 && to == "instruments") InstrumentEdits.Add(state, part.Name, made, null);
            if (state.Refused) return;
        }
    }

    /// <summary>Sets the bytes or one named value of an FM sound; an empty number becomes one.</summary>
    internal static void SetOpl(EditState state, int sample, string field, string value)
    {
        int count = state.Now.Samples.Length;
        if (sample == count + 1 && count < ModelLimits.Samples) Put(state, TrackerSample.Empty, null);
        if (state.Sample(sample) is null) return;
        TrackerSample s = state.Now.Samples[sample - 1];
        if (s.Opl is null && !IsNothing(s))
        {
            state.Bad($"Sample {sample} has a sound of frames: an FM sound needs a number of its own.");
            return;
        }

        OplPatch patch = s.Opl is null ? new OplPatch([.. PlainTone]) : s.Opl;
        if (field == "bytes")
        {
            SectionResult? r = EditRun.Parsed(state, "sample", $"sample 1 opl {value.Trim()}");
            if (r is null) return;
            if (r.Sample!.Sample.Opl is null)
            {
                state.Bad("An FM sound is 12 bytes of two hex digits, or 24 for four operators.");
                return;
            }

            patch = r.Sample.Sample.Opl;
        }
        else
        {
            int most = -1;
            foreach (OplField f in OplPatches.Fields)
            {
                if (f.Name == field) most = f.Max;
            }

            if (most < 0)
            {
                state.Bad($"\"{field}\" is no value of an FM sound.");
                return;
            }

            if (!state.Within(field, Num.Int(value.Trim(), -1), 0, most)) return;
            patch = OplPatches.With(patch, field, Num.Int(value.Trim(), 0));
        }

        state.SetSample(sample, s with { Encoding = SampleEncoding.Opl, Opl = patch });
    }
}
