using System.Globalization;
using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Engine.Segments;

internal sealed partial class SegmentPlanner
{
    /// <summary>Gets how many times a block's range was really made (a memoised fan-out range counts once), by block name.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<string, int> Computed => shared.Stats.Computed;

    // the blocks that two or more blocks read: a range of such a block is made once while one top-level range is planned
    private readonly HashSet<string> fanOut;   // immutable once the planner is made: shared by every front without a lock

    private static HashSet<string> FanOutOf(AmpleDocument doc) => [.. doc.Blocks.SelectMany(b => b.Froms.Where(f => !f.Disabled).Select(f => (Consumer: b.Name, f.Block))).Distinct()
        .GroupBy(x => x.Block).Where(g => g.Count() >= 2).Select(g => g.Key)];

    // the fan-out memo and the depth are the request's (PlanContext): two requests never see each other's ranges
    private short[][] Compute(PlanContext ctx, string name, long a, long b)
    {
        ctx.Check();
        if (fanOut.Contains(name) && ctx.FanMemo.TryGetValue((name, a, b), out short[][]? held)) return held;
        if (ctx.Adaptive is null) Computed.AddOrUpdate(name, 1, static (_, n) => n + 1);   // Adaptive Live is counted on its own run
        ctx.Depth++;
        try
        {
            short[][] made = ComputeCore(ctx, name, a, b);
            if (fanOut.Contains(name)) ctx.FanMemo[(name, a, b)] = made;
            return made;
        }
        finally
        {
            if (--ctx.Depth == 0) ctx.FanMemo.Clear();   // the memo lives for one top-level range: a later range may be asked with other state
        }
    }

    /// <summary>The key input of a compressor (its sidechain), a gate, a limiter or a plugin, or the voice of a talkbox (its modulator, read at the same frames as a key), or null.</summary>
    internal static FromLine? KeyOf(BlockNode block) => block.Type switch
    {
        "compressor" or "plugin-effect" => block.Froms.FirstOrDefault(f => !f.Disabled && f.Input == "key"),
        "gate" or "limiter" when block.Sections.Count > 0 || !KeyInput.Word.IsLegacy(block) => block.Froms.FirstOrDefault(f => !f.Disabled && f.Input == "key"),
        "talkbox" => block.Froms.FirstOrDefault(f => !f.Disabled && f.Input == "modulator"),
        _ => null,
    };

    // the key's frames [a, b) as two interleaved channels, `count` frames long: the same take frames as the sound that reaches the keyed twin;
    // frames from `limit` on (the input's end) and from the key's own end are 0, as Build's keyed render reads them
    internal int[]? KeyFrames(FromLine? key, long a, long b, int count, long limit) => KeyFrames(new PlanContext(), key, a, b, count, limit);

    internal int[]? KeyFrames(PlanContext ctx, FromLine? key, long a, long b, int count, long limit)
    {
        if (key is null) return null;
        short[][] heard = Range(ctx, key.Block, a, b);
        long end = Math.Min(limit, Length(key.Block));
        int[] y = new int[2 * count];
        for (int f = 0; f < count; f++)
        {
            if (a + f >= end) break;
            y[2 * f] = heard[0][f];
            y[(2 * f) + 1] = heard[1][f];
        }

        return y;
    }

    // the bar where an input of a timeline block starts (BuildEngine.PlacedAt), in frames; 0 for an input that is padded to the song
    private long PlacedShift(BlockNode owner, FromLine from)
    {
        if (owner.Type == "join") return JoinStartOf(owner, from);   // a join places its inputs one after the other, not at a bar
        // a send without a placement puts its sounds on their own bars (InputPlaces), counted from the bar where it begins
        if (owner.Type == "send") return -(long)BuildEngine.InputShift(doc, spec, owner, from) * Bar;
        int placed = BuildEngine.PlacedAt(doc, spec, owner, from);
        return placed > 0 ? (long)(placed - 1) * Bar : 0;
    }

