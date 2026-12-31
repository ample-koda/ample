using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Live;

/// <summary>
/// Makes the live kit of a drum block (plan M25, LK3): the build's own pass over the block renders every voice at a few levels, one hit in a bar of its own, with
/// everything the block says about the voice (its source, level, pan, tune, envelope and the gain of the kit). So a pad gives the very hit of the pattern. The random
/// parts of a pattern (humanize, nudge, swing) and the choke rules are left out of that pass: the pads have their own time, and <see cref="LiveKit"/> chokes.
/// </summary>
public static partial class LiveKitMaker
{
    private const double BarSeconds = 6;   // the longest hit that is kept
    private const double MostSeconds = 60;   // the longest sound of a pad
    private const int Block = 4096;
    private const double DefaultChokeMs = 7;

    // the longest hit of the kit before kits (a cymbal), in steps: its sounds are as long as their steps, so they follow the tempo of the song
    private const int LongestSteps = 8;

    // the levels of a pattern that are rendered: the digits 1 to 9 are ninths of full, X is full
    private const string Levels = "2468X";

    private static readonly HashSet<string> LeftOut = new(StringComparer.Ordinal)
    {
        "pattern", "patterns", "song", "steps", "swing", "humanize", "nudge", "seed", "feel", "choke", "bars",
    };

    /// <summary>Renders the voices of a drum block; call it off the window's thread.</summary>
    /// <param name="block">The block (<c>drums</c> or <c>drum-voice</c>), its curves at one value.</param>
    /// <param name="template">Its template.</param>
    /// <param name="timing">The timing of the song at the rate of the output, 16-bit.</param>
    /// <param name="seed">The seed the build renders the block with.</param>
    /// <param name="projectRoot">The project.</param>
    /// <param name="voiceBlocks">The drum-voice blocks of the song.</param>
    /// <param name="ticksPerSecond">The ticks of a second; 0 for the clock of the machine.</param>
    /// <param name="floatTake">Whether the take of the block keeps what is over full scale; a take of 16 bits cuts it, and so do its pads.</param>
    /// <returns>The kit, or null when no voice can be made.</returns>
    public static LiveKit? Of(
        BlockNode block, TemplateSpec template, StreamTiming timing, ulong seed, string projectRoot, IReadOnlyDictionary<string, BlockNode>? voiceBlocks,
        long ticksPerSecond = 0, bool floatTake = true)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(timing);
        int rate = timing.DeviceRate;
        // one hit in a bar: the bars are as long as a hit may be, whatever the tempo of the song
        StreamTiming slow = timing with { FirstBar = 1, SamplesPerBar = (int)(rate * BarSeconds), SongRate = rate };
        (Func<string, int, (int Group, int OffBy)> regions, int? kitFade, IReadOnlyList<string> own) =
            StreamingInstruments.KitChokes(block, template, slow, seed, projectRoot, voiceBlocks);
        // the kit before kits: the bar of the song, and after each hit as many bars as the longest one rings
        bool legacy = block.Type == "drums" && own.Count == 0 && DrumKits.IsLegacy(block);
        int steps = legacy ? DrumPatternBlock.StepsPerBar(block, timing.BeatsPerBar) : 1, bars = legacy ? (LongestSteps + steps - 1) / steps : 1;
        if (legacy) slow = slow with { SamplesPerBar = Math.Max(1, (int)((long)timing.SamplesPerBar * rate / Math.Max(1, timing.SongRate))) };
        string rest = new('.', (steps * bars) - 1), silent = new('.', Levels.Length * steps * bars);
        string hitsOfLane = string.Concat(Levels.Select(level => level + rest));
        string? Text(string name) => block.Parameters.LastOrDefault(p => p.Name == name)?.Value;
        IStreamingInstrument? Twin(IReadOnlyList<string> lanes)
        {
            StringBuilder grid = new();
            for (int v = 0; v < lanes.Count; v++)
            {
                if (v > 0) grid.Append(' ');
                grid.Append(lanes[v]).Append(':');
                for (int other = 0; other < lanes.Count; other++) grid.Append(other == v ? hitsOfLane : silent);
            }

            return Playing(grid.ToString(), lanes.Count * Levels.Length * bars);
        }

        IStreamingInstrument? Playing(string grid, int total)
        {
            BlockNode one = Bare(block);
            one.Parameters.Add(new Parameter("steps", steps.ToString(CultureInfo.InvariantCulture), 0));
            one.Parameters.Add(new Parameter("nudge", "0 %", 0));
            one.Parameters.Add(new Parameter("pattern", "\"" + grid + "\"", 0));
            try
            {
                return StreamingInstruments.Create(one, template, null, slow, total, seed, projectRoot, voiceBlocks: voiceBlocks);
            }
            catch (AmpleException ex)
            {
                TwinRefusal.Say(ex.Message);
                return null;   // a lane without a sound in this kit
            }
        }

