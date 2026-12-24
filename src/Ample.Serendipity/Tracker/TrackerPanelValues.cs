using System.Globalization;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>The values that a side panel shows, as the words that a person would type. The twin of <c>web/lib/tracker-host/panel-values.mjs</c>.</summary>
public static class TrackerPanelValues
{
    private static readonly string[] Pseudo = ["unchanged", "low-pass", "high-pass"];

    /// <summary>The values of a thing.</summary>
    /// <param name="module">The module.</param>
    /// <param name="place">song, channel, pattern, sequence, instrument, sample, plugin or tuning.</param>
    /// <param name="number">Its number; patterns and sequences from 0, the rest from 1.</param>
    /// <returns>The text of every field of the panel; empty when there is no such thing.</returns>
    public static IReadOnlyDictionary<string, string> Of(TrackerModule module, string place, int number)
    {
        ArgumentNullException.ThrowIfNull(module);
        Dictionary<string, string> v = new(StringComparer.Ordinal);
        switch (place)
        {
            case "song": Song(module, v); break;
            case "channel" when At(module.Channels, number - 1) is { } c:
                Put(v, "name", c.Name, "volume", N(c.Volume), "pan", N(c.Pan), "surround", B(c.Surround), "muted", B(c.Muted), "plugin", N(c.Plugin), "color", Color(c.Color));
                break;
            case "pattern" when At(module.Patterns, number) is { } p:
                Put(v, "name", p.Name, "color", Color(p.Color), "rowsPerBeat", N(p.RowsPerBeat), "rowsPerMeasure", N(p.RowsPerMeasure), "swing", string.Join(' ', p.Swing.Select(s => N(s))));
                break;
            case "sequence" when At(module.Sequences, number) is { } q:
                Put(v, "name", q.Name, "tempo", Tempo(q.Tempo), "speed", N(q.Speed), "restart", N(q.Restart));
                break;
            case "instrument" when At(module.Instruments, number - 1) is { } i: Instrument(i, v); break;
            case "sample" when At(module.Samples, number - 1) is { } s: Sample(s, v); break;
            case "plugin" when module.Plugins.FirstOrDefault(p => p.Slot == number) is { } g:
                Put(v, "name", g.Name, "library", g.Library, "mix", N(g.MixMode), "gain", N(g.Gain), "dry", F(g.DryWet), "to", N(g.Output), "program", N(g.Program));
                break;
            case "tuning" when At(module.Tunings, number - 1) is { } t:
                Put(v, "name", t.Name, "firstNote", N(t.FirstNote), "fineSteps", N(t.FineSteps), "ratios", Ratios(t));
                break;
        }

        return v;
    }

    // a tuning is set with the steps above its first note and the ratio of the group behind them, so it is shown that way
    private static string Ratios(TrackerTuning t) =>
        string.Join(' ', (t.GroupRatio > 0 ? t.Ratios.Append(t.GroupRatio) : t.Ratios).Select(r => r.ToString("R", CultureInfo.InvariantCulture)));

    private static void Song(TrackerModule m, Dictionary<string, string> v)
    {
        TrackerProfile p = m.Profile;
        TrackerSequence? first = m.Sequences.Length > 0 ? m.Sequences[0] : null;
        Put(v, "title", m.Title, "artist", m.Artist, "tempo", Tempo(first?.Tempo ?? 1250000), "speed", N(first?.Speed ?? 6), "volume", N(p.GlobalVolume));
        Put(v, "sample-gain", N(p.SamplePreAmp), "synth-gain", N(p.SynthPreAmp), "separation", N(p.PanSeparation), "rows-per-beat", N(p.RowsPerBeat), "rows-per-measure", N(p.RowsPerMeasure));
        Put(v, "tempo-mode", Word("tempo-mode", (int)p.Tempo), "mix-levels", Word("mix-levels", (int)p.Mix), "resampling", Word("resampling", (int)p.Resampling));
        Put(v, "swing", string.Join(',', p.Swing.Select(s => N(s))), "pitch-wheel", N(p.PitchWheelDepth), "linear-slides", B(p.Pitch is PitchLaw.ItLinear or PitchLaw.Ft2Linear));
        Put(v, "pitch-law", Word("pitch-law", (int)p.Pitch), "ramp", Word("ramp", (int)p.Ramp));
        Put(v, "amiga-limits", B(p.AmigaLimits), "fast-volume-slides", B(p.FastVolumeSlides), "old-effects", B(p.OldEffects), "compatible-gxx", B(p.CompatibleGxx));
        Put(v, "extended-filter", B(p.ExtendedFilterRange), "vblank", B(p.VBlank), "instruments", B(p.InstrumentMode), "silent-notes", B(p.PlayZeroVolume), "stereo", B(p.Stereo));

        static string Word(string field, int at) => TrackerCommandTable.Panel("song").Fields.First(f => f.Name == field).Words[at];
    }

