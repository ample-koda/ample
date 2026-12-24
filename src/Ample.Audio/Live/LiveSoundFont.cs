using System.Globalization;
using Ample.Audio.Engine;
using Ample.Audio.Instruments;
using Ample.Core.Abstractions;
using Ample.Language;
using static Ample.Audio.Engine.SampledInstruments;

namespace Ample.Audio.Live;

/// <summary>Which sound of a SoundFont is played live.</summary>
/// <param name="File">The file as a <c>gm</c> block names it (a project path or <c>pack:musescore-general</c>).</param>
/// <param name="Bank">The bank.</param>
/// <param name="Program">The program, 0 to 127.</param>
/// <param name="Drum">Whether it is the drum channel: a kit.</param>
/// <param name="Gain">The gain as the block has it, or an empty text for 0 dB.</param>
/// <param name="Raw">Whether the block plays its zones at the level of the font (<c>level raw</c>).</param>
/// <param name="Level">The factor the take of the block has (<see cref="Ample.Audio.Streaming.StreamingInstruments.LevelOf"/>); 0 when it is not known: a reference note sets it.</param>
/// <param name="Mono">Whether the take of the block has one channel.</param>
/// <param name="Even">Whether its level is set by how loud it is (<see cref="SoundLevel"/>) and not by the peak of a reference note.</param>
public sealed record LiveSoundFontChoice(
    string File, int Bank, int Program, bool Drum, string Gain = "", bool Raw = false, double Level = 0, bool Mono = false, bool Even = false);

/// <summary>A sound that also gives what it sends to a reverb and a chorus (the send outputs of a <c>gm</c> block).</summary>
public interface ILiveSends
{
    /// <summary>Gets or sets a value indicating whether the sends are worked out; set before it plays.</summary>
    bool WithSends { get; set; }

    /// <summary>Gets the reverb send of the last render, left and right.</summary>
    ReadOnlySpan<float> Send { get; }

    /// <summary>Gets the chorus send of the last render, left and right.</summary>
    ReadOnlySpan<float> Chorus { get; }
}

/// <summary>
/// A SoundFont played live (plan M25, LK1 and LK3): the voices of the <c>gm</c> block (<see cref="Sf2Voice"/>), made once and armed for each note, with a real release,
/// the sustain pedal per channel, the modulation wheel on the vibrato of the font, and the exclusive classes of a kit (a closed hat cuts the open one). At least 32
/// held notes; when the room is full, a note that was let go makes room first, then the oldest one that is held.
/// </summary>
public sealed class LiveSoundFont : LiveEngine, ILiveSends
{
    /// <summary>The voices that sound at once; a note of a big font has one to four.</summary>
    public const int MostVoices = 192;

    private const int Places = MostVoices + 64;   // room for the voices that fade when their place is needed
    private const long MostSmoothed = 48L * 1024 * 1024;   // frames of anti-aliased copies (192 MB): past it a high key reads its sample as it is
    private const int MostSends = 16384;   // the frames of one render whose sends are kept
    /// <summary>The loudness an even sound gets, in LUFS (<see cref="SoundLevel"/>).</summary>
    public const double EvenLufs = -20;

    private const double MostEvenPeak = 0.5;   // an even sound: one note at velocity 90 peaks at -6 dB at most, so a chord fits
    private const double Loudness = 0.25;   // the peak of a reference note at velocity 100: -12 dB, so a chord fits

    private volatile Sf2Plan plan;   // only its gain changes (Follow)
    private LiveSoundFontChoice playing;
    private string usualGain = string.Empty;   // that of the template, for a block without one
    private readonly Sf2PlayableRegion[] zones;
    private readonly Place[] places = new Place[Places];
    private readonly Sf2LiveChannel[] channelState = new Sf2LiveChannel[17];
    private readonly double[] left = new double[Piece];
    private readonly double[] right = new double[Piece];
    private readonly double[] sendLeft = new double[Piece], sendRight = new double[Piece], chorusLeft = new double[Piece], chorusRight = new double[Piece];
    private float[] send = [], chorus = [];
    private int sent;
    private bool withSends;
    private readonly bool drum;
    private double level;   // audio thread
    private double wanted;   // what the level goes to
    private bool silent = true;   // audio thread: nothing sounded in the piece before
    private double reference;   // the level a reference note gives, or 0 when it was not asked
    private long struck;

