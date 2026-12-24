using Ample.Audio.Voice;
using Ample.Speech;
using Ample.Tracker.Foundations;

namespace Ample.Audio.Engine;

/// <summary>A note of the <c>opl</c> block.</summary>
/// <param name="Start">Its first frame of the take.</param>
/// <param name="Held">How long the key is down, in frames.</param>
/// <param name="Pitch">The key.</param>
/// <param name="Velocity">1 to 127.</param>
/// <param name="Pan">-100 left to 100 right; the chip has left, middle and right.</param>
/// <param name="Fine">Cents added to the pitch.</param>
/// <param name="Gain">The level mark of the note in tenths of a dB.</param>
/// <param name="Path">The slides inside the note, or null.</param>
/// <param name="Curve">The pitch curve inside the note (micro-beats from its start, cents), or null.</param>
internal sealed record OplNote(
    long Start, long Held, int Pitch, int Velocity, int Pan = 0, int Fine = 0, int Gain = 0,
    IReadOnlyList<(int Start, int End, int Pitch)>? Path = null, IReadOnlyList<(long Micro, int Value)>? Curve = null);

/// <summary>
/// The voices of the <c>opl</c> block: an OPL3 chip of the tracker (<see cref="Opl3Chip"/>) whose channels play the notes of the song. One chip has 18 channels, or
/// six with four operators; a block with more than six voices of four operators has two chips and plays their sum. The key goes to the lowest channel that is silent,
/// else to the one that was released first, else to the oldest note; a note that is taken over ends without a click. The build, Fuse, Pulse and Jam all play this
/// one engine, so a place in the song gives the same samples in each. Twin: OplEngine in web/lib/tracker-host/opl-block.mjs.
/// </summary>
internal sealed class OplEngine : Streaming.IMdaVoices
{
    /// <summary>What the module mixer does to the sound of the chip in an S3M, the format of the FM sounds (its synth-gain is 36 of 48), so a note is as loud here as there.</summary>
    internal const double Level = 6169.0 / 4096 * 36 / 48;

    private const int Block = 64;      // a pitch that moves is worked out again at these frames, counted from the start of the take
    private const int Fade = 96;       // the frames over which the jump of a note that is taken over is spread
    private const int Head = 13;
    private const int Each = 9;
    private const int Nobody = -1;
    private const int Played = -2;     // a note of a keyboard, not of the song

    private readonly OplSound sound;
    private readonly OplNote[] notes;
    private readonly (long At, int Note, bool On)[] events;
    private readonly Opl3Chip[] chips;
    private readonly OplVoice[] voices;
    private readonly VoiceTuning? tuning;
    private readonly double microPerFrame;
    private readonly long ring;        // how long a released note of this sound can still be heard
    private readonly int settle;       // the frames after which the chip gives nothing of the note before
    private readonly (int Note, int Velocity)[] live = new (int, int)[64];
    private readonly float[] pieces = new float[Block * 2];

    // per voice
    private readonly int[] note;
    private readonly int[] pitch;
    private readonly bool[] down;
    private readonly long[] since;
    private readonly long[] released;
    private readonly int[] volume;
    private readonly int[] pan;
    private readonly double[] hertz;
    private readonly long[] order;

    private int liveCount;
    private int next;
    private long orders;
    private double lastLeft;
    private double lastRight;
    private double jumpLeft;
    private double jumpRight;
    private int waiting;               // frames in which the last value stands still while the chip changes notes
    private bool measure;
    private int faded = Fade;

