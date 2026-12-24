// After OpenMPT soundlib/plugins (BSD-3-Clause, see LICENSES/OpenMPT.txt).
using Ample.Speech;

namespace Ample.Tracker.Playing;

/// <summary>Which effect a slot plays itself.</summary>
internal enum BuiltInKind
{
    /// <summary>None: the slot wants a plugin of the machine.</summary>
    None,
    Chorus,
    Compressor,
    Distortion,
    Echo,
    Flanger,
    Gargle,
    Reverb,
    Equalizer,
    WavesReverb,
    DigiBoosterEcho,
    SymModEcho,
    Lfo,

    /// <summary>MIDI in and out: notes that make no sound here.</summary>
    Midi,
}

/// <summary>One built-in effect. All that it remembers is in four lists, so that every effect is saved in the same way.</summary>
internal sealed partial class BuiltIn
{
    internal readonly BuiltInKind Kind;

    /// <summary>The parameters, 0 to 1.</summary>
    internal readonly double[] Knobs;

    /// <summary>The delay lines.</summary>
    internal readonly float[] Line;

    /// <summary>Places and counters.</summary>
    internal readonly int[] Marks;

    /// <summary>What filters remember.</summary>
    internal readonly double[] Memory;

    // worked out from the parameters
    private readonly double[] k = new double[48];
    private readonly int[] n = new int[48];
    private readonly double[] start;
    private readonly int rate;
    private readonly int salt;
    private readonly bool old;

    internal BuiltIn(BuiltInKind kind, TrackerPlugin plugin, int rate, int salt)
    {
        Kind = kind;
        this.rate = rate;
        this.salt = salt;
        old = kind == BuiltInKind.Flanger && plugin.Library == TrackerPlugin.OldFlanger;
        start = Defaults(kind);
        ReadData(plugin.Data.ToArray());
        Knobs = new double[start.Length];
        Line = new float[LineLength()];
        Marks = new int[MarkCount()];
        Memory = new double[MemoryCount()];
        Reset();
    }

    /// <summary>The effect that a slot names.</summary>
    internal static BuiltInKind KindOf(TrackerPlugin plugin)
    {
        if (plugin.Magic == TrackerPlugin.Dmo)
        {
            return plugin.Id switch
            {
                0xEFE6629C => BuiltInKind.Chorus,
                0xEF011F79 => BuiltInKind.Compressor,
                0xEF114C90 => BuiltInKind.Distortion,
                0xEF3E932C => BuiltInKind.Echo,
                0xEFCA3D92 => BuiltInKind.Flanger,
                0xDAFD8210 => BuiltInKind.Gargle,
                0xEF985E71 => BuiltInKind.Reverb,
                0x120CED89 => BuiltInKind.Equalizer,
                0x87FC0268 => BuiltInKind.WavesReverb,
                _ => BuiltInKind.None,
            };
        }

        // the numbers of "DBM0", "SymM", "OMPT", "Echo", "LFO " and of 'VstP' 'MMID'
        if (plugin.Magic == 0x304D4244 && plugin.Id == 0x6F686345) return BuiltInKind.DigiBoosterEcho;
        if (plugin.Magic == 0x4D6D7953 && plugin.Id == 0x6F686345) return BuiltInKind.SymModEcho;
        if (plugin.Magic == 0x54504D4F && plugin.Id == 0x204F464C) return BuiltInKind.Lfo;
        return plugin.Magic == TrackerPlugin.Vst2 && plugin.Id == 0x4D4D4944 ? BuiltInKind.Midi : BuiltInKind.None;
    }

    private static double[] Defaults(BuiltInKind kind)
    {
        switch (kind)
        {
            case BuiltInKind.Chorus:
                return [0.5, 0.1, 0.11, 1, 0.75, 124.0 / 198, 0.8];
            case BuiltInKind.Compressor:
                return [0.5, 0.02, 150.0 / 2950, 2.0 / 3, 0.02, 1];
            case BuiltInKind.Distortion:
                return [0.7, 0.15, 1, 0.291, 0.291];
            case BuiltInKind.Echo:
                return [0.5, 0.5, 499.0 / 1999, 499.0 / 1999, 0];
            case BuiltInKind.Flanger:
                return [0.5, 1, 0.025, 1, 0.5, 49.0 / 198, 0.5];
            case BuiltInKind.Gargle:
                return [0.02, 0];
            case BuiltInKind.Reverb:
                return [0.9, 0.99, 0, 0.07, 0.3842105, 0.672545433, 0.233333333, 0.85, 0.11, 1, 1, 4980.0 / 19980, 2.0 / 3];
            case BuiltInKind.Equalizer:
                return [7920.0 / 15920, 0.314286, 0.5];
            case BuiltInKind.WavesReverb:
                return [1, 1, 1.0 / 3, 0];
            case BuiltInKind.DigiBoosterEcho:
                return [80.0 / 255, 150.0 / 255, 80.0 / 255, 1];
            case BuiltInKind.SymModEcho:
                return [0, 4.0 / 127, 1.0 / 127];
            case BuiltInKind.Lfo:
                return [0.5, 0.5, 0.290241, 0, 0, 0, 0, 0, 0];
            default:
                return [];
        }
    }