    /// <summary>
    /// Build's <see cref="BuildEngine.InputShift"/> in frames, counted as <c>Shift</c> counts them (input frame = own frame - shift):
    /// a placed effect that starts at another bar than its input reads its input from its own first bar and only over its own bars.
    /// 0 for every other block. A shape whose inputs Build moves and the planner cannot follow (several inputs, a key, a time
    /// mapping, a whole-take measure) is refused, not guessed.
    /// </summary>
    private long EffectShift(BlockNode block)
    {
        if (BlockTiming.IsTimeline(block) || InstrumentLike(block) || (block.Type == "send" && block.Parts.Count == 0)) return 0;   // a send: ReadShift, per sound
        long shift = 0;
        foreach (FromLine f in block.Froms.Where(f => !f.Disabled))
        {
            int bars = BuildEngine.InputShift(doc, spec, block, f);
            if (bars == 0 && Window(block) is null) continue;
            bool plain = f.Input == "in" && KeyOf(block) is null
                && block.Type is not ("crossfade" or "vocoder" or "reverse" or "convolution" or "follow");
            if (!plain)
            {
                string what = Window(block) is null ? $"a placed {block.Type} whose input '{f.Input}' starts at another bar"
                    : $"a {block.Type} with at/for after a mixer (it plays only its own bars from ample 3; its input '{f.Input}' is cut to them)";
                throw new NotSupportedException($"{block.Name}: {what} is built, not live");
            }
            shift = -(long)bars * Bar;
        }

        return shift;
    }

    // the window of an effect with at/for after a mixer, a bus or the master (EffectWindow, ample 3): Build makes it a placed effect on its own bars
    private (int At, int Bars)? Window(BlockNode block) =>
        InstrumentLike(block) ? null : EffectWindow.Of(block, doc.Blocks, AmpleVersions.Of(doc));

    // whether Build cuts the input of the effect to its own bars: it is placed at another bar than its input, or it has a window after an arranged sound
    private bool Cropped(BlockNode block) => EffectShift(block) != 0 || Window(block) is not null;

    // the input of a shifted effect as Build gives it (BuildEngine.InputShift): cut at the effect's own end, silence from there;
    // `first` is the own frame of heard[.][0]
    private short[][] CutAtEnd(BlockNode block, short[][] heard, long first)
    {
        if (!Cropped(block)) return heard;
        long end = Length(block.Name), from = Math.Max(0, end - first);
        if (from >= heard[0].LongLength) return heard;
        // heard may be a memoised range of the input: never write into it
        short[][] cut = [(short[])heard[0].Clone(), (short[])heard[1].Clone()];
        for (int c = 0; c < 2; c++) Array.Clear(cut[c], (int)from, cut[c].Length - (int)from);
        return cut;
    }

    /// <summary>What a block's input state is valid for: its one input (and key), or every input of a mixer with where it sits and the mixer's own values.</summary>
    private string InputsIdentity(BlockNode block)
    {
        StringBuilder key = new();
        if (IsSumming(block)) return MixIdentity(block, f => ChainIdentity(f.Block));

        key.Append("\ninput=").Append(ChainIdentity(Input(block).Block));
        if (KeyOf(block) is { } keyFrom) key.Append("\nkey=").Append(ChainIdentity(keyFrom.Block));
        return key.ToString();
    }

    /// <summary>Whether the block sums or blends several inputs frame by frame, with no memory and no look-ahead (a mixer, a bus, a crossfade).</summary>
    private static bool IsSumming(BlockNode block) => block.Type is "mixer" or "bus" or "crossfade" or "send" or "join";