    private LiveSoundFont(Sf2Plan plan, LiveSoundFontChoice choice, int rate, long ticksPerSecond)
        : base(rate, ticksPerSecond)
    {
        this.plan = plan with { GainQ15 = 32768 };   // the reference note is played without the gain of the block
        playing = choice;
        drum = choice.Drum;
        zones = [.. plan.Regions];
        Sf2Voice.Warm(plan, MostSmoothed);
        Sf2NoteScratch room = new(zones.Max(z => z.Generators?.Length ?? 1), zones.Max(z => z.Modulators?.Length ?? 0));
        for (int i = 0; i < places.Length; i++) places[i] = new Place(new Sf2Voice(plan, room));
        for (int c = 0; c < channelState.Length; c++) channelState[c] = new Sf2LiveChannel();
        if (!choice.Raw && choice.Level <= 0) reference = choice.Even && MeasureEven() is { } even ? even : Measure();
        wanted = level = choice.Raw ? 1.0 / 32768 : choice.Level > 0 ? choice.Level / 32768 : reference;
        this.plan = plan;
    }

    /// <summary>
    /// Takes another gain (and the level of the take that goes with it) for the notes from now on: no voice and no sample is made again, and the notes that sound keep theirs. Off the
    /// audio thread.
    /// </summary>
    /// <param name="choice">The sound of the block now.</param>
    /// <returns>False when more than the gain changed: nothing happens, and the sound has to be made.</returns>
    public bool Follow(LiveSoundFontChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        if (choice with { Gain = playing.Gain, Level = playing.Level } != playing) return false;
        if (!choice.Raw && choice.Level <= 0 && reference <= 0) return false;   // the reference note is not known, and playing one would be heard
        Volatile.Write(ref wanted, choice.Raw ? 1.0 / 32768 : choice.Level > 0 ? choice.Level / 32768 : reference);
        plan = plan with { GainQ15 = FixedAudio.GainFromCentiDb(Math.Max(-2400, Decibels.Hundredths(choice.Gain.Length > 0 ? choice.Gain : usualGain, 0))) };
        playing = choice;
        return true;
    }

    /// <inheritdoc/>
    public override bool Mono => !plan.Stereo;

    // a font without a pan is a take of one channel, at full level; here its middle is 3 dB down on both sides
    private bool widened;

    /// <summary>Gets the gain in dB at which a <c>gm</c> block with <c>level raw</c> sounds as loud as this.</summary>
    public double RawGain => SoundLevel.ToDb(Math.Max(1e-6, Volatile.Read(ref wanted) * 32768)) - (widened ? SoundLevel.ToDb(Math.Sqrt(2)) : 0);

    /// <summary>
    /// Takes the level the take of the block has now: with <c>level auto</c> it belongs to all its notes together, so a note that comes in changes the others too.
    /// What sounds goes there within a piece. Any thread.
    /// </summary>
    /// <param name="takeLevel">The factor (<see cref="Ample.Audio.Streaming.StreamingInstruments.LevelOf"/>).</param>
    public void Follow(double takeLevel)
    {
        if (double.IsFinite(takeLevel) && takeLevel > 0) Volatile.Write(ref wanted, takeLevel / 32768);
    }

    /// <inheritdoc/>
    public bool WithSends
    {
        get => withSends;
        set
        {
            if (value && send.Length == 0)
            {
                send = new float[MostSends * 2];
                chorus = new float[MostSends * 2];
            }

            withSends = value;
        }
    }