    /// <summary>The parameters from the data of the slot: floats after a zero, or a piece of the effect itself.</summary>
    private void ReadData(byte[] data)
    {
        if (data.Length < 4) return;
        int tag = DataWords.Int(data, 0);
        if (tag == 0)
        {
            for (int i = 0; i < start.Length && i * 4 + 8 <= data.Length; i++) start[i] = Tidy(FloatAt(data, i * 4 + 4), start[i]);
            return;
        }

        // the piece itself, without a word before it: "Echo" or "LFO " (RestoreAllParameters in DigiBoosterEcho.cpp and SymMODEcho.cpp, LFOPlugin::SetChunk
        // of OpenMPT). An echo is read only when it is whole.
        if (tag == 0x6F686345)
        {
            if (Kind is not (BuiltInKind.DigiBoosterEcho or BuiltInKind.SymModEcho) || data.Length != start.Length + 4) return;
            double most = Kind == BuiltInKind.DigiBoosterEcho ? 255 : 127;
            for (int i = 0; i < start.Length; i++) start[i] = Math.Min(1, data[i + 4] / most);
        }
        else if (tag == 0x204F464C && Kind == BuiltInKind.Lfo && data.Length >= 33 && DataWords.Int(data, 4) == 0) ReadLfo(data);
    }

    private static double FloatAt(byte[] data, int at) => DataWords.Float(data, at);

    private static double Tidy(double value, double otherwise) => value >= 0 && value <= 1 ? value : value > 1 && value < 1e30 ? 1 : value < 0 ? 0 : otherwise;

    /// <summary>As at the start of the song.</summary>
    internal void Reset()
    {
        for (int i = 0; i < Knobs.Length; i++) Knobs[i] = start[i];
        Array.Clear(Line);
        Array.Clear(Marks);
        Array.Clear(Memory);
        Tune();
        if (Kind is BuiltInKind.Chorus or BuiltInKind.Flanger) StartChorus();
        else if (Kind == BuiltInKind.Lfo) StartLfo();
    }

    internal double Get(int parameter) => parameter >= 0 && parameter < Knobs.Length ? Knobs[parameter] : 0;

    internal void Set(int parameter, double value)
    {
        if (parameter < 0 || parameter >= Knobs.Length) return;
        Knobs[parameter] = Math.Clamp(value, 0.0, 1.0);
        if (Kind == BuiltInKind.Lfo && parameter == 8)
        {
            if (Knobs[8] == 0) Draw();
            Memory[0] = Knobs[8];
        }

        int before = n[39];
        Tune();
        if (Kind != BuiltInKind.Reverb || n[39] == before) return;

        // at another rate the reverb starts again
        Array.Clear(Line);
        Array.Clear(Marks);
        Array.Clear(Memory);
    }

    /// <summary>Whether the parameters of a saved state are parameters.</summary>
    internal bool HasGoodKnobs()
    {
        for (int i = 0; i < Knobs.Length; i++)
        {
            if (Knobs[i] < 0 || Knobs[i] > 1) return false;
        }

        return true;
    }

    /// <summary>Whether the places of a saved state lie in the delay lines.</summary>
    internal bool HasGoodMarks()
    {
        int half = Line.Length / 2;
        switch (Kind)
        {
            case BuiltInKind.Chorus:
                return IsPlace(Marks[0], Line.Length) && HasGoodWave(Line.Length);
            case BuiltInKind.Flanger:
                return IsPlace(Marks[0], half) && HasGoodWave(half);
            case BuiltInKind.Compressor:
            case BuiltInKind.Echo:
            case BuiltInKind.DigiBoosterEcho:
                return IsPlace(Marks[0], half);
            case BuiltInKind.SymModEcho:
                return IsPlace(Marks[0], half) && Marks[1] >= 0;
            case BuiltInKind.Gargle:
                return IsPlace(Marks[0], n[0]);
            case BuiltInKind.WavesReverb:
                return IsPlace(Marks[0], 4096) && IsPlace(Marks[1], 1024);
            case BuiltInKind.Reverb:
                for (int i = 0; i < 19; i++)
                {
                    if (!IsPlace(Marks[i], Math.Max(1, n[19 + i]))) return false;
                }

                return true;
            default:
                return true;
        }
    }

    private static bool IsPlace(int mark, int size) => mark >= 0 && mark < size;

    private bool HasGoodWave(int size) =>
        IsPlace(Marks[1] >> 12, size) && IsPlace(Marks[2] >> 12, size) && Math.Abs(Memory[0]) <= 1.1 && Math.Abs(Memory[1]) <= 1.1;