    /// <summary>Initializes a new instance of the <see cref="OplEngine"/> class: silence at frame 0.</summary>
    /// <param name="sound">The sound.</param>
    /// <param name="tuning">The pitch of the keys, or null for equal temperament.</param>
    /// <param name="notes">The notes.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="bpm">Quarter notes per minute, for the curves inside a note.</param>
    /// <param name="length">The frames of the take; a note that starts at or after it does not play.</param>
    public OplEngine(OplSound sound, VoiceTuning? tuning, IReadOnlyList<OplNote> notes, int rate, double bpm, long length)
    {
        this.sound = sound;
        this.tuning = tuning;
        this.notes = [.. notes];
        microPerFrame = 1_000_000.0 * bpm / (60.0 * rate);
        List<(long At, int Note, bool On)> all = [];
        for (int i = 0; i < this.notes.Length; i++)
        {
            OplNote n = this.notes[i];
            if (n.Start >= length) continue;
            long start = Math.Max(0, n.Start);
            all.Add((start, i, true));
            all.Add((start + Math.Max(1, n.Held), i, false));
        }

        // in time order; at one frame the keys go up before others go down, then in the order of the notes
        events = [.. all.OrderBy(e => e.At).ThenBy(e => e.On).ThenBy(e => e.Note)];
        Notes = [.. this.notes.Select(n => (n.Start, n.Held, n.Pitch, n.Velocity))];
        long frames = OplVoice.ReleaseFrames(sound.Patch);
        ring = frames >= 1L << 40 ? long.MaxValue : (frames * rate / Opl3Chip.NativeRate) + 1;
        settle = (2 * rate / Opl3Chip.NativeRate) + 1;
        bool four = sound.Patch.FourOperators;
        chips = [.. Enumerable.Range(0, four && sound.Voices > 6 ? 2 : 1).Select(_ => new Opl3Chip(rate))];
        voices = new OplVoice[sound.Voices];
        for (int v = 0; v < voices.Length; v++) voices[v] = new OplVoice(chips[four ? v / 6 : 0], four ? (v % 6 / 3 * 9) + (v % 3) : v, four);
        note = new int[voices.Length];
        pitch = new int[voices.Length];
        down = new bool[voices.Length];
        since = new long[voices.Length];
        released = new long[voices.Length];
        volume = new int[voices.Length];
        pan = new int[voices.Length];
        hertz = new double[voices.Length];
        order = new long[voices.Length];
        Seek(0);
    }

    /// <inheritdoc/>
    public long Position { get; private set; }

    /// <inheritdoc/>
    public IReadOnlyList<(long Start, long Held, int Pitch, int Velocity)> Notes { get; }

    /// <summary>Gets how many voices still sound at <see cref="Position"/> (for the tests).</summary>
    internal int Sounding => Enumerable.Range(0, voices.Length).Count(v => !Idle(v, Position));

    /// <inheritdoc/>
    public void Seek(long frame)
    {
        lock (live) liveCount = 0;
        foreach (Opl3Chip chip in chips) chip.Reset();
        SetUp();
        for (int v = 0; v < voices.Length; v++)
        {
            note[v] = Nobody;
            pitch[v] = 0;
            down[v] = false;
            since[v] = 0;
            released[v] = 0;
            volume[v] = 0;
            pan[v] = 128;
            hertz[v] = 0;
            order[v] = 0;
        }

        orders = 0;
        lastLeft = lastRight = jumpLeft = jumpRight = 0;
        waiting = 0;
        measure = false;
        faded = Fade;
        next = 0;
        while (next < events.Length && events[next].At < frame) next++;
        Position = frame;
    }

    // the registers of the sound itself, the same for every voice
    private void SetUp()
    {
        foreach (OplVoice voice in voices) voice.SetPatch(sound.Patch);
        foreach (Opl3Chip chip in chips)
        {
            // a voice of the chip knows only its own pair of channels: all six are set here
            if (sound.Patch.FourOperators) chip.Write(0x104, 0x3F);
            chip.Write(0xBD, (byte)((sound.DeepTremolo ? 0x80 : 0) | (sound.DeepVibrato ? 0x40 : 0)));
        }
    }

    /// <inheritdoc/>
    public void Render(Span<float> left, Span<float> right)
    {
        int done = 0;
        while (done < left.Length)
        {
            Happen();
            int room = (int)Math.Min(left.Length - done, Block - (Position % Block));
            if (next < events.Length) room = (int)Math.Min(room, Math.Max(1, events[next].At - Position));
            Mix(left.Slice(done, room), right.IsEmpty ? right : right.Slice(done, room));
            done += room;
            Position += room;
        }
    }

