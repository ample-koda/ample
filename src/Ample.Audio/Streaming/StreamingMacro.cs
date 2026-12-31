using Ample.Audio.Engine;
using Ample.Audio.Mutable;
using Ample.Speech;

namespace Ample.Audio.Streaming;

/// <summary>
/// The macro block (Mutable Instruments Plaits) as a stream (Pulse): the very voices of <see cref="MacroRenderer"/> (<c>MacroRenderer.VoiceRun</c> is what the build runs
/// to the end of the take), played as far as the output needs, then summed in the build's order, taken from 48 kHz to the take's rate by the build's windowed sinc
/// (<see cref="MutableResampler.At"/>), then the gain and the rounding: the samples are the build's take bit for bit. The voices keep their state; a start inside the take
/// (<see cref="SkipTo"/>) plays the voices from their start up to it (exact, and as slow as playing that part of the take).
/// </summary>
internal sealed class MacroStream : IRetunableInstrument, IFloatInstrument
{
    private const int Ring = 16384;
    private const int Mask = Ring - 1;
    private const int Chunk = 256;   // output frames per step: the module samples they read (and the kernel before them) stay in the rings
    private const int FillStep = 2048;   // module samples summed at a time

    private readonly MacroRenderer.Knobs knobs;
    private readonly MacroRenderer.CvInputs cv = MacroRenderer.CvInputs.None;
    private readonly List<MacroRenderer.Slot>[] plan;
    private readonly Func<int, byte[]?>? userData;
    private readonly ulong seed;
    private readonly int rate;
    private readonly int length;
    private readonly int moduleLength;
    private readonly bool silent;
    private const int GainFrames = 960;   // a gain that changes while keys sound glides 20 ms at 48 kHz
    private readonly double gainTo;
    private double gain;
    private int gainLeft;
    private readonly double[]? table;
    private readonly MacroRenderer.VoiceRun?[] runs;
    private readonly float[][] voiceLeft, voiceRight;
    private float[] sumLeft = new float[Ring], sumRight = new float[Ring];
    private long summed;

    // the voices a keyboard plays (plan M25), beside those of the take: as many as the block has, each struck in turn
    private readonly System.Collections.Concurrent.ConcurrentQueue<(int Pitch, int Velocity)> keys = new();
    private MacroRenderer.VoiceRun[] hands = [];
    private long[] quiet = [];   // the samples a hand voice has been silent since its key went up; -1 while it is not played at all
    private float[][] handLeft = [], handRight = [];
    private int nextHand;
    private const float Silent = 1e-5f;
    private const long RestAfter = MacroRenderer.ModuleRate / 2;

    /// <summary>Makes this twin play by hand only: the voices of the take (a module that runs free) stop, and the keys have the voices of the block.</summary>
    internal void ByHand()
    {
        if (silent) return;
        Array.Clear(runs);
        int voices = MacroRenderer.VoicesOf(knobs, cv);
        hands = [.. Enumerable.Range(0, voices).Select(v => new MacroRenderer.VoiceRun(knobs, cv, [], v, rate, seed, userData, byHand: true))];
        quiet = [.. Enumerable.Repeat(-1L, voices)];
        handLeft = [.. hands.Select(_ => new float[Ring])];
        handRight = [.. hands.Select(_ => new float[Ring])];
    }

    /// <summary>
    /// The keys of a twin that is played by hand go on here with another gain, and with nothing else that differs: its voices and what they made move over. In the song a
    /// twin with new values fades in.
    /// </summary>
    /// <param name="playing">The twin that plays now.</param>
    /// <returns>False when more than the gain differs, or when one of the two plays a take.</returns>
    public bool TakeOver(IStreamingInstrument playing)
    {
        if (playing is not MacroStream old || hands.Length == 0 || old.hands.Length != hands.Length || Position != 0) return false;
        if (old.rate != rate || old.length != length || old.seed != seed || old.Floats != Floats || old.knobs != knobs || !SameData(old)) return false;
        old.TakeKeys();
        bool sounds = false;
        foreach (long q in old.quiet) sounds |= q >= 0;
        // changed over, not shared: the other one is not played again
        (hands, old.hands) = (old.hands, hands);
        (quiet, old.quiet) = (old.quiet, quiet);
        (handLeft, old.handLeft) = (old.handLeft, handLeft);
        (handRight, old.handRight) = (old.handRight, handRight);
        (sumLeft, old.sumLeft) = (old.sumLeft, sumLeft);
        (sumRight, old.sumRight) = (old.sumRight, sumRight);
        (nextHand, summed, Position) = (old.nextHand, old.summed, old.Position);
        gain = sounds ? old.gain : gainTo;
        gainLeft = gain == gainTo ? 0 : GainFrames;
        return true;
    }