    private int LineLength() => Kind switch
    {
        BuiltInKind.Chorus => rate / 10 + 8,
        BuiltInKind.Flanger => (rate / 10 + 8) * 2,
        BuiltInKind.Compressor => rate / 5 * 2,
        BuiltInKind.Echo => rate * 4,
        BuiltInKind.Reverb => ReverbLength(),
        BuiltInKind.WavesReverb => 4096 * 4 + 1024 * 4,
        BuiltInKind.DigiBoosterEcho => ((rate >> 1) + (rate >> 6)) * 2,
        BuiltInKind.SymModEcho => SymTicks() * 2,
        _ => 0,
    };

    private int MarkCount() => Kind switch
    {
        BuiltInKind.Reverb => 24,
        BuiltInKind.Lfo => 4,
        BuiltInKind.None => 0,
        BuiltInKind.Midi => 0,
        _ => 4,
    };

    private int MemoryCount() => Kind switch
    {
        BuiltInKind.Chorus => 2,
        BuiltInKind.Flanger => 8,
        BuiltInKind.Compressor => 1,
        BuiltInKind.Distortion => 6,
        BuiltInKind.Reverb => 24,
        BuiltInKind.Equalizer => 8,
        BuiltInKind.Lfo => 3,
        _ => 0,
    };

    /// <summary>Works the parameters out; also after a state was put back.</summary>
    internal void Tune()
    {
        switch (Kind)
        {
            case BuiltInKind.Chorus:
            case BuiltInKind.Flanger:
                TuneChorus();
                break;
            case BuiltInKind.Compressor:
                TuneCompressor();
                break;
            case BuiltInKind.Distortion:
                TuneDistortion();
                break;
            case BuiltInKind.Echo:
                TuneEcho();
                break;
            case BuiltInKind.Gargle:
                TuneGargle();
                break;
            case BuiltInKind.Reverb:
                TuneReverb();
                break;
            case BuiltInKind.Equalizer:
                TuneEqualizer();
                break;
            case BuiltInKind.WavesReverb:
                TuneWaves();
                break;
            case BuiltInKind.DigiBoosterEcho:
                TuneDigiBooster();
                break;
            case BuiltInKind.SymModEcho:
                TuneSymMod();
                break;
            case BuiltInKind.Lfo:
                TuneLfo();
                break;
        }
    }

    /// <summary>Makes frames from inL and inR into outL and outR, from a place on.</summary>
    internal void Run(double[] inL, double[] inR, double[] outL, double[] outR, int at, int frames)
    {
        switch (Kind)
        {
            case BuiltInKind.Chorus:
            case BuiltInKind.Flanger:
                RunChorus(inL, inR, outL, outR, at, frames);
                break;
            case BuiltInKind.Compressor:
                RunCompressor(inL, inR, outL, outR, at, frames);
                break;
            case BuiltInKind.Distortion:
                RunDistortion(inL, inR, outL, outR, at, frames);
                break;
            case BuiltInKind.Echo:
                RunEcho(inL, inR, outL, outR, at, frames);
                break;
            case BuiltInKind.Gargle:
                RunGargle(inL, inR, outL, outR, at, frames);
                break;
            case BuiltInKind.Reverb:
                RunReverb(inL, inR, outL, outR, at, frames);
                break;
            case BuiltInKind.Equalizer:
                RunEqualizer(inL, inR, outL, outR, at, frames);
                break;
            case BuiltInKind.WavesReverb:
                RunWaves(inL, inR, outL, outR, at, frames);
                break;
            case BuiltInKind.DigiBoosterEcho:
                RunDigiBooster(inL, inR, outL, outR, at, frames);
                break;
            case BuiltInKind.SymModEcho:
                RunSymMod(inL, inR, outL, outR, at, frames);
                break;
            default:
                for (int i = at; i < at + frames; i++)
                {
                    outL[i] = 0;
                    outR[i] = 0;
                }

                break;
        }
    }

    /// <summary>The sound that is too soft to matter becomes nothing, so that a line falls silent.</summary>
    private static double Still(double value) => Math.Abs(value) < 1e-24 ? 0 : value;

    /// <summary>10 to the power of a number of decibels.</summary>
    private static double Decibels(double value) => DeterministicMath.Exp10(value / 20);

    /// <summary>10 to a power that can lie far below every number: then it is nothing.</summary>
    private static double Faded(double power) => power < -300 ? 0 : DeterministicMath.Exp10(power);

    /// <summary>The logarithm that the compressor and the distortion bend a sound with: a whole number whose high bits are the exponent.</summary>
    private static double LogGain(double value, int steps, int width)
    {
        double size = Math.Floor(Math.Abs(value));
        if (size == 0) return 0;
        int left = steps;
        if (size > 2147483647.0) size = 2147483648.0;
        while (left > 0 && size < 2147483648.0)
        {
            size *= 2;
            left--;
        }

        if (size >= 2147483648.0)
        {
            size -= 2147483648.0;
            left++;
        }

        double result = left * (double)(1L << (31 - width)) + Math.Floor(size / (1 << width));

        // a sound past the range counts as one below it, on both sides
        return value < 0 || value > 2147483648.0 ? -result - 1 : result;
    }
}