    // the shape the planner plays: no control on it, and only the inputs it knows (a mixer's in1 to in512, a crossfade's a and b); anything else is refused, not guessed
    private static void RefuseMixShape(BlockNode block)
    {
        if (block.Type == "crossfade")
        {
            if (block.ControlRefs.Count > 0) throw new NotSupportedException($"{block.Name}: the planner takes no control on a crossfade");
            string[] known = ["a", "b"];
            if (block.Froms.Any(f => !f.Disabled && !known.Contains(f.Input))) throw new NotSupportedException($"{block.Name}: a crossfade has only the inputs a and b");
            return;
        }

        if (block.Type == "send")
        {
            RefuseSendShape(block);
            return;
        }

        if (block.Type == "join")
        {
            RefuseJoinShape(block);
            return;
        }

        if (block.ControlRefs.Count > 0) throw new NotSupportedException($"{block.Name}: the planner takes no control on a mixer");
        if (block.Type == "bus" && Text(block, "gain") is { } gain
            && ControlBinding.Is(gain.Trim().Trim('"'))) throw new NotSupportedException($"{block.Name}: the planner takes no control on the gain of a bus");
        // a fader curve (auto, lfo, env) is read per song frame as Build reads it (MovingFader); a control on the fader is not
        if (MixFader.Fixed(Text(block, "fader"), Text(block, "fader-curve")) is null && !FaderMoves(block))
            throw new NotSupportedException($"{block.Name}: the planner takes no control on the fader");
        foreach (FromLine f in block.Froms.Where(f => !f.Disabled)) MixLane(block, f);
    }

    private static string? Text(BlockNode block, string name) => block.Parameters.FirstOrDefault(p => p.Name == name)?.Value;

    // the fader of a bus or mixer that moves along a curve, as Build's mixer reads it (Fader, at the song's samples per bar); null when it is fixed or a control
    private Fader? MovingFader(BlockNode block) =>
        FaderMoves(block) ? Fader.Of(FaderText(block), (Text(block, "fader-curve") ?? string.Empty).Trim().Trim('"'), Bar, Rate) : null;

    private static bool FaderMoves(BlockNode block) => Automation.Is(FaderText(block));

    private static string FaderText(BlockNode block) => (Text(block, "fader") ?? string.Empty).Trim().Trim('"').Trim();

    // the lane number of a mixer input ("in3" is 3), or a refusal
    private static int MixLane(BlockNode block, FromLine f)
    {
        if (!f.Input.StartsWith("in", StringComparison.Ordinal) || !int.TryParse(f.Input.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out int k) || k is < 1 or > MixChannels.Most)
        {
            throw new NotSupportedException($"{block.Name}: the input '{f.Input}' is not one of the mixer's sound inputs");
        }

        return k;
    }

    // where an input is read: a mixer or bus input sits at its placement on the song's time, a crossfade reads both at the same frames (Mix and Crossfade below)
    private long ReadShift(BlockNode owner, FromLine from) => owner.Type == "crossfade" ? 0 : PlacedShift(owner, from);

    /// <summary>
    /// Everything a summing block's output depends on apart from the sound of its inputs: the song-wide bus solo applied, its placed parts, every value, and each input with
    /// its place; <paramref name="input"/> says what to record of each input (its chain identity for a state, its key over the span for a segment).
    /// </summary>
    private string MixIdentity(BlockNode block, Func<FromLine, string> input)
    {
        block = BuildEngine.ApplyBusSolo(block, doc);   // a bus muted by the song's solo has other state than the same bus alone
        StringBuilder key = new();
        foreach (Part part in block.Parts) key.Append("\npart=").Append(part.At).Append(':').Append(part.Length);   // a placed crossfade has its length from it
        foreach (var p in block.Parameters.OrderBy(p => p.Name, StringComparer.Ordinal)) key.Append('\n').Append(p.Name).Append('=').Append(p.Value);
        if (block.Type == "send") key.Append("\noutput=").Append(SendOutput(block));   // its two outputs are two sounds
        foreach (FromLine f in block.Froms.Where(f => !f.Disabled).OrderBy(f => f.Input, StringComparer.Ordinal))
        {
            key.Append("\nin:").Append(f.Input).Append('@').Append(PlacedShift(block, f)).Append('=').Append(input(f));
        }

        return key.ToString();
    }