    // everything that happens at this frame, before it sounds
    private void Happen()
    {
        long t = Position;
        if (t % Block == 0)
        {
            for (int v = 0; v < voices.Length; v++)
            {
                if (note[v] < 0 || (notes[note[v]].Path is null && notes[note[v]].Curve is null) || Idle(v, t)) continue;
                double now = HertzOf(notes[note[v]], t);
                if (now == hertz[v]) continue;
                hertz[v] = now;
                voices[v].SetPitch(now);
            }
        }

        while (next < events.Length && events[next].At <= t)
        {
            (_, int n, bool on) = events[next++];
            if (on) Strike(n, notes[n].Pitch, LevelOf(notes[n]), PanOf(notes[n].Pan), HertzOf(notes[n], t), t);
            else Release(n, -1, t);
        }

        if (liveCount == 0) return;
        lock (live)
        {
            for (int i = 0; i < liveCount; i++)
            {
                (int key, int velocity) = live[i];
                if (velocity > 0) Strike(Played, key, LevelOf(velocity, 0), 128, HertzOf(key, 0), t);
                else Release(Played, key, t);
            }

            liveCount = 0;
        }
    }

    private bool Idle(int v, long t) => note[v] == Nobody || (!down[v] && t - released[v] >= ring);

    private int Pick(long t)
    {
        for (int v = 0; v < voices.Length; v++)
        {
            if (Idle(v, t)) return v;
        }

        int best = -1;
        for (int v = 0; v < voices.Length; v++)
        {
            if (!down[v] && (best < 0 || released[v] < released[best] || (released[v] == released[best] && order[v] < order[best]))) best = v;
        }

        if (best >= 0) return best;
        best = 0;
        for (int v = 1; v < voices.Length; v++)
        {
            if (order[v] < order[best]) best = v;
        }

        return best;
    }

    private void Strike(int n, int key, int loud, int side, double hz, long t)
    {
        int v = Pick(t);
        if (!Idle(v, t))
        {
            waiting = settle;
            measure = false;
            faded = Fade;
        }

        note[v] = n;
        pitch[v] = key;
        down[v] = true;
        since[v] = t;
        released[v] = 0;
        volume[v] = loud;
        pan[v] = side;
        hertz[v] = hz;
        order[v] = ++orders;
        voices[v].SetVolume(loud);
        voices[v].SetPan(side);
        voices[v].NoteOn(hz);
    }

    // the voice of a note of the song, or every voice that a key of the keyboard holds
    private void Release(int n, int key, long t)
    {
        for (int v = 0; v < voices.Length; v++)
        {
            if (!down[v] || note[v] != n || (n == Played && pitch[v] != key)) continue;
            down[v] = false;
            released[v] = t;
            voices[v].NoteOff();
        }
    }

    private void Mix(Span<float> left, Span<float> right)
    {
        Span<float> stereo = pieces.AsSpan(0, left.Length * 2), other = stackalloc float[left.Length * 2];
        chips[0].Render(stereo, left.Length);
        other.Clear();
        if (chips.Length > 1) chips[1].Render(other, left.Length);
        for (int i = 0; i < left.Length; i++)
        {
            double l = ((double)stereo[i * 2] + other[i * 2]) * Level, r = ((double)stereo[(i * 2) + 1] + other[(i * 2) + 1]) * Level;
            if (waiting > 0)
            {
                l = lastLeft;
                r = lastRight;
                measure = --waiting == 0;
            }
            else
            {
                if (measure)
                {
                    jumpLeft = lastLeft - l;
                    jumpRight = lastRight - r;
                    faded = 0;
                    measure = false;
                }

                if (faded < Fade)
                {
                    l += jumpLeft * (Fade - faded) / Fade;
                    r += jumpRight * (Fade - faded) / Fade;
                    faded++;
                }
            }

            lastLeft = l;
            lastRight = r;
            left[i] = (float)l;
            if (!right.IsEmpty) right[i] = (float)r;
        }
    }

    /// <summary>The volume of the chip for a note, 0 to 63: what a module gives a note of the same level.</summary>
    internal static int LevelOf(int velocity, int gainTenths)
    {
        double level = Math.Clamp(velocity, 0, 127) / 127.0;
        if (gainTenths != 0) level *= DeterministicMath.Exp10(gainTenths / 200.0);
        return (int)Math.Floor((Math.Min(1, level) * 63) + 0.5);
    }

    private static int LevelOf(OplNote n) => LevelOf(n.Velocity, n.Gain);