    // the files a block names, by the place of the module they go in
    private bool SameData(MacroStream old)
    {
        if (userData is null || old.userData is null) return userData is null && old.userData is null;
        for (int slot = 0; slot < MacroRenderer.EngineNames.Length; slot++)
        {
            byte[]? mine = userData(slot), other = old.userData(slot);
            if (!ReferenceEquals(mine, other) && (mine is null || other is null || !mine.AsSpan().SequenceEqual(other))) return false;
        }

        return true;
    }

    private void GlideGain()
    {
        gain += (gainTo - gain) / gainLeft;
        if (--gainLeft == 0) gain = gainTo;
    }

    // the keys since the last call: at the next block of the module
    private void TakeKeys()
    {
        while (keys.TryDequeue(out (int Pitch, int Velocity) key))
        {
            if (key.Velocity == 0)
            {
                foreach (MacroRenderer.VoiceRun hand in hands)
                {
                    if (hand.Key == key.Pitch) hand.Up();
                }

                continue;
            }

            hands[nextHand].Down(key.Pitch, key.Velocity);
            quiet[nextHand] = 0;
            nextHand = (nextHand + 1) % hands.Length;
        }
    }

    // the hand voices up to a place of the module, each into its own ring; one that has rung out passes the blocks without playing them
    private void FillHands(long target)
    {
        for (int v = 0; v < hands.Length; v++)
        {
            MacroRenderer.VoiceRun hand = hands[v];
            while (hand.Pos < target)
            {
                if (quiet[v] < 0) hand.Rest();
                else hand.Step();
                float loudest = 0;
                for (int i = 0; i < hand.Count; i++)
                {
                    long at = hand.Start + i;
                    if (at < 0) continue;
                    handLeft[v][at & Mask] = hand.Left[i];
                    handRight[v][at & Mask] = hand.Right[i];
                    loudest = Math.Max(loudest, Math.Max(Math.Abs(hand.Left[i]), Math.Abs(hand.Right[i])));
                }

                if (quiet[v] < 0) continue;
                quiet[v] = hand.Key >= 0 || loudest > Silent ? 0 : quiet[v] + hand.Count;
                if (quiet[v] > RestAfter) quiet[v] = -1;
            }
        }
    }

    private MacroStream(MacroRenderer.Knobs knobs, List<MacroRenderer.Slot>[] plan, Func<int, byte[]?>? userData, ulong seed, int rate, int length, bool silent, double gain)
    {
        this.knobs = knobs;
        this.plan = plan;
        this.userData = userData;
        this.seed = seed;
        this.rate = rate;
        this.length = length;
        this.silent = silent;
        this.gain = gainTo = gain;
        moduleLength = MutableResampler.SourceLength(length, MacroRenderer.ModuleRate, rate);
        table = rate == MacroRenderer.ModuleRate ? null : MutableResampler.Table(MacroRenderer.ModuleRate, rate);
        runs = new MacroRenderer.VoiceRun?[plan.Length];
        voiceLeft = [.. plan.Select(_ => new float[Ring])];
        voiceRight = [.. plan.Select(_ => new float[Ring])];
        Reset();
    }

    /// <summary>Gets the block types' audio and CV inputs that a twin does not read (they are other takes at the module's rate).</summary>
    internal static readonly string[] CvInputNames = ["engine-in", "fm-in", "harmonics-in", "timbre-in", "morph-in", "trigger-in", "level-in"];

    /// <summary>Why the macro block plays its take, or null when it has a twin: an audio or CV input is connected.</summary>
    /// <param name="block">The block.</param>
    /// <returns>A short reason, or null.</returns>
    internal static string? TakeReason(Ample.Language.BlockNode block) =>
        block.Froms.Any(f => !f.Disabled && CvInputNames.Contains(f.Input)) ? "an audio or CV input is not read live: it plays its take" : null;