    /// <summary>
    /// Frames [a, b) of a mixer exactly as Build's mixer makes them: every input is read at its place on the song's time, scaled by its pan (a table) and gain (a
    /// Q15 factor; muted, or not soloed while another is), added as <c>sample * gain / 32768</c> in 64 bits, and the sum is limited to 16 bits.
    /// </summary>
    // what a mixer or bus reads its inputs with, one rule for the 16-bit sum and the float one: per input its gain (Q15), its pan scales (Q15), its shift, and the bus values
    private sealed record MixSetup(bool Mono, bool Scaled, int BusGain, Fader? Moving, FromLine[] Lines, int[] Lanes, int[] Gains, int[][] Scales, long[] Shifts,
        ChannelCurves? Channels, LiveCurve? BusCurve)
    {
        /// <summary>The gain of the whole mix at a frame of the song: the gain of the bus (a number or its curve) times the fader, as Build multiplies them.</summary>
        public int Whole(long frame) => Moving is null && BusCurve is null ? BusGain
            : (int)((long)(BusCurve is null ? BusGain : (int)((long)BusCurve.At(frame) * BusGain / 32768)) * (Moving?.At(frame) ?? 32768) / 32768);

        /// <summary>The gain and the two scales of an input at a frame of the song: its curves (gain2, pan2) where it has them.</summary>
        public (int Gain, int Left, int Right) At(int index, long frame) => Channels is not { } moving ? (Gains[index], Scales[index][0], Scales[index][1])
            : (moving.Gain(Lanes[index], frame, Gains[index]), moving.Left(Lanes[index], frame, Scales[index][0]), moving.Right(Lanes[index], frame, Scales[index][1]));

        /// <summary>Whether an input follows a curve.</summary>
        public bool Moves(int index) => Channels?.Moves(Lanes[index]) == true;
    }