    private static void Instrument(TrackerInstrument i, Dictionary<string, string> v)
    {
        Put(v, "name", i.Name, "nna", Word("nna", (int)i.Nna), "dct", Word("dct", (int)i.Dct), "dca", Word("dca", (int)i.Dca), "fadeout", N(i.Fadeout), "volume", N(i.GlobalVolume));
        Put(v, "pan", O(i.Pan), "cutoff", O(i.Cutoff), "resonance", O(i.Resonance), "filter", Pseudo[(int)i.Filter]);
        Put(v, "random-volume", N(i.RandomVolume), "random-pan", N(i.RandomPan), "random-cutoff", N(i.RandomCutoff), "random-resonance", N(i.RandomResonance));
        Put(v, "pitch-pan", N(i.PitchPanSeparation), "center", CellCodec.NoteName((byte)i.PitchPanCenter), "ramp", N(i.VolumeRamp), "resampling", Word("resampling", (int)i.Resampling));
        Put(v, "tuning", O(i.Tuning), "lock-tempo", Tempo(i.LockTempo), "plugin", N(i.Plugin), "velocity", Word("velocity", (int)i.VelocityStyle));
        Put(v, "plugin-volume", Word("plugin-volume", (int)i.VolumeStyle), "midi-channel", N(i.MidiChannel), "midi-program", N(i.MidiProgram), "midi-bank", N(i.MidiBank));
        Put(v, "midi-bend", N(i.PitchWheelDepth));

        static string Word(string field, int at) => TrackerCommandTable.Panel("instrument").Fields.First(f => f.Name == field).Words[at];
    }

    private static void Sample(TrackerSample s, Dictionary<string, string> v)
    {
        Put(v, "name", s.Name, "rate", N(s.C5Rate), "transpose", N(s.RelativeNote), "finetune", N(s.Finetune), "volume", N(s.Volume), "global", N(s.GlobalVolume), "pan", O(s.Pan));
        Put(v, "vibrato-speed", N(s.Vibrato.Speed), "vibrato-depth", N(s.Vibrato.Depth), "vibrato-sweep", N(s.Vibrato.Sweep), "vibrato-wave", Word("vibrato-wave", (int)s.Vibrato.Wave));
        Put(v, "stored", Word("stored", (int)s.Source.Storage));

        static string Word(string field, int at) => TrackerCommandTable.Panel("sample").Fields.First(f => f.Name == field).Words[at];
    }

    private static T? At<T>(System.Collections.Immutable.ImmutableArray<T> list, int i)
        where T : class => i >= 0 && i < list.Length ? list[i] : null;

    private static void Put(Dictionary<string, string> v, params string[] pairs)
    {
        for (int i = 0; i + 1 < pairs.Length; i += 2) v[pairs[i]] = pairs[i + 1];
    }

    private static string N(long n) => n.ToString(CultureInfo.InvariantCulture);

    private static string O(int? n) => n is { } value ? N(value) : "";

    private static string B(bool on) => on ? "true" : "false";

    private static string F(double n) => n.ToString("0.####", CultureInfo.InvariantCulture);

    // tempos are kept in 1/10000 beats per minute
    private static string Tempo(int tenThousandths) => ((decimal)tenThousandths / 10000).ToString("0.####", CultureInfo.InvariantCulture);

    private static string Color(int? rgb) => rgb is { } value ? "#" + value.ToString("X6", CultureInfo.InvariantCulture) : "";
}