    /// <inheritdoc/>
    public ReadOnlySpan<float> Send => send.AsSpan(0, sent * 2);

    /// <inheritdoc/>
    public ReadOnlySpan<float> Chorus => chorus.AsSpan(0, sent * 2);

    /// <summary>Reads a sound and makes its voices; call it off the window's thread (a big font takes up to seconds the first time).</summary>
    /// <param name="choice">The sound.</param>
    /// <param name="gm">The template of the <c>gm</c> block.</param>
    /// <param name="projectRoot">The project (a file of the project, the packs), or an empty text.</param>
    /// <param name="rate">The rate of the output.</param>
    /// <param name="ticksPerSecond">The ticks of a second; 0 for the clock of the machine.</param>
    /// <returns>The sound, or null when the font is missing or cannot be read.</returns>
    public static LiveSoundFont? Load(LiveSoundFontChoice choice, TemplateSpec gm, string projectRoot, int rate, long ticksPerSecond = 0)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(gm);
        // an SF3 font is refused without the float engine: a live note is never a take, so it may use it
        return Read(choice, gm, projectRoot, rate, ticksPerSecond, floats: false) ?? Read(choice, gm, projectRoot, rate, ticksPerSecond, floats: true);
    }

    /// <inheritdoc/>
    protected override void Start(int channel, int pitch, int velocity)
    {
        int needed = 0;
        for (int z = 0; z < zones.Length; z++)
        {
            if (Reaches(zones[z], pitch, velocity)) needed++;
        }

        if (needed == 0) return;
        long note = ++struck;
        foreach (Place p in places)
        {
            if (p.Held && p.Channel == channel && p.Pitch == pitch) Release(p);   // the same key again: the note before it rings out
        }

        while (Voices() + needed > MostVoices && MakeRoom())
        {
        }

        for (int z = 0; z < zones.Length; z++)
        {
            Sf2PlayableRegion zone = zones[z];
            if (!Reaches(zone, pitch, velocity)) continue;
            CutClass(channel, ClassOf(zone), note);
            Place place = Free();
            if (!place.Voice.Arm(plan, zone, pitch, velocity, channelState[channel])) continue;
            (place.Gain, place.Dark) = (1, 0);
            (place.Channel, place.Pitch, place.Note, place.Held, place.Waiting, place.Fading, place.On) = (channel, pitch, note, true, false, false, true);
        }
    }

    /// <inheritdoc/>
    protected override void LetGo(int channel, int pitch)
    {
        bool pedal = !drum && channelState[channel].Cc[64] >= 64;
        foreach (Place p in places)
        {
            if (!p.Held || p.Channel != channel || p.Pitch != pitch) continue;
            if (pedal) p.Waiting = true;   // it sounds on until the pedal goes up
            else Release(p);
        }
    }

    /// <inheritdoc/>
    protected override void Moved(int channel, int controller, int value)
    {
        Sf2LiveChannel state = channelState[channel];
        if (controller is 120 or 123)
        {
            foreach (Place p in places)
            {
                if (p.Held && p.Channel == channel) Release(p);
            }

            return;
        }

        if (controller == 121)
        {
            int volume = state.Cc[7], pan = state.Cc[10];
            state.Clear();
            state.Move(7, volume);
            state.Move(10, pan);
        }
        else
        {
            state.Move(controller, value);
        }

        bool up = controller == 121 || (controller == 64 && value < 64);
        foreach (Place p in places)
        {
            if (!p.On || p.Channel != channel) continue;
            if (up && p.Waiting) Release(p);
            p.Voice.Move(controller, value);
        }
    }

    /// <inheritdoc/>
    protected override void PressedSound(int channel, int pitch, int value)
    {
        if (pitch < 0) channelState[channel].Pressure = value;
        foreach (Place p in places)
        {
            if (p.On && p.Channel == channel && (pitch < 0 || p.Pitch == pitch)) p.Voice.Press(value, own: pitch >= 0);
        }
    }

    /// <inheritdoc/>
    protected override void Rest()
    {
        foreach (Sf2LiveChannel c in channelState) c.Clear();
        foreach (Place p in places)
        {
            if (!p.On) continue;
            p.Voice.Move(1, 0);
            Release(p);
        }
    }

    /// <inheritdoc/>
    protected override void Mix(Span<float> interleaved, int frames, int channels)
    {
        Span<double> l = left.AsSpan(0, frames), r = right.AsSpan(0, frames);
        l.Clear();
        r.Clear();
        if (WithSends)
        {
            Array.Clear(sendLeft);
            Array.Clear(sendRight);
            Array.Clear(chorusLeft);
            Array.Clear(chorusRight);
        }

        if (silent) level = Volatile.Read(ref wanted);   // nothing sounded: a note starts at its level
        double from = level, slope = (Volatile.Read(ref wanted) - from) / frames;
        level = Volatile.Read(ref wanted);
        LivePressure mode = Pressure;
        bool any = false;
        foreach (Place p in places)
        {
            if (!p.On) continue;
            any = true;
            Add(p, l, r, mode);
        }

        if (WithSends && send.Length >= (sent + frames) * 2)
        {
            for (int i = 0; i < frames; i++)
            {
                int at = (sent + i) * 2;
                double g = from + (slope * (i + 1));
                send[at] = (float)(sendLeft[i] * g);
                send[at + 1] = (float)((Mono ? sendLeft[i] : sendRight[i]) * g);
                chorus[at] = (float)(chorusLeft[i] * g);
                chorus[at + 1] = (float)((Mono ? chorusLeft[i] : chorusRight[i]) * g);
            }

            sent += frames;
        }

        silent = !any;
        if (!any) return;
        for (int i = 0; i < frames; i++)
        {
            double g = from + (slope * (i + 1)), one = l[i] * g;
            Add(interleaved, i * channels, channels, one, Mono ? one : r[i] * g);
        }
    }

    /// <inheritdoc/>
    protected override void Opening(int frames) => sent = 0;

    /// <inheritdoc/>
    protected override int Count()
    {
        int notes = 0;
        long last = 0;
        foreach (Place p in places)
        {
            if (!p.On || p.Fading || p.Note == last) continue;
            // the voices of one note lie in any place: a note counts at the first of them
            bool first = true;
            foreach (Place q in places)
            {
                if (ReferenceEquals(p, q)) break;
                if (q.On && !q.Fading && q.Note == p.Note)
                {
                    first = false;
                    break;
                }
            }

            last = p.Note;
            if (first) notes++;
        }

        return notes;
    }

    private static LiveSoundFont? Read(LiveSoundFontChoice choice, TemplateSpec gm, string projectRoot, int rate, long ticksPerSecond, bool floats)
    {
        static string N(int value) => value.ToString(CultureInfo.InvariantCulture);
        BlockNode block = new() { Type = "gm", Name = "live" };
        List<(string Name, string Value)> values =
        [
            ("file", choice.File), ("bank", N(choice.Bank)), ("program", N(choice.Program)), ("channel", choice.Drum ? "9" : "0"), ("limiter", "off"), ("level", "raw"),
        ];
        if (choice.Gain.Length > 0) values.Add(("gain", choice.Gain));
        if (floats) values.Add(("engine", "float"));
        foreach ((string name, string value) in values) block.Parameters.Add(new Parameter(name, value, 0));
        RenderRequest request = new(block, gm, rate, rate * 2, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]>(), 0, projectRoot);
        try
        {
            Sf2Plan plan = Gm.PlanOf(request, CancellationToken.None);
            return plan.Regions.Count == 0 ? null : new LiveSoundFont(plan with { Stereo = !choice.Mono }, choice, rate, ticksPerSecond)
            {
                widened = !plan.Stereo && !choice.Mono,
                usualGain = gm.Parameters.GetValueOrDefault("gain") ?? string.Empty,
            };
        }
        catch (Exception ex) when (ex is AmpleException or Sf2FormatException or IOException or UnauthorizedAccessException or OverflowException or ArgumentException)
        {
            return null;
        }
    }

    // the level: the loudest sample of a reference note at velocity 100, at the gain of the block, lies at -12 dB (a take has its own level auto)
    private double Measure()
    {
        int pitch = ReferencePitch();
        long peak = 0;
        Start(1, pitch, 100);
        Sf2Frame f = default;
        foreach (Place p in places)
        {
            if (!p.On) continue;
            p.Heard = p.Voice.Next(ref f, lean: true);
        }

        for (int i = 0; i < Rate / 2; i++)
        {
            long l = 0, r = 0;
            foreach (Place p in places)
            {
                if (!p.On || !p.Heard) continue;
                p.Heard = p.Voice.Next(ref f, lean: true);
                if (!p.Heard || !f.Heard) continue;
                l += f.Left;
                r += f.Right;
            }

            peak = Math.Max(peak, Math.Max(Math.Abs(l), Math.Abs(r)));
        }

        foreach (Place p in places)
        {
            p.Voice.Drop();
            p.On = p.Held = p.Waiting = p.Fading = false;
        }

        if (peak == 0 || plan.GainQ15 <= 0) return 1.0 / 32768;
        double unity = peak * 32768.0 / plan.GainQ15;
        return Math.Min(Loudness / unity, 16.0 / 32768);   // a font that is nearly silent is raised by 24 dB at most
    }

    // the level that brings the notes of SoundLevel to EvenLufs; null when all of them are silent
    private double? MeasureEven()
    {
        List<double?> loud = [];
        double peak = 0;
        double[] l = new double[Rate], r = new double[Rate];
        foreach (int pitch in drum ? SoundLevel.Hits : SoundLevel.Notes)
        {
            Array.Clear(l);
            Array.Clear(r);
            Start(1, pitch, SoundLevel.Velocity);
            Sf2Frame f = default;
            for (int i = 0; i < Rate; i++)
            {
                foreach (Place p in places)
                {
                    if (!p.On || (i > 0 && !p.Heard)) continue;
                    p.Heard = p.Voice.Next(ref f, lean: true);
                    if (!p.Heard || !f.Heard) continue;
                    l[i] += f.Left / 32768.0;
                    r[i] += (plan.Stereo ? f.Right : f.Left) / 32768.0;
                }

                peak = Math.Max(peak, Math.Max(Math.Abs(l[i]), Math.Abs(r[i])));
            }

            loud.Add(SoundLevel.Momentary(l, r, Rate));
            foreach (Place p in places)
            {
                p.Voice.Drop();
                p.On = p.Held = p.Waiting = p.Fading = false;
            }
        }

        if (SoundLevel.Of(loud) is not { } now) return null;
        return Math.Min(SoundLevel.FromDb(EvenLufs - now), MostEvenPeak / peak) / 32768;
    }

    private int ReferencePitch()
    {
        ReadOnlySpan<int> wanted = drum ? [38, 36, 40, 60] : [60, 48, 72, 36, 84];
        foreach (int pitch in wanted)
        {
            if (zones.Any(z => Reaches(z, pitch, 100))) return pitch;
        }

        return Math.Clamp(zones[0].KeyLo, 0, 127);
    }

    private static bool Reaches(Sf2PlayableRegion z, int pitch, int velocity) =>
        pitch >= z.KeyLo && pitch <= z.KeyHi && velocity >= z.VelocityLo && velocity <= z.VelocityHi;

    private static int ClassOf(Sf2PlayableRegion zone) => zone.Generators is { } g ? g[57] : 0;

    private static void Release(Place p)
    {
        p.Held = false;
        p.Waiting = false;
        p.Voice.LetGo();
    }

    // an exclusive class (generator 57): a new note cuts the notes of its class on its channel, as in a take
    private void CutClass(int channel, int exclusive, long note)
    {
        if (exclusive == 0) return;
        foreach (Place p in places)
        {
            if (p.On && !p.Fading && p.Channel == channel && p.Note != note && ClassOf(p.Voice.Region) == exclusive) Fade(p);
        }
    }

    private static void Fade(Place p)
    {
        p.Held = false;
        p.Waiting = false;
        p.Fading = true;
        p.Voice.Cut();
    }

    private int Voices()
    {
        int n = 0;
        foreach (Place p in places)
        {
            if (p.On && !p.Fading) n++;
        }

        return n;
    }

    // the oldest note that was let go fades, else the oldest that is held; false when there is none
    private bool MakeRoom()
    {
        long released = long.MaxValue, held = long.MaxValue;
        foreach (Place p in places)
        {
            if (!p.On || p.Fading) continue;
            if (p.Held && !p.Waiting) held = Math.Min(held, p.Note);
            else released = Math.Min(released, p.Note);
        }

        long gone = released != long.MaxValue ? released : held;
        if (gone == long.MaxValue) return false;
        foreach (Place p in places)
        {
            if (p.On && !p.Fading && p.Note == gone) Fade(p);
        }

        return true;
    }

    // a place that is free, else the one that has faded longest
    private Place Free()
    {
        Place? oldest = null;
        foreach (Place p in places)
        {
            if (!p.On) return p;
            if (oldest is null || (p.Fading && !oldest.Fading) || (p.Fading == oldest.Fading && p.Note < oldest.Note)) oldest = p;
        }

        return oldest!;
    }

    private void Add(Place p, Span<double> l, Span<double> r, LivePressure mode)
    {
        double ratio = RatioOf(p.Channel), gain = 1;
        if (mode is LivePressure.Volume or LivePressure.Filter or LivePressure.Pitch)
        {
            int pressed = p.Held ? PressureOf(p.Channel, p.Pitch) : 0;
            if (mode == LivePressure.Volume) gain = LiveExpression.PressureGain(pressed);
            else if (mode == LivePressure.Pitch && pressed > 0) ratio *= LiveExpression.Ratio(LiveExpression.PressureBend(pressed));
            else if (mode == LivePressure.Filter && pressed != p.Dark) p.Voice.Darken(LiveExpression.PressureBrightness(pressed));
            p.Dark = pressed;
        }

        // the pressure moves in steps of a piece: the gain goes to its new value over the piece
        double from = p.Gain, slope = (gain - from) / l.Length;
        p.Gain = gain;
        p.Voice.Speed(ratio);
        Sf2Frame f = default;
        for (int i = 0; i < l.Length; i++)
        {
            if (!p.Voice.Next(ref f, lean: !WithSends))
            {
                p.On = p.Held = p.Waiting = p.Fading = false;
                return;
            }

            if (!f.Heard) continue;
            double g = from + (slope * (i + 1));
            l[i] += f.Left * g;
            r[i] += f.Right * g;
            if (!WithSends) continue;
            sendLeft[i] += f.SendLeft * g;
            sendRight[i] += f.SendRight * g;
            chorusLeft[i] += f.ChorusLeft * g;
            chorusRight[i] += f.ChorusRight * g;
        }
    }

    /// <summary>One voice and what it plays.</summary>
    private sealed class Place(Sf2Voice voice)
    {
        public Sf2Voice Voice { get; } = voice;

        public bool On { get; set; }   // it sounds

        public bool Held { get; set; }   // its key is down, or the pedal holds it

        public bool Waiting { get; set; }   // its key is up, the pedal holds it

        public bool Fading { get; set; }   // it was cut

        public bool Heard { get; set; }

        public int Channel { get; set; }

        public int Pitch { get; set; }

        public long Note { get; set; }

        public double Gain { get; set; } = 1;

        public int Dark { get; set; }
    }
}