    private MixSetup MixSetupOf(BlockNode block)
    {
        RefuseMixShape(block);
        string? Text(string name) => block.Parameters.FirstOrDefault(p => p.Name == name)?.Value;
        bool mono = Text("channels")?.Trim().Trim('"') == "mono";
        bool bus = block.Type == "bus";
        int busGain = bus && Text("mute")?.Trim().Trim('"') == "on" ? 0 : bus ? FixedAudio.GainFromCentiDb(Decibels.Hundredths(Text("gain"), 0)) : 0;
        // a fixed fader (Fader, as Build) times the bus gain; a mixer has no gain, so the fader alone; a moving one is read per frame of the song below
        Fader? moving = MovingFader(block);
        int fader = moving is null ? MixFader.Fixed(Text("fader"), Text("fader-curve")) ?? 32768 : 32768;
        // a curve on the gain of a bus (a fade too): its number at every frame of the song in the place of the fixed one; the fixed fader is folded in after it, as Build does
        LiveCurve? busCurve = bus && busGain != 0 && ChannelCurves.IsCurve(Text("gain"))
            ? LiveCurve.Of(Text("gain")!.Trim().Trim('"'), new StreamTiming(1, Bar, Rate, Rate, 4, 1, false, false), FixedAudio.GainFromCentiDb, fades: true, scale: 100)
                ?? throw new NotSupportedException($"{block.Name}: the gain cannot be read")
            : null;
        if (busCurve is not null) busGain = 32768;
        bool scaled = bus || fader != 32768 || moving is not null;
        if (scaled) busGain = (int)((long)(bus ? busGain : 32768) * fader / 32768);
        string[] gains = (Text("gains") ?? "0 0 0 0").Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string[] pans = (Text("pan") ?? "c").Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string[] mutes = (Text("mutes") ?? string.Empty).Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string[] solos = (Text("solos") ?? string.Empty).Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool On(string[] list, int k) => k - 1 < list.Length && list[k - 1].Equals("on", StringComparison.OrdinalIgnoreCase);
        int top = MixChannels.Top(block);   // the inputs that exist: 16, or more when the block has more
        bool anySolo = Enumerable.Range(1, MixChannels.SoloTop(block)).Any(k => On(solos, k));
        // gain2 and pan2 go before the item of the list, as in Build's mixer
        string? Level(int k) => MixChannels.Own(Text, "gain", k) is { } own ? ChannelCurves.IsCurve(own) ? "0" : own : k - 1 < gains.Length ? gains[k - 1] : null;
        string? Place(int k) => MixChannels.Own(Text, "pan", k) is { } own ? ChannelCurves.IsCurve(own) ? "c" : own : k - 1 < pans.Length ? pans[k - 1] : null;
        ChannelCurves? channels = ChannelCurves.Of(Text, Bar, Rate, k => On(mutes, k) || (anySolo && !On(solos, k)), top);
        int PanOf(int k) => Place(k) is { } place
            ? place.ToLowerInvariant() switch
            {
                "l" or "left" => -(PanTable.Range * 100),
                "r" or "right" => PanTable.Range * 100,
                "c" or "centre" or "center" => 0,
                var text => Math.Clamp(Decibels.Hundredths(text, 0), -(PanTable.Range * 100), PanTable.Range * 100),
            }
            : 0;
        FromLine[] lines = [.. block.Froms.Where(f => !f.Disabled)];
        int[] laneOf = new int[lines.Length];
        int[] gainOf = new int[lines.Length];
        int[][] scaleOf = new int[lines.Length][];
        long[] shiftOf = new long[lines.Length];
        for (int index = 0; index < lines.Length; index++)
        {
            FromLine f = lines[index];
            int k = MixLane(block, f);
            laneOf[index] = k;
            int db = Level(k) is { } level ? Decibels.Hundredths(level, 0) : 0;
            gainOf[index] = On(mutes, k) || (anySolo && !On(solos, k)) ? 0 : FixedAudio.GainFromCentiDb(db);
            int pan = PanOf(k);
            scaleOf[index] =
            [
                pan == 0 ? 32768 : (int)Math.Min(32768, (long)PanTable.LeftGainCenti(pan) * 32768 / PanTable.LeftGain(0)),
                pan == 0 ? 32768 : (int)Math.Min(32768, (long)PanTable.RightGainCenti(pan) * 32768 / PanTable.RightGain(0)),
            ];
            shiftOf[index] = ReadShift(block, f);
        }

        return new MixSetup(mono, scaled, busGain, moving, lines, laneOf, gainOf, scaleOf, shiftOf, channels, busCurve);
    }