    /// <summary>Makes the twin of a macro block from the request Build is asked, or null when Build refuses the block (a user data file that cannot be read).</summary>
    /// <param name="r">The request (the block, its notes, the timing, the seed).</param>
    /// <returns>The stream, or null.</returns>
    public static MacroStream? Of(RenderRequest r)
    {
        string Text(string name) => r.Block.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v
            ? v
            : r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        int length = r.BarCount * r.SamplesPerBar;
        try
        {
            bool floats = FloatTake.Makes("macro", false, r.FloatMode);
            if (Text("enabled") == "off") return new MacroStream(MacroRenderer.Knobs.Default, [], null, r.Seed, r.SampleRate, length, true, 0) { Floats = floats };
            MacroRenderer.Knobs knobs = MacroRenderer.Knobs.Of(Text);
            float[]? Curve(string name) => CurveReader.PerSample(Text(name), r.SamplesPerBar, r.SampleRate, r.FirstBar, length, 0, 100) is { } c
                ? [.. c.Select(v => (float)(v / 100.0))]
                : null;
            knobs = knobs with { HarmonicsCurve = Curve("harmonics"), TimbreCurve = Curve("timbre"), MorphCurve = Curve("morph") };
            (List<SynthRenderer.SynthNote> notes, _) = SynthRenderer.VoicesOf(
                r.Inputs.GetValueOrDefault("notes"), r.FirstBar, r.BarCount, r.SamplesPerBar, r.BeatsPerBarDecimal, r.SampleRate, TieJoin.FramesOf(r));
            byte[]? Data(string option, MacroUserData.Kind kind) => MacroUserData.Read(r.ProjectRoot, r.Block.Name, option, Text(option), kind);
            Func<int, byte[]?> userData = MacroRenderer.UserData(knobs, Data("wavetable-bank", MacroUserData.Kind.WavetableBank),
                Data("terrain", MacroUserData.Kind.Terrain), Data("six-op-bank", MacroUserData.Kind.SixOpBank));
            int moduleLength = MutableResampler.SourceLength(length, MacroRenderer.ModuleRate, r.SampleRate);
            List<MacroRenderer.Note> list = [.. notes.Select(n => new MacroRenderer.Note(n.Start, n.Held, n.Pitch + (n.Fine / 100.0f), n.Velocity))];
            List<MacroRenderer.Slot>[] plan = MacroRenderer.Plan(knobs, list, r.SampleRate, moduleLength, MacroRenderer.VoicesOf(knobs, MacroRenderer.CvInputs.None));
            double gain = DeterministicMath.Exp10(Math.Clamp(Number(Text("gain"), 0), -36, 24) / 20) * 32768;
            return new MacroStream(knobs, plan, userData, r.Seed, r.SampleRate, length, false, gain) { Floats = floats };
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    // the leading number of a text, as MacroRenderer reads it (a unit after it is ignored)
    private static double Number(string text, double fallback)
    {
        string t = text.Trim();
        foreach (string unit in new[] { "dB", "%", "cents", "ct" })
        {
            if (t.EndsWith(unit, StringComparison.Ordinal))
            {
                t = t[..^unit.Length].Trim();
                break;
            }
        }

        return double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)
            ? value
            : fallback;
    }

    /// <summary>Gets a value indicating whether the build writes a float take (ample 3): <see cref="RenderFloat"/> then gives its floats.</summary>
    public bool Floats { get; init; }

    /// <inheritdoc/>
    public bool GivesFloat => Floats;

    /// <inheritdoc/>
    public void RenderFloat(Span<float> interleaved, int frames, int channels)
    {
        TakeKeys();
        int done = 0;
        while (done < frames)
        {
            int n = Math.Min(Chunk, frames - done);
            long first = Position;
            if (!silent && first < length)
            {
                long last = Math.Min(first + n, length) - 1;
                Fill(((last * MacroRenderer.ModuleRate) / rate) + MutableResampler.HalfWidth + 1);
            }

            for (int f = 0; f < n; f++, Position++)
            {
                float l = 0, r = 0;
                if (!silent && Position < length)
                {
                    (float lf, float rf) = table is null ? (sumLeft[Position & Mask], sumRight[Position & Mask]) : (Resampled(Position, sumLeft), Resampled(Position, sumRight));
                    l = MacroRenderer.FloatSample(lf, gain);
                    r = MacroRenderer.FloatSample(rf, gain);
                }

                if (gainLeft > 0) GlideGain();

                int at = (done + f) * channels;
                if (channels > 0) interleaved[at] = l;
                if (channels > 1) interleaved[at + 1] = r;
                for (int c = 2; c < channels; c++) interleaved[at + c] = r;
            }

            done += n;
        }
    }

    /// <inheritdoc/>
    public string BlockType => "macro";

    /// <inheritdoc/>
    public int Channels => 2;

    /// <inheritdoc/>
    public long LengthFrames => length;

    /// <inheritdoc/>
    public long Position { get; private set; }

    /// <inheritdoc/>
    public bool NoteOn(int pitch, int velocity)
    {
        if (hands.Length == 0) return false;   // only a twin that is played by hand
        keys.Enqueue((Math.Clamp(pitch, 0, 127), Math.Clamp(velocity, 1, 127)));
        return true;
    }

    /// <inheritdoc/>
    public void NoteOff(int pitch)
    {
        if (hands.Length > 0) keys.Enqueue((Math.Clamp(pitch, 0, 127), 0));
    }

    /// <inheritdoc/>
    public void Restart() => Reset();

    /// <inheritdoc/>
    public bool SkipTo(long frame)
    {
        // the voices carry what they played: they play again from their start up to the frame (nothing is heard), so the frames after it are the take's
        Reset();
        long to = Math.Min(frame, length);
        if (!silent && to > 0)
        {
            long target = Math.Min(moduleLength, ((to * MacroRenderer.ModuleRate) / rate) + MutableResampler.HalfWidth + 1);
            Ahead(target - (Ring / 2));
            Fill(target);
        }

        Position = frame;
        return true;
    }

    // a jump far into the take: every voice plays on its own up to a little before the place, the voices at once (they share nothing; the build plays them one
    // after the other), so a seek of 30 s with 4 voices costs a quarter of the time; nothing before the place is summed (it is never read: the kernel reaches
    // back HalfWidth), the samples from there on are summed in the build's order by Fill (Transcendence: string at 3:00 took 4.0 s, 2026-12-16)
    private void Ahead(long start)
    {
        if (start <= 0) return;
        Parallel.For(0, runs.Length, v =>
        {
            if (runs[v] is not { } run) return;
            while (run.Pos < start && run.Pos < moduleLength) run.Step();   // unheard: Fill writes and sums every sample the kernel reads
        });
        summed = Math.Min(start, moduleLength);
    }

    /// <inheritdoc/>
    public long[] SaveState() => [];

    /// <inheritdoc/>
    public void RestoreState(long[] values)
    {
    }

    private void Reset()
    {
        summed = 0;
        Position = 0;
        Array.Clear(sumLeft);
        Array.Clear(sumRight);
        for (int v = 0; v < runs.Length; v++)
        {
            Array.Clear(voiceLeft[v]);
            Array.Clear(voiceRight[v]);
            runs[v] = MacroRenderer.Plays(knobs, cv, plan[v], v) ? new MacroRenderer.VoiceRun(knobs, cv, plan[v], v, rate, seed, userData) : null;
        }
    }

    // the module's samples before target summed over the voices in the build's order (left[at] += each voice, voice 0 first)
    private void Fill(long target)
    {
        target = Math.Min(target, moduleLength);
        while (summed < target)
        {
            long step = Math.Min(summed + FillStep, target);
            for (int v = 0; v < runs.Length; v++)
            {
                if (runs[v] is not { } run) continue;
                while (run.Pos < step && run.Pos < moduleLength)
                {
                    run.Step();
                    for (int i = 0; i < run.Count; i++)
                    {
                        long at = run.Start + i;
                        if (at < 0 || at >= moduleLength) continue;
                        voiceLeft[v][at & Mask] = run.Left[i];
                        voiceRight[v][at & Mask] = run.Right[i];
                    }
                }
            }

            FillHands(step);
            for (long at = summed; at < step; at++)
            {
                float l = 0.0f, r = 0.0f;
                for (int v = 0; v < runs.Length; v++)
                {
                    if (runs[v] is null) continue;
                    l += voiceLeft[v][at & Mask];
                    r += voiceRight[v][at & Mask];
                }

                for (int v = 0; v < hands.Length; v++)
                {
                    l += handLeft[v][at & Mask];
                    r += handRight[v][at & Mask];
                }

                sumLeft[at & Mask] = l;
                sumRight[at & Mask] = r;
            }

            summed = step;
        }
    }

    /// <inheritdoc/>
    public void Render(Span<int> interleaved, int frames, int channels)
    {
        TakeKeys();
        int done = 0;
        while (done < frames)
        {
            int n = Math.Min(Chunk, frames - done);
            long first = Position;
            if (!silent && first < length)
            {
                long last = Math.Min(first + n, length) - 1;
                Fill(((last * MacroRenderer.ModuleRate) / rate) + MutableResampler.HalfWidth + 1);
            }

            for (int f = 0; f < n; f++, Position++)
            {
                int l = 0, r = 0;
                if (!silent && Position < length)
                {
                    (float lf, float rf) = table is null ? (sumLeft[Position & Mask], sumRight[Position & Mask]) : (Resampled(Position, sumLeft), Resampled(Position, sumRight));
                    l = Floats ? FloatTake.Round(MacroRenderer.FloatSample(lf, gain)) : FixedAudio.Clip((int)Math.Round(lf * gain, MidpointRounding.AwayFromZero));
                    r = Floats ? FloatTake.Round(MacroRenderer.FloatSample(rf, gain)) : FixedAudio.Clip((int)Math.Round(rf * gain, MidpointRounding.AwayFromZero));
                }

                if (gainLeft > 0) GlideGain();

                int at = (done + f) * channels;
                if (channels > 0) interleaved[at] = l;
                if (channels > 1) interleaved[at + 1] = r;
                for (int c = 2; c < channels; c++) interleaved[at + c] = r;
            }

            done += n;
        }
    }

    private float Resampled(long n, float[] ring) => MutableResampler.At(table!, MacroRenderer.ModuleRate, rate, n, ring, Mask, moduleLength);
}
