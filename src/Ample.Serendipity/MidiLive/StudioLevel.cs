using System.Globalization;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// A volume of the Studio that is in no song and in no build: <see cref="Keys"/> (what the keys and the pads play, and Play take) and <see cref="Studio"/> (the
/// listening volume). The sliders, MIDI Learn and the Launchkey all read and set it here. Set it on the window's thread; the audio thread reads <see cref="Factor"/>.
/// </summary>
public sealed class StudioLevel
{
    private readonly bool decibels;   // the scale of its value: dB, or a part of full volume
    private readonly double step;
    private double now;
    private float factor = 1;

    private StudioLevel(string key, string name, double lowest, double highest, double start, double step, bool decibels)
    {
        (Key, Name, Lowest, Highest, Start, this.step, this.decibels) = (key, name, lowest, highest, start, step, decibels);
        (now, factor) = (start, FactorOf(start));
    }

    /// <summary>Raised after a change, on the thread that set it.</summary>
    public event Action? Changed;

    /// <summary>Gets the volume of the keys, the pads and Play take, in dB: -36 to 12.</summary>
    public static StudioLevel Keys { get; } = new("keysVolume", "Keys volume", -36, 12, 0, 0.5, decibels: true);

    /// <summary>Gets the listening volume of the Studio, 0 to 2 (1 is the level of the song) as the slider of the toolbar has it.</summary>
    public static StudioLevel Studio { get; } = new("studioVolume", "Studio volume", 0, Playback.ListeningVolume.Most, 1, 0.02, decibels: false);

    /// <summary>Gets both.</summary>
    public static IReadOnlyList<StudioLevel> All { get; } = [Keys, Studio];

    /// <summary>Gets the word a mapping has for it.</summary>
    public string Key { get; }

    /// <summary>Gets its name.</summary>
    public string Name { get; }

    /// <summary>Gets the lowest value.</summary>
    public double Lowest { get; }

    /// <summary>Gets the highest value.</summary>
    public double Highest { get; }

    /// <summary>Gets the default.</summary>
    public double Start { get; }

    /// <summary>Gets the value: dB for the keys, 0 to 2 for the Studio.</summary>
    public double Value => Volatile.Read(ref now);

    /// <summary>Gets where the value stands in its range, 0 to 1: a slider, a knob, the bar of a display.</summary>
    public double Place => (Value - Lowest) / (Highest - Lowest);

    /// <summary>Gets what a sample is multiplied by.</summary>
    public float Factor => Volatile.Read(ref factor);

    /// <summary>Gets the value with its unit: "-6.5 dB", "+3 dB"; "Off" for no sound.</summary>
    public string Text
    {
        get
        {
            double db = decibels ? Value : 20 * Math.Log10(Value);
            return double.IsNegativeInfinity(db) ? "Off" : string.Create(CultureInfo.InvariantCulture, $"{Math.Round(db, 1) + 0.0:+0.#;-0.#;0} dB");
        }
    }

    /// <summary>A keys volume of its own (a test changes it while others listen to theirs).</summary>
    /// <returns>The volume, at 0 dB.</returns>
    internal static StudioLevel OwnKeys() => new(Keys.Key, Keys.Name, Keys.Lowest, Keys.Highest, Keys.Start, Keys.step, decibels: true);

    /// <summary>The volume a mapping names, or null.</summary>
    /// <param name="key">The word.</param>
    /// <returns>The volume.</returns>
    public static StudioLevel? Find(string? key) => All.FirstOrDefault(l => l.Key == key);

    /// <summary>Sets the value; one out of the range goes to its end, one that is no number is refused.</summary>
    /// <param name="value">dB for the keys, 0 to 2 for the Studio.</param>
    public void Set(double value)
    {
        if (!double.IsFinite(value)) return;
        double to = Math.Clamp(value, Lowest, Highest);
        if (to == Value) return;
        Volatile.Write(ref now, to);
        Volatile.Write(ref factor, FactorOf(to));
        Changed?.Invoke();
    }

    /// <summary>Sets it by its place.</summary>
    /// <param name="place">0 to 1.</param>
    public void SetPlace(double place) => Set(Lowest + (place * (Highest - Lowest)));

    /// <summary>Turns it by the steps of an encoder without a position: half a dB for the keys, 2 % for the Studio.</summary>
    /// <param name="steps">The steps; clockwise is positive.</param>
    public void Turn(int steps) => Set(Math.Round((Value / step) + steps) * step);

    private float FactorOf(double value) => (float)(decibels ? Math.Pow(10, value / 20) : value);
}

/// <summary>
/// The keys volume on one voice: it glides in 10 ms, so a turn is no click, and above 0 dB a soft ceiling (<see cref="Playback.AudioMix.Safety"/>) comes in, so
/// +12 dB does not clip hard. At 0 dB the samples stay as they are. Audio thread: nothing is allocated.
/// </summary>
internal sealed class KeysGain
{
    private const double GlideSeconds = 0.01;
    private const float CeilingIn = 0.12f;   // the ceiling is whole 1 dB above 0 dB, so it comes in without a step
    private readonly StudioLevel level;
    private readonly float pull;
    private float now;

    /// <summary>Initializes a new instance of the <see cref="KeysGain"/> class.</summary>
    /// <param name="rate">The rate of the output.</param>
    /// <param name="level">The volume; null for that of the keys.</param>
    public KeysGain(int rate, StudioLevel? level = null)
    {
        this.level = level ?? StudioLevel.Keys;
        pull = (float)(1 - Math.Exp(-1 / (GlideSeconds * rate)));
        now = this.level.Factor;
    }

    /// <summary>Takes the volume of now at once: nothing sounds.</summary>
    public void Rest() => now = level.Factor;

    /// <summary>Plays samples at the volume.</summary>
    /// <param name="samples">The samples, interleaved.</param>
    /// <param name="channels">The channels.</param>
    public void Apply(Span<float> samples, int channels)
    {
        float to = level.Factor;
        if (now == to && to == 1) return;
        for (int i = 0; i + channels <= samples.Length; i += channels)
        {
            float ceiling = Glide(to);
            for (int c = 0; c < channels; c++) samples[i + c] = Of(samples[i + c], ceiling);
        }
    }

    /// <summary>Plays samples at the volume, each side apart.</summary>
    /// <param name="left">The left samples.</param>
    /// <param name="right">The right samples, as many.</param>
    public void Apply(Span<float> left, Span<float> right)
    {
        float to = level.Factor;
        if (now == to && to == 1) return;
        for (int i = 0; i < left.Length; i++)
        {
            float ceiling = Glide(to);
            (left[i], right[i]) = (Of(left[i], ceiling), Of(right[i], ceiling));
        }
    }

    // one frame on; gives how much of the ceiling is in
    private float Glide(float to)
    {
        now = Math.Abs(to - now) < 1e-5f ? to : now + ((to - now) * pull);
        return Math.Clamp((now - 1) / CeilingIn, 0, 1);
    }

    private float Of(float sample, float ceiling)
    {
        float v = sample * now;
        return ceiling > 0 ? v + ((Playback.AudioMix.Safety(v) - v) * ceiling) : v;
    }
}