    /// <summary>
    /// Frames [a, b) of a mixer exactly as Build's mixer makes them: every input is read at its place on the song's time, scaled by its pan (a table) and gain (a
    /// Q15 factor; muted, or not soloed while another is), added as <c>sample * gain / 32768</c> in 64 bits, and the sum is limited to 16 bits.
    /// </summary>
    private short[][] Mix(PlanContext ctx, BlockNode block, long a, long b)
    {
        block = BuildEngine.ApplyBusSolo(block, doc);   // the song-wide bus solo, by Build's own function (the mute on the built copy)
        MixSetup m = MixSetupOf(block);
        int count = (int)(b - a);
        long[][] sum = [new long[count], new long[count]];
        FromLine[] lines = m.Lines;
        // the inputs are independent chains: side by side (the sum is in whole numbers, so their order does not change it)
        short[][][] heard = ctx.Adaptive is { Parallelism: > 1 } run && lines.Length > 1 ? AdaptiveInputs(ctx, run, block, lines, a, b)
            : EachInput(ctx, lines, (front, sub, i) => front.Range(sub, lines[i].Block, a - m.Shifts[i], b - m.Shifts[i]));
        for (int index = 0; index < lines.Length; index++)
        {
            int gain = m.Gains[index];
            int[] scale = m.Scales[index];
            short[][] x = heard[index];
            if (m.Moves(index))
            {
                for (int i = 0; i < count; i++)
                {
                    (int level, int left, int right) = m.At(index, a + i);
                    sum[0][i] += (long)PanTable.Apply(x[0][i], left) * level / 32768;
                    sum[1][i] += (long)PanTable.Apply(x[1][i], right) * level / 32768;
                }

                continue;
            }

            for (int c = 0; c < 2; c++)
            {
                for (int i = 0; i < count; i++) sum[c][i] += (long)PanTable.Apply(x[c][i], scale[c]) * gain / 32768;
            }
        }

        if (m.Scaled)
        {
            // after the sum, before the mean and the limiter, as Build; a moving fader is a gain per frame: the bus gain times the knob at that frame of the song
            for (int i = 0; i < count; i++)
            {
                long g = m.Whole(a + i);
                sum[0][i] = sum[0][i] * g / 32768;
                sum[1][i] = sum[1][i] * g / 32768;
            }
        }

        if (m.Mono)
        {
            for (int i = 0; i < count; i++) sum[0][i] = (sum[0][i] + sum[1][i]) / 2;
            sum[1] = sum[0];
        }

        return [[.. sum[0].Select(v => FixedAudio.Limit(v, true))], [.. sum[1].Select(v => FixedAudio.Limit(v, true))]];
    }

    // the fade amounts of a crossfade over its whole take (the 16-bit and the float crossfade read the same ones)
    private (int[] Out, int[] In) CrossfadeAmounts(BlockNode block, long length)
    {
        string Value(string name) => block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"')
            ?? (spec.Templates[block.Type].Parameters.GetValueOrDefault(name) ?? string.Empty);
        FadeSpec Spec(bool fadeIn) => Fades.Parse(Fades.Expression(fadeIn, Value("start"), Value("length"), Value("shape")));
        return (Fades.Amount(Spec(false), Rate, Bar, 1, checked((int)length)), Fades.Amount(Spec(true), Rate, Bar, 1, checked((int)length)));
    }

    // the length Build gives a crossfade (it is no timeline block): BuildEngine.EffectiveBars, the one definition
    private int CrossfadeBars(BlockNode block) => BuiltBars(block);

    private long CrossfadeInputLength(BlockNode block, string port) =>
        block.Froms.FirstOrDefault(f => !f.Disabled && f.Input == port) is { } from ? Length(from.Block) : 0;

    /// <summary>
    /// Frames [a, b) of a crossfade block as Build makes them: a fades out and b fades in (Fades.Amount at the absolute frames of the whole take), a
    /// missing input or a frame past an input's end is silence, and the take is as long as the longest input or the song.
    /// </summary>
    private short[][] Crossfade(PlanContext ctx, BlockNode block, long a, long b)
    {
        RefuseMixShape(block);
        long length = Length(block.Name);
        int count = (int)(b - a);
        short[][] first = Side("a"), second = Side("b");
        short[][] Side(string port)
        {
            FromLine? from = block.Froms.FirstOrDefault(f => !f.Disabled && f.Input == port);
            return from is null ? [new short[count], new short[count]] : Range(ctx, from.Block, a, b);
        }

        // the amounts of the whole take, as Build makes them; the range reads them at its absolute frames (an amount depends only on the frame)
        (int[] outAmount, int[] inAmount) = CrossfadeAmounts(block, length);
        short[][] y = [new short[count], new short[count]];
        for (int c = 0; c < 2; c++)
        {
            for (int i = 0; i < count; i++) y[c][i] = CrossfadeRenderer.Mix(first[c][i], outAmount[a + i], second[c][i], inAmount[a + i]);
        }

        return y;
    }

}