        List<LiveKitVoice> voices = [];
        // a loud voice keeps its peaks, as in the take
        bool wide = floatTake && VoicePeaks.PlaysVoices(block) && !VoicePeaks.Word.IsLegacy(block);
        int[] room = [];
        IReadOnlyDictionary<string, ChokeGroup.VoiceChoke> groups = ChokeGroup.Voices(block);
        // the voices of the kit and the lanes of the pattern; a made kit has the General MIDI voices
        // a drum-voice block has the voices it writes, whether the pattern plays them or not
        IReadOnlyList<string> asWritten = block.Type == "drum-voice" ? DrumKeys.VoicesOf(block, projectRoot, voiceBlocks) : [];
        IEnumerable<string> all = own.Count > 0 ? own : asWritten.Count > 0 ? asWritten : Enumerable.Range(0, 128).Select(DrumNoteMap.Gm);
        // the sound files of the pads are voices of the map: no pattern has to name them
        List<(string Lane, double Seconds)> pads = [.. PadSoundEdits.Of(block).Select(s => (PadSoundEdits.VoiceOf(s.Pitch), PadSoundLength.SecondsOf(projectRoot, s) ?? 0))];
        // a file longer than what is held in memory would ring into the next hit of that pass: it gets one of its own
        List<(string Lane, double Seconds)> longer = legacy ? [] : [.. pads.Where(p => p.Seconds > BarSeconds)];
        string[] names = [.. LanesOf(Text("pattern") + " " + Text("patterns")).Concat(all).Concat(pads.Select(p => p.Lane))
            .Except(longer.Select(p => p.Lane)).Distinct(StringComparer.Ordinal)];
        void Take(IReadOnlyList<string> lanes, IStreamingInstrument twin)
        {
            // the samples of the voices themselves, with the gain and the pan the pattern plays them with: nothing is rendered
            IReadOnlyList<IReadOnlyList<(long Start, short[] Sample, int Gain)>>? plain = StreamingInstruments.PlainHits(twin);
            foreach ((string lane, int v) in lanes.Select((l, v) => (l, v)))
            {
                long first = v * Levels.Length * (long)slow.SamplesPerBar * bars;
                IReadOnlyList<(short[] Left, short[] Right)>? hits;
                IReadOnlyList<(int Left, int Right)> gains = [];
                if (plain is null) (hits, gains) = HitsOf(twin, first, slow.SamplesPerBar * bars, wide, ref room);
                else (hits, gains) = HitsOf(plain, first, slow.SamplesPerBar * bars);
                if (hits is null) continue;
                ChokeGroup.VoiceChoke choke = groups.TryGetValue(lane, out ChokeGroup.VoiceChoke? written) ? written : new ChokeGroup.VoiceChoke(string.Empty, string.Empty, false);
                voices.Add(new LiveKitVoice(lane, [.. Levels.Select(c => VelocityOf(c, legacy))], hits)
                {
                    Gains = gains,
                    Wide = wide,
                    Regions = [.. Levels.Select(c => regions(lane, VelocityOf(c, legacy)))],
                    Group = choke.Group,
                    Cuts = choke.Cuts,
                    Self = choke.Self,
                });
            }
        }

        foreach ((string lane, double seconds) in longer)
        {
            int count = (int)Math.Ceiling(Math.Min(seconds, MostSeconds) / BarSeconds) + 1;
            if (Playing(lane + ":X" + new string('.', count - 1), count) is not { } whole) continue;
            // the sample itself with its gain, as the short ones; what is more than that is rendered
            (short[] Sample, int Gain)[]? sides = null;
            if (StreamingInstruments.PlainHits(whole) is { } sample && sample.All(c => c.Count == 1 && c[0].Start == 0)) sides = [.. sample.Select(c => (c[0].Sample, c[0].Gain))];
            ((short[] Left, short[] Right) head, LiveKitTail? tail) = sides is null
                ? LiveKitTail.Write(slow.SamplesPerBar, count * slow.SamplesPerBar, whole.Channels == 1, FramesOf(whole))
                : LiveKitTail.Of((sides[0].Sample, sides[^1].Sample), slow.SamplesPerBar, count * slow.SamplesPerBar);
            ChokeGroup.VoiceChoke choke = groups.TryGetValue(lane, out ChokeGroup.VoiceChoke? written) ? written : new ChokeGroup.VoiceChoke(string.Empty, string.Empty, false);
            // one file has one layer: a softer hit is the same one, turned down
            if (head.Left.Length == 0) continue;
            voices.Add(new LiveKitVoice(lane, [127], [head])
            {
                Gains = sides is null ? [] : [(sides[0].Gain, sides[^1].Gain)],
                Tail = tail,
                Group = choke.Group,
                Cuts = choke.Cuts,
                Self = choke.Self,
            });
        }