    // the pan of a note as the chip takes it: 0 left, 128 the middle, 256 right
    private static int PanOf(int pan) => 128 + (Math.Clamp(pan, -100, 100) * 128 / 100);

    private double HertzOf(OplNote n, long t)
    {
        double cents = Math.Clamp(n.Fine, -100, 100);
        if (n.Path is not null) cents += NoteGlide.Cents(n.Pitch, (int)t, n.Path);
        if (n.Curve is not null) cents += NoteCurve.At(n.Curve, (t - n.Start) * microPerFrame);
        return HertzOf(n.Pitch, cents);
    }

    private double HertzOf(int key, double cents) =>
        440 * DeterministicMath.Exp2(((key - 69) + ((cents + (tuning?.Cents(key) ?? 0)) / 100)) / 12);

    /// <inheritdoc/>
    public bool Live(int note, int velocity)
    {
        lock (live)
        {
            if (liveCount == live.Length) return false;
            live[liveCount++] = (note, velocity);
            return true;
        }
    }

    /// <inheritdoc/>
    public long[] Save()
    {
        long[] s = new long[Head + (voices.Length * Each) + (chips.Length * Opl3Chip.StateWords)];
        s[0] = Position;
        s[1] = next;
        s[2] = orders;
        s[3] = BitConverter.DoubleToInt64Bits(lastLeft);
        s[4] = BitConverter.DoubleToInt64Bits(lastRight);
        s[5] = BitConverter.DoubleToInt64Bits(jumpLeft);
        s[6] = BitConverter.DoubleToInt64Bits(jumpRight);
        s[7] = waiting;
        s[8] = measure ? 1 : 0;
        s[9] = faded;
        s[10] = voices.Length;
        s[11] = chips.Length;
        s[12] = Opl3Chip.StateWords;
        int at = Head;
        for (int v = 0; v < voices.Length; v++)
        {
            s[at++] = note[v];
            s[at++] = pitch[v];
            s[at++] = down[v] ? 1 : 0;
            s[at++] = since[v];
            s[at++] = released[v];
            s[at++] = volume[v];
            s[at++] = pan[v];
            s[at++] = BitConverter.DoubleToInt64Bits(hertz[v]);
            s[at++] = order[v];
        }

        foreach (Opl3Chip chip in chips)
        {
            chip.Save(s.AsSpan(at, Opl3Chip.StateWords));
            at += Opl3Chip.StateWords;
        }

        return s;
    }

    /// <inheritdoc/>
    public void Load(long[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        int words = Head + (voices.Length * Each) + (chips.Length * Opl3Chip.StateWords);
        if (values.Length != words || values[10] != voices.Length || values[11] != chips.Length || values[12] != Opl3Chip.StateWords)
        {
            throw new ArgumentException("this is not a state of this sound", nameof(values));
        }

        Seek(values[0]);
        next = (int)values[1];
        orders = values[2];
        lastLeft = BitConverter.Int64BitsToDouble(values[3]);
        lastRight = BitConverter.Int64BitsToDouble(values[4]);
        jumpLeft = BitConverter.Int64BitsToDouble(values[5]);
        jumpRight = BitConverter.Int64BitsToDouble(values[6]);
        waiting = (int)values[7];
        measure = values[8] != 0;
        faded = (int)values[9];
        int at = Head;
        for (int v = 0; v < voices.Length; v++)
        {
            note[v] = (int)values[at++];
            pitch[v] = (int)values[at++];
            down[v] = values[at++] != 0;
            since[v] = values[at++];
            released[v] = values[at++];
            volume[v] = (int)values[at++];
            pan[v] = (int)values[at++];
            hertz[v] = BitConverter.Int64BitsToDouble(values[at++]);
            order[v] = values[at++];
            if (note[v] == Nobody) continue;

            // what the voice itself remembers comes back by the same calls; the registers follow below
            voices[v].SetVolume(volume[v]);
            voices[v].SetPan(pan[v]);
            voices[v].NoteOn(hertz[v]);
            if (!down[v]) voices[v].NoteOff();
        }

        foreach (Opl3Chip chip in chips)
        {
            if (!chip.Restore(values.AsSpan(at, Opl3Chip.StateWords))) throw new ArgumentException("this is not a state of the chip", nameof(values));
            at += Opl3Chip.StateWords;
        }
    }
}