        if (!legacy && Twin(names) is { } together)
        {
            Take(names, together);
        }
        else
        {
            // one lane that has no sound stops the pass of all of them: each on its own then; so are the long grids of the kit before kits
            TwinRefusal.Take();   // that lane is no reason: the first of these, a voice of the block itself, says it
            foreach (string name in names)
            {
                if (Twin([name]) is { } one) Take([name], one);
            }
        }

        if (voices.Count == 0) return null;
        double fade = DrumChoke.TryFade(Text("choke-fade"), out double? ms, out _) && ms is { } given ? given : kitFade ?? DefaultChokeMs;
        string rules = string.Join(';', block.Parameters.Where(p => p.Name == "choke").Select(p => p.Value.Trim().Trim('"')));
        // the hits come from a pattern; the build plays a note of a drum-voice block at a level of its own, without the level of the kit
        double gain = block.Type == "drum-voice" ? SoundLevel.FromDb(-NotesGain(block, voiceBlocks)) : 1;
        LiveKit kit = new(voices, PitchesOf(block, voices, asWritten), rules, fade, rate, ticksPerSecond, gain);
        kit.StartReading();
        return kit;
    }

    /// <summary>How much louder a live kit plays a drums block than a drum-voice block with the same kit plays its notes, in dB.</summary>
    /// <param name="drums">The drums block.</param>
    /// <param name="voiceBlocks">The drum-voice blocks of the song.</param>
    /// <returns>The level of the kit (a pattern has it, a note has not), and that of a full hit over a full note.</returns>
    public static double NotesGain(BlockNode drums, IReadOnlyDictionary<string, BlockNode>? voiceBlocks)
    {
        ArgumentNullException.ThrowIfNull(drums);
        const double hit = 0.75;   // a full hit of a pattern (SampledInstruments.Drums)
        double kitDb = DrumKitSources.GainDbOf(DrumKitSources.KitOf(drums) is { Length: > 0 } kit ? kit : drums.Type == "drums" ? "ample-circuit" : string.Empty, voiceBlocks);
        return kitDb + SoundLevel.ToDb(hit / DrumVoiceRenderer.NoteLevel);
    }

    /// <summary>The velocity a level of a pattern stands for: a ninth for each digit, full for X.</summary>
    /// <param name="level">The level.</param>
    /// <param name="legacy">Whether the kit is the old one of ample 1, in which x is velocity 100.</param>
    /// <returns>1 to 127.</returns>
    // the kit before kits has other levels: x is 100 percent and X 127, so its percentages are velocities, and a digit is ninths of 100
    internal static int VelocityOf(char level, bool legacy = false) =>
        level == 'X' ? 127 : legacy ? (level - '0') * 100 / 9 : (int)Math.Round(127.0 * (level - '0') / 9);

    // the voice of every pitch: of a drum-voice block by the rule of its keys, else the General MIDI name, or the voice that name means in a kit
    private static int[] PitchesOf(BlockNode block, List<LiveKitVoice> voices, IReadOnlyList<string> written)
    {
        List<string> names = [.. voices.Select(v => v.Name)];
        if (block.Type == "drum-voice")
        {
            IReadOnlyDictionary<int, string> map = DrumNoteMap.TryParse(DrumKeys.MapText(block), out IReadOnlyDictionary<int, string> own, out _) ? own : new Dictionary<int, string>();
            // the voices as they are written, also one that could not be made: the names on the screen come from the same list
            return [.. DrumKeys.Of(written.Count > 0 ? written : names, map, DrumKeys.LanesOf(block)).Names.Select(n => n is null ? -1 : names.IndexOf(n))];
        }

        int[] of = new int[128];
        for (int pitch = 0; pitch < 128; pitch++)
        {
            // the sound file of a pad, or silence when it is not there: never another sound
            string? name = block.Type == "drums" && pitch >= PadSoundEdits.First ? PadSoundEdits.VoiceOf(pitch) : DrumKeys.Named(DrumNoteMap.Gm(pitch), names);
            of[pitch] = name is null ? -1 : names.IndexOf(name);
        }

        return of;
    }

    // the block without its pattern, its time and its chokes
    private static BlockNode Bare(BlockNode block)
    {
        BlockNode copy = block.CopyHeader([.. block.Sections.Select(WithoutChoke)]);
        copy.Parameters.AddRange(block.Parameters.Where(p => !LeftOut.Contains(p.Name) && !(block.Type == "drum-voice" && p.Name == "map")));
        return copy;
    }

    private static SectionNode WithoutChoke(SectionNode section)
    {
        SectionNode copy = new() { Kind = section.Kind, Label = section.Label, Path = section.Path, Line = section.Line, CloseLine = section.CloseLine };
        copy.Parameters.AddRange(section.Parameters);
        copy.Sections.AddRange(section.Sections.Where(s => s.Kind != "choke").Select(WithoutChoke));
        return copy;
    }

    /// <summary>The lanes a pattern names, in its order, lower case.</summary>
    /// <param name="text">The text of the pattern.</param>
    /// <returns>The names, a repeated one again.</returns>
    internal static IEnumerable<string> LanesOf(string text) => Lane().Matches(text).Select(m => m.Groups[1].Value.ToLowerInvariant());

    [GeneratedRegex(@"([A-Za-z][A-Za-z0-9_-]*):", RegexOptions.CultureInvariant)]
    private static partial Regex Lane();

    // the frames of a twin, left and right one after the other
    private static Action<short[], int> FramesOf(IStreamingInstrument twin)
    {
        int sides = twin.Channels == 1 ? 1 : 2;
        int[] buffer = new int[Block * sides];
        return (into, count) =>
        {
            twin.Render(buffer.AsSpan(0, count * sides), count, sides);
            for (int i = 0; i < count; i++) (into[i * 2], into[(i * 2) + 1]) = (FixedAudio.Clip(buffer[i * sides]), FixedAudio.Clip(buffer[(i * sides) + sides - 1]));
        };
    }

    // the hits of one voice, soft to loud, as shared samples with a gain for each side; null for a voice that is silent
    private static (IReadOnlyList<(short[] Left, short[] Right)>? Hits, IReadOnlyList<(int Left, int Right)> Gains) HitsOf(
        IReadOnlyList<IReadOnlyList<(long Start, short[] Sample, int Gain)>> plain, long from, int length)
    {
        (short[] Left, short[] Right)[] hits = new (short[], short[])[Levels.Length];
        (int Left, int Right)[] gains = new (int, int)[Levels.Length];
        for (int h = 0; h < hits.Length; h++)
        {
            long at = from + (h * (long)length);
            (short[] Sample, int Gain) Side(int channel)
            {
                foreach ((long start, short[] sample, int gain) in plain[channel])
                {
                    if (start == at) return (sample, gain);
                }

                return ([], 0);
            }

            (short[] left, int leftGain) = Side(0);
            (short[] right, int rightGain) = plain.Count == 1 ? (left, leftGain) : Side(1);
            (hits[h], gains[h]) = ((left, right), (leftGain, rightGain));
        }

        return hits.Select((hit, h) => LiveKit.LengthOf(hit, gains[h])).Any(n => n > 0) ? (hits, gains) : (null, gains);
    }

    // the hits of one voice rendered (the kit before kits, whose voices are no samples), each without the silence after it; null for a voice that is silent.
    // wide: a hit over full scale is halved until it fits, and its gain says how often
    private static ((short[] Left, short[] Right)[]? Hits, (int Left, int Right)[] Gains) HitsOf(IStreamingInstrument twin, long from, int length, bool wide, ref int[] room)
    {
        int sides = twin.Channels == 1 ? 1 : 2;
        int[] buffer = new int[Block * sides];
        int[] left = room.Length >= length ? room : room = new int[length], right = sides == 1 ? left : new int[length];
        (short[] Left, short[] Right)[] hits = new (short[], short[])[Levels.Length];
        (int Left, int Right)[] gains = new (int, int)[Levels.Length];
        bool any = false;
        if (twin.Position != from) throw new InvalidOperationException("the voices are read in their order: " + twin.Position.ToString(CultureInfo.InvariantCulture));
        for (int h = 0; h < hits.Length; h++)
        {
            int last = -1, peak = 0;
            for (int done = 0; done < length;)
            {
                int count = Math.Min(Block, length - done);
                twin.Render(buffer.AsSpan(0, count * sides), count, sides);
                for (int i = 0; i < count; i++)
                {
                    int l = buffer[i * sides], r = buffer[(i * sides) + sides - 1];
                    left[done + i] = wide ? l : FixedAudio.Clip(l);
                    right[done + i] = wide ? r : FixedAudio.Clip(r);
                    peak = Math.Max(peak, Math.Max(Math.Abs(l), Math.Abs(r)));
                    if (l != 0 || r != 0) last = done + i;
                }

                done += count;
            }

            int halves = 0;
            while (wide && peak >> halves > short.MaxValue) halves++;
            short[] Kept(int[] side) => Array.ConvertAll(side[..(last + 1)], v => (short)(v >> halves));
            short[] kept = Kept(left);
            hits[h] = (kept, sides == 1 ? kept : Kept(right));
            gains[h] = (32768 << halves, 32768 << halves);
            any |= last >= 0;
        }

        return (any ? hits : null, gains);
    }
}
