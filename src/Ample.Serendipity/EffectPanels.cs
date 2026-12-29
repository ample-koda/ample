using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What an effect panel needs: the block type, its parameters as written, the template's parameters, the song's tempo and meter, and how to write changes.</summary>
/// <param name="Type">The block type.</param>
/// <param name="Values">The parameters as written in the song.</param>
/// <param name="Specs">The parameters of the template.</param>
/// <param name="Tempo">The tempo of the song.</param>
/// <param name="BeatsPerBar">The beats of a bar.</param>
/// <param name="Commit">Writes one or more parameters as one change (Undo takes them back together).</param>
public sealed record EffectPanelContext(
    string Type,
    IReadOnlyDictionary<string, string> Values,
    IReadOnlyDictionary<string, TemplateParameterSpec> Specs,
    double Tempo,
    double BeatsPerBar,
    Action<IReadOnlyList<(string Name, string Value)>> Commit)
{
    /// <summary>Gets the composition line from the bar where the block starts (later tempos and meters), or null.</summary>
    public ProjectInfo? Song { get; init; }

    /// <summary>Gets the waveform of the sound that comes in (the upstream block of the last build), or null before a build.</summary>
    public WavePeaks? Input { get; init; }

    /// <summary>Gets the written options of the sections of the block as path to value (<c>room.time</c>), empty for a block without sections.</summary>
    public IReadOnlyDictionary<string, string> SectionValues { get; init; } = new Dictionary<string, string>();

    /// <summary>Gets whether the block has sections (a 2.0 block): the flat options that sections replace are not shown.</summary>
    public bool HasSections { get; init; }

    /// <summary>
    /// Gets what hears a value while a knob turns (F4: the live chain of Fuse or Pulse takes it at once, <c>FuseChainHost.Preview</c>): the parameter and the
    /// value as it would be written; false when the block does not run live now. Null: nothing is heard before the change is written.
    /// </summary>
    public Func<string, string, bool>? Audition { get; init; }

    /// <summary>
    /// Gets what hears that a control of the panel moved, before the change is written, so that the other controls of the same parameters show it: the values, and the
    /// knob that moved (null: a handle of the plot).
    /// </summary>
    internal Action<IReadOnlyList<(string Name, string Value)>, Knob?>? Turned { get; init; }

    /// <summary>Gets what shows a value in the curves of the panel (the name and the text), for a value that has no knob there; made with the panel.</summary>
    internal Action<string, string>? Show { get; set; }

    /// <summary>Gets the live meter of the block in the chain that plays (<c>FuseChainHost.Meter</c>), asked again while the panel is shown; null for no meter row.</summary>
    public Func<Playback.BlockMeter?>? LiveMeter { get; init; }

    /// <summary>Gets what starts the live chain of the block (Listen), or null.</summary>
    public Action? GoLive { get; init; }

    /// <summary>Gets why the block cannot run live (it plays from its take), or null; the Live switch is then off and says it.</summary>
    public string? LiveReason { get; init; }

    /// <summary>Gets what gives the sound that comes in as mono samples and its rate (F9: the sung pitch of the autotune), building the input when needed; null for none.</summary>
    public Func<Task<(short[] Mono, int Rate)?>>? InputAudio { get; init; }

    /// <summary>Gets what plays the block on its own (built when needed; again: stop), for the play bar of the special panels (F9), or null.</summary>
    public Action? PlayBlock { get; init; }

    /// <summary>Gets where the song plays now, in seconds from its start (null: it does not play); the play bar of the panels (F9.1).</summary>
    public Func<double?>? PlaySeconds { get; init; }

    /// <summary>Gets the name of the block (drafts a panel keeps while it is drawn again, I13), or null.</summary>
    public string? Block { get; init; }

    /// <summary>
    /// Gets the hook for the live spectrum of the block (F4; Fuse and Pulse have none yet, so this is null and the panel says so): the magnitudes in dB of bands from
    /// 20 Hz to 20 kHz on a log scale, or null while the block does not run live.
    /// </summary>
    public Func<IReadOnlyList<double>?>? LiveSpectrum { get; init; }

    /// <summary>Gets the hook for the true gain reduction of a compressor or duck in the live chain (F4), in dB, or null to fall back on in minus out.</summary>
    public Func<double?>? LiveReduction { get; init; }

    /// <summary>Gets the settings of a compressor with sections (knee, type, range), or null: the panel then draws the transfer curve with the function the engine uses.</summary>
    public Ample.Audio.Voice.CompressorPatch? Compressor { get; init; }

    /// <summary>Gets the settings of a limiter with sections (gain in, knee), or null: the panel then draws the ceiling only.</summary>
    public Ample.Audio.Voice.LimiterPatch? Limiter { get; init; }

    /// <summary>Gets the settings of a gate with sections (ratio, knee, range, hysteresis, look-ahead), or null: the panel then draws the hard gate of the 1.x block.</summary>
    public Ample.Audio.Voice.GatePatch? Gate { get; init; }

    /// <summary>Gets the sections of a peq 2.0 (bands 1 to 8, output gain), or null: the curve then has the six flat bands.</summary>
    public Ample.Audio.Voice.PeqPatch? Peq { get; init; }

    /// <summary>Gets the sections of an eq 2.0 (Q per band, mid centre, output gain), or null: the curve is then the model of the 1.x eq.</summary>
    public Ample.Audio.Voice.EqPatch? Eq { get; init; }

    /// <summary>Gets the hook for the reduction in dB that the built take of a compressor with sections (its <c>reduction</c> output) has at the play position, or null when there is none.</summary>
    public Func<double?>? PlayedReduction { get; init; }

    /// <summary>Gets the hook that calls an action each time the play position moves (the panel is loaded), or null.</summary>
    public Action<Action>? WatchPlay { get; init; }

    /// <summary>Gets the hook that stops calling an action given to <see cref="WatchPlay"/>.</summary>
    public Action<Action>? UnwatchPlay { get; init; }

    /// <summary>Gets the hook that hears several values at once while a handle that moves two parameters is dragged (F4); false when the block does not run live.</summary>
    public Func<IReadOnlyList<(string Name, string Value)>, bool>? AuditionMany { get; init; }
}

/// <summary>
/// The panels of the common effects in the Properties window (plan/native-studio-gaps.md F4, the web's <c>web/app/studio/panels</c>): a plot of what the effect does
/// (response, transfer curve, envelope, echo taps, room tail) with handles to drag, and knobs. They are drawn once and again only when a value moves; a change is written
/// when the gesture ends, as one change of the song (a handle that moves two parameters writes both together).
/// </summary>
public static partial class EffectPanels
{
    private static readonly HashSet<string> Types = new(StringComparer.Ordinal) {
        "eq", "peq", "filter", "compressor", "limiter", "gate", "duck", "delay", "reverb", "distortion",
        "autotune", "denoise", "rewind", "vocoder", "chop", "speech",
    };

    /// <summary>True when a block type has a panel.</summary>
    public static bool Has(string type) => Types.Contains(type);

    /// <summary>The text a value is written with: the decimals of the knob, the unit after a space ("%" right after the number, as the Properties grid writes it).</summary>
    public static string Written(double value, int decimals, string unit)
    {
        string number = Knob.Format(value, decimals);
        return unit.Length == 0 ? number : unit == "%" ? number + "%" : number + " " + unit;
    }

    /// <summary>The text a knob writes: the nearest valid value of the option (<see cref="OptionValues"/>) with the unit, as <see cref="Written"/> writes it.</summary>
    internal static string ValidWritten(OptionLimits limits, double value, int decimals)
    {
        string number = OptionValues.NearestText(limits, value, decimals);
        string unit = limits.WrittenUnit ?? string.Empty;
        return unit.Length == 0 ? number : unit == "%" ? number + "%" : number + " " + unit;
    }

    /// <summary>
    /// The decimals of a knob, as the web's <c>knobPrecision</c>: decibels and the values that keep decimals in tenths, a template
    /// step's own decimals, else whole numbers (tenths for octaves).
    /// </summary>
    public static int Decimals(string type, string name, string unit, double min, double? step)
    {
        if (unit == "dB" || Fine.Is(type, name)) return 1;   // these keep their decimals
        if (step is double s and > 0 and < 1) return Math.Min(4, s.ToString(CultureInfo.InvariantCulture).Split('.').ElementAtOrDefault(1)?.Length ?? 0);
        if (unit == "oct") return 1;
        if (min is > 0 and < 1) return min < 0.1 ? 4 : 2;
        return 0;
    }

    /// <summary>The panel of a block type, or null when it has none.</summary>
    /// <param name="context">The block.</param>
    public static FrameworkElement? Build(EffectPanelContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Dictionary<string, string> live = new(context.Values, StringComparer.Ordinal);
        FrameworkElement? body = context.Type switch
        {
            "eq" => Eq(context, live),
            "peq" => Peq(context, live),
            "filter" => Filter(context, live),
            "compressor" => Compressor(context, live),
            "limiter" => Limiter(context, live),
            "gate" => Gate(context, live),
            "duck" => Duck(context, live),
            "delay" => Delay(context, live),
            "reverb" => Reverb(context, live),
            "distortion" => Distortion(context, live),
            "autotune" => Autotune(context, live),
            "denoise" => Denoise(context, live),
            "rewind" => Rewind(context, live),
            "vocoder" => Vocoder(context, live),
            "chop" => Chop(context, live),
            "speech" => Speech(context, live),
            _ => null,
        };
        if (body is null) return null;
        AutomationProperties.SetName(body, context.Type + " panel");
        if (context.Audition is not null || context.AuditionMany is not null)
        {
            foreach (EffectPlot plot in PlotsIn(body)) plot.HandleMoved += () => AuditionDrag(context, live);
        }

        context.Show = (name, value) =>
        {
            if (live.GetValueOrDefault(name) == value) return;
            live[name] = value;
            foreach (EffectPlot plot in PlotsIn(body)) plot.Redraw();
        };
        if (context.Turned is { } turned)
        {
            foreach (EffectPlot plot in PlotsIn(body)) plot.HandleMoved += () => turned(Changed(context.Values, live), null);
        }

        if (context.PlayBlock is { } play && context.Type is "autotune" or "chop" or "denoise" or "rewind" or "vocoder")
        {
            // F9: the play bar of a special panel: the block on its own as it is built, and Live through the live chain when it can run live
            WrapPanel bar = new() { Margin = new Thickness(6, 4, 6, 0) };
            Button playButton = new()
            {
                Content = "▶ Play the block",
                Padding = new Thickness(6, 1, 6, 1),
                Margin = new Thickness(0, 0, 6, 0),
                ToolTip = "Play the block alone; again: stop",
            };
            AutomationProperties.SetName(playButton, "Play the block");
            playButton.Click += (_, _) => play();
            bar.Children.Add(playButton);
            StackPanel withBar = new();
            withBar.Children.Add(bar);
            withBar.Children.Add(body);
            body = withBar;
        }

        if (context.LiveMeter is null) return body;
        StackPanel withMeter = new();
        withMeter.Children.Add(new LiveMeterStrip(context.LiveMeter, context.GoLive, context.Type is "compressor" or "limiter" or "gate" or "duck", context.Block, context.LiveReason)
        {
            Reduction = context.LiveReduction,
            Played = context.PlayedReduction,
            Spectrum = context.LiveSpectrum,
        });
        withMeter.Children.Add(body);
        AutomationProperties.SetName(withMeter, context.Type + " panel with its live meter");
        return withMeter;
    }

    /// <summary>The values a drag has changed against what the song holds (what is heard while a handle moves, F4).</summary>
    /// <param name="written">The values as written.</param>
    /// <param name="live">The values of the panel now.</param>
    public static IReadOnlyList<(string Name, string Value)> Changed(IReadOnlyDictionary<string, string> written, IReadOnlyDictionary<string, string> live)
    {
        ArgumentNullException.ThrowIfNull(written);
        ArgumentNullException.ThrowIfNull(live);
        return [.. live.Where(kv => !written.TryGetValue(kv.Key, out string? w) || w != kv.Value).OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => (kv.Key, kv.Value))];
    }

    // a handle that moves one or two parameters is heard while it moves: all at once when the chain can take several, else one by one
    private static void AuditionDrag(EffectPanelContext c, Dictionary<string, string> live)
    {
        IReadOnlyList<(string Name, string Value)> changes = Changed(c.Values, live);
        if (changes.Count == 0) return;
        if (c.AuditionMany is { } many)
        {
            many(changes);
            return;
        }

        foreach ((string name, string value) in changes) c.Audition?.Invoke(name, value);
    }

    private static IEnumerable<EffectPlot> PlotsIn(DependencyObject root)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject d) continue;
            if (d is EffectPlot plot) yield return plot;
            foreach (EffectPlot inner in PlotsIn(d)) yield return inner;
        }
    }

    private static StackPanel Frame(params UIElement[] parts)
    {
        StackPanel root = new() { Margin = new Thickness(6, 4, 6, 6) };
        foreach (UIElement part in parts) root.Children.Add(part);
        return root;
    }

    private static WrapPanel Knobs(params UIElement?[] knobs)
    {
        WrapPanel row = new() { Margin = new Thickness(0, 2, 0, 2) };
        foreach (UIElement? k in knobs) if (k is not null) row.Children.Add(k);
        return row;
    }

    private static TextBlock Note(string text) => new()
    {
        Text = text,
        Foreground = EffectPlot.Paint(0x9D, 0x9D, 0x9D),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 2, 0, 0),
        FontSize = 11,
    };

    private static double Default(EffectPanelContext c, string name, double fallback) =>
        c.Specs.TryGetValue(name, out TemplateParameterSpec? p) ? EffectMath.Number(new Dictionary<string, string> { [name] = p.Default }, name, fallback) : fallback;

    private static double Value(EffectPanelContext c, IReadOnlyDictionary<string, string> live, string name, double fallback) => EffectMath.Number(live, name, Default(c, name, fallback));

    private static (double Min, double Max, string Unit, double? Step) Range(EffectPanelContext c, string name, double min, double max, string unit)
    {
        if (!c.Specs.TryGetValue(name, out TemplateParameterSpec? p)) return (min, max, unit, null);
        return (p.Min ?? min, p.Max is double hi && hi > (p.Min ?? min) ? hi : max, p.Unit ?? unit, p.Step);
    }

    // a knob for a number parameter; an automation (auto(...), lfo(...)) is shown as text, because a knob would write one number over it
    private static FrameworkElement Control(
        EffectPanelContext c, Dictionary<string, string> live, string name, string label, double min, double max, string unit, bool log, Action? moved = null, double? fallback = null)
    {
        (double lo, double hi, string u, double? step) = Range(c, name, min, max, unit);
        if (live.TryGetValue(name, out string? written) && written.Contains('(', StringComparison.Ordinal))
        {
            TextBlock automated = new() { Text = $"{label}\nautomated", Width = 64, TextAlignment = TextAlignment.Center, Foreground = EffectPlot.Paint(0x9D, 0x9D, 0x9D), FontSize = 10.5 };
            automated.ToolTip = written;
            return automated;
        }

        int decimals = Decimals(c.Type, name, u, lo, step);
        // one rule for every control (OptionValues): the knob writes only valid values; an invalid value in the song fades it (OptionFade)
        c.Specs.TryGetValue(name, out TemplateParameterSpec? spec);
        OptionLimits limits = spec is not null ? OptionLimits.Of(c.Type, spec) : new OptionLimits("number", lo, hi, step, false, u);
        OptionFade fade = OptionFade.Of(limits, live.GetValueOrDefault(name), spec?.Default, decimals);
        string Valid(double v) => ValidWritten(limits, v, decimals);
        Knob knob = new(label, fade.Faded ? fade.Start : Value(c, live, name, fallback ?? lo), lo, hi, u, decimals, log);
        OptionFadeLook.Apply(knob, fade);
        knob.Previewed += v =>
        {
            OptionFadeLook.Moved(knob, fade);
            live[name] = Valid(v);
            c.Audition?.Invoke(name, live[name]);   // heard at once when the block runs live in the chain that plays
            moved?.Invoke();
            c.Turned?.Invoke([(name, live[name])], knob);
        };
        knob.Followed += v =>
        {
            string now = Valid(v);
            if (live.GetValueOrDefault(name) == now) return;   // the handle of the plot wrote it here itself
            live[name] = now;
            moved?.Invoke();
        };
        knob.Committed += v =>
        {
            OptionFadeLook.Moved(knob, fade);
            c.Commit([(name, Valid(v))]);
        };
        if (c.Block is { Length: > 0 } block) KnobLearn.Attach(knob, new LearnTarget(block, name));   // K3: a MIDI controller can turn it
        return knob;
    }

    // the frequency plot of the eq, the filter and the parametric eq: 20 Hz to 20 kHz on a log scale, -24 to 24 dB
    private const double FreqLeft = 30, FreqRight = 510, FreqWidth = 480;

    private static double XOfHz(double hz) => FreqLeft + (EffectMath.Normalize(hz, 20, 20000, true) * FreqWidth);

    private static double HzOfX(double x) => EffectMath.Denormalize((x - FreqLeft) / FreqWidth, 20, 20000, true);

    private static double YOfDb(double db) => 95 - (EffectMath.Clamp(db, -24, 24) * 3.4);

    private static double DbOfY(double y) => EffectMath.Clamp((95 - y) / 3.4, -24, 24);

    private static EffectPlot FrequencyPlot(string name, Func<double, double> response, Action<DrawingContext, EffectPlot>? extra = null) => new(name, 520, 190, (dc, plot) =>
    {
        Pen grid = new(EffectPlot.Paint(0x3F, 0x3F, 0x46), 1);
        Pen zero = new(EffectPlot.Paint(0x6A, 0x6A, 0x70), 1);
        foreach (int db in new[] { -18, -12, -6, 0, 6, 12, 18 }) dc.DrawLine(db == 0 ? zero : grid, new Point(FreqLeft, YOfDb(db)), new Point(FreqRight, YOfDb(db)));
        foreach (int hz in new[] { 20, 100, 1000, 10000, 20000 })
        {
            dc.DrawLine(grid, new Point(XOfHz(hz), 10), new Point(XOfHz(hz), 178));
            plot.Label(dc, hz >= 1000 ? $"{hz / 1000}k" : hz.ToString(CultureInfo.InvariantCulture), new Point(XOfHz(hz), 177), 9, TextAlignment.Center);
        }

        foreach (int db in new[] { -12, 0, 12 }) plot.Label(dc, db.ToString(CultureInfo.InvariantCulture), new Point(FreqLeft - 4, YOfDb(db) - 7), 9, TextAlignment.Right);
        extra?.Invoke(dc, plot);
        IEnumerable<Point> line = Enumerable.Range(0, 141).Select(i => 20 * Math.Pow(1000, i / 140.0)).Select(hz => new Point(XOfHz(hz), YOfDb(response(hz))));
        dc.DrawGeometry(null, new Pen(EffectPlot.Paint(0x5F, 0xB3, 0xFF), 2), EffectPlot.Line(line));
    });

    private static FrameworkElement Eq(EffectPanelContext c, Dictionary<string, string> live)
    {
        // an eq 2.0 keeps the value of a band in its section (low.gain, mid.hz, high.q) or, where the section leaves it out, in the flat option (low, low_hz):
        // both live in the same dictionary under those names, and a value is written where it already is
        if (c.Eq is { } e)
        {
            foreach ((string kind, Ample.Audio.Voice.EqBandPatch band) in new[] { ("low", e.Low), ("mid", e.Mid), ("high", e.High) })
            {
                if (band.Gain.Length > 0) live[kind + ".gain"] = band.Gain;
                if (band.Hz.Length > 0) live[kind + ".hz"] = band.Hz;
                if (band.Q.Length > 0) live[kind + ".q"] = band.Q;
            }
        }

        static string Plain(string written) =>
            written.Contains('(', StringComparison.Ordinal) ? written : EffectMath.Number(new Dictionary<string, string> { ["x"] = written }, "x", 0).ToString("R", CultureInfo.InvariantCulture);
        Ample.Audio.Voice.EqPatch? Patch()
        {
            if (c.Eq is not { } e) return null;
            string S(string key, string now) => live.TryGetValue(key, out string? v) ? Plain(v) : now;
            Ample.Audio.Voice.EqBandPatch Of(string kind, Ample.Audio.Voice.EqBandPatch b) => new(S(kind + ".gain", b.Gain), S(kind + ".hz", b.Hz), S(kind + ".q", b.Q));
            return e with { Low = Of("low", e.Low), Mid = Of("mid", e.Mid), High = Of("high", e.High) };
        }

        EffectPlot plot = FrequencyPlot("Equalizer frequency response, 20 Hz to 20 kHz", hz => EffectMath.EqualizerResponse(hz, live, Patch()));
        bool InSection(string kind, string option) => c.Eq is { } e && (kind switch { "low" => e.Low, "mid" => e.Mid, _ => e.High }) is var band
            && (option == "gain" ? band.Gain : band.Hz).Length > 0;
        static bool IsCurve(string? text) => text is not null && text.Contains('(', StringComparison.Ordinal);
        void Band(string kind, bool hasCorner, double lo, double hi)
        {
            string gain = InSection(kind, "gain") ? kind + ".gain" : kind;
            string? corner = kind == "mid" ? (c.Eq is null ? null : "mid.hz") : hasCorner ? (InSection(kind, "hz") ? kind + ".hz" : kind + "_hz") : null;
            if (IsCurve(live.GetValueOrDefault(gain)) || IsCurve(corner is null ? null : live.GetValueOrDefault(corner))) return;
            double Hz() => corner is not null && live.ContainsKey(corner) ? Value(c, live, corner, 1000)
                : kind == "mid" ? (Patch() is { } p ? Ample.Audio.Voice.PeqResponse.EqBands(live, p)[1].Hz : Math.Sqrt(Value(c, live, "low_hz", 250) * Value(c, live, "high_hz", 3000)))
                : Value(c, live, corner ?? kind, kind == "low" ? 250 : 3000);
            string start = Written(Value(c, live, gain, 0), 0, "dB") + "|" + (corner is null ? string.Empty : Written(Hz(), 0, "Hz"));
            plot.Add(new PlotHandle(
                gain,
                () => new Point(XOfHz(Hz()), YOfDb(Value(c, live, gain, 0))),
                p =>
                {
                    live[gain] = Written(EffectMath.Clamp(DbOfY(p.Y), -12, 12), 0, "dB");
                    if (corner is not null) live[corner] = Written(EffectMath.Clamp(HzOfX(p.X), lo, hi), 0, "Hz");
                },
                (x, y) =>
                {
                    live[gain] = Written(EffectMath.Clamp(Value(c, live, gain, 0) + y, -12, 12), 0, "dB");
                    if (corner is not null && x != 0) live[corner] = Written(EffectMath.Clamp(Hz() * Math.Pow(2, x / 12.0), lo, hi), 0, "Hz");
                },
                () =>
                {
                    string gainNow = Written(Value(c, live, gain, 0), 0, "dB");
                    string cornerNow = corner is null ? string.Empty : Written(Hz(), 0, "Hz");
                    if (gainNow + "|" + cornerNow == start) return;
                    List<(string, string)> changes = [(gain, gainNow)];
                    if (corner is not null) changes.Add((corner, cornerNow));
                    c.Commit(changes);
                }));
        }

        Band("low", true, 40, 2000);
        Band("mid", false, 20, 20000);
        Band("high", true, 1000, 12000);
        List<FrameworkElement> knobs =
        [
            Control(c, live, InSection("low", "gain") ? "low.gain" : "low", "Low", -12, 12, "dB", false, plot.Redraw),
            Control(c, live, InSection("mid", "gain") ? "mid.gain" : "mid", "Mid", -12, 12, "dB", false, plot.Redraw),
            Control(c, live, InSection("high", "gain") ? "high.gain" : "high", "High", -12, 12, "dB", false, plot.Redraw),
            Control(c, live, InSection("low", "hz") ? "low.hz" : "low_hz", "Low corner", 40, 2000, "Hz", true, plot.Redraw),
            Control(c, live, InSection("high", "hz") ? "high.hz" : "high_hz", "High corner", 1000, 12000, "Hz", true, plot.Redraw),
        ];
        if (c.Eq is not null)
        {
            double derived = Patch() is { } shown ? Ample.Audio.Voice.PeqResponse.EqBands(live, shown)[1].Hz : 1000;
            knobs.Add(Control(c, live, "mid.hz", "Mid freq", 20, 20000, "Hz", true, plot.Redraw, derived));
            knobs.Add(Control(c, live, "low.q", "Low Q", 0.1, 18, string.Empty, true, plot.Redraw, 0.7071));
            knobs.Add(Control(c, live, "mid.q", "Mid Q", 0.1, 18, string.Empty, true, plot.Redraw, 0.8));
            knobs.Add(Control(c, live, "high.q", "High Q", 0.1, 18, string.Empty, true, plot.Redraw, 0.7071));
        }

        return Frame(plot, Knobs([.. knobs]), Note("Drag a band: up/down for gain, sideways for frequency."));
    }

    private static FrameworkElement Filter(EffectPanelContext c, Dictionary<string, string> live)
    {
        EffectPlot plot = FrequencyPlot(
            "Filter frequency response, 20 Hz to 20 kHz",
            hz => EffectMath.FilterResponse(hz, live),
            (dc, _) =>
            {
                double x = XOfHz(Value(c, live, "cutoff", 1000));
                dc.DrawLine(new Pen(EffectPlot.Paint(0xF1, 0xF1, 0xF1, 0x80), 1) { DashStyle = DashStyles.Dash }, new Point(x, 10), new Point(x, 170));
            });
        string start = live.GetValueOrDefault("cutoff", string.Empty);
        plot.Add(new PlotHandle(
            "cutoff",
            () => new Point(XOfHz(Value(c, live, "cutoff", 1000)), YOfDb(0)),
            p => live["cutoff"] = Written(EffectMath.Clamp(HzOfX(p.X), 20, 20000), 0, "Hz"),
            (x, _) => live["cutoff"] = Written(EffectMath.Clamp(Value(c, live, "cutoff", 1000) * Math.Pow(2, x / 12.0), 20, 20000), 0, "Hz"),
            () =>
            {
                if (live.GetValueOrDefault("cutoff", string.Empty) != start) c.Commit([("cutoff", live["cutoff"])]);
            }));
        return Frame(
            plot,
            Knobs(Control(c, live, "cutoff", "Cutoff", 20, 20000, "Hz", true, plot.Redraw), Control(c, live, "resonance", "Resonance", 0, 100, "%", false, plot.Redraw)),
            Note("Type and slope are in the list below. Drag the cutoff sideways on the curve or turn the knob; the curve is a model of the filter."));
    }

    private static FrameworkElement Peq(EffectPanelContext c, Dictionary<string, string> live)
    {
        // a band with a section is edited through the section (band7.hz); a band without one through its flat option (band2_hz). The curve is the engine's response of both.
        Ample.Audio.Voice.PeqPatch? Patch() => c.Peq is null ? null : c.Peq with
        {
            Bands = [.. WithAbsentBands(c.Peq).Select(b => b with
            {
                Hz = live.GetValueOrDefault($"band{b.Number}.hz", b.Hz),
                Gain = live.GetValueOrDefault($"band{b.Number}.gain", b.Gain),
            })],
        };
        // bands 7 and 8 have no flat options: without a section they are the default band, and a drag of their handle writes the section
        static IEnumerable<Ample.Audio.Voice.PeqBandPatch> WithAbsentBands(Ample.Audio.Voice.PeqPatch peq) =>
            peq.Bands.Concat(Enumerable.Range(7, 2).Where(n => peq.Bands.All(b => b.Number != n)).Select(n => new Ample.Audio.Voice.PeqBandPatch(n))).OrderBy(b => b.Number);
        EffectPlot plot = FrequencyPlot("Parametric equalizer frequency response, 20 Hz to 20 kHz", hz => EffectMath.PeqResponse(hz, live, Patch()));
        for (int index = 1; index <= Ample.Audio.Voice.SynthPatchReader.MaxPeqBands; index++)
        {
            int n = index;
            Ample.Audio.Voice.PeqBandPatch? section = c.Peq?.Bands.FirstOrDefault(b => b.Number == n);
            if (section is null && n > 6 && c.Peq is null) continue;
            bool viaSection = section is not null || n > 6;
            static bool IsCurve(string text) => text.Contains('(', StringComparison.Ordinal);
            if (section is not null && (section.Off || IsCurve(section.Hz) || IsCurve(section.Gain))) continue;
            string hzName = viaSection ? $"band{n}.hz" : $"band{n}_hz", gainName = viaSection ? $"band{n}.gain" : $"band{n}_gain";
            Ample.Audio.Voice.PeqBandShape Shape() => Ample.Audio.Voice.PeqResponse.Bands(live, Patch())[n - 1];
            if (!Shape().Enabled) continue;
            string start = Written(Shape().Hz, 0, "Hz") + "|" + Written(Shape().GainDb, 2, "dB");
            plot.Add(new PlotHandle(
                $"Band {n}",
                () =>
                {
                    var b = Shape();
                    return new Point(XOfHz(b.Hz), YOfDb(b.HasGain ? b.GainDb : 0));
                },
                p =>
                {
                    live[hzName] = Written(EffectMath.Clamp(HzOfX(p.X), 20, 20000), 0, "Hz");
                    if (Shape().HasGain) live[gainName] = Written(DbOfY(p.Y), 2, "dB");
                },
                (x, y) =>
                {
                    var b = Shape();
                    if (x != 0) live[hzName] = Written(EffectMath.Clamp(b.Hz * Math.Pow(2, x / 12.0), 20, 20000), 0, "Hz");
                    if (y != 0 && b.HasGain) live[gainName] = Written(EffectMath.Clamp(b.GainDb + (y * 0.5), -24, 24), 2, "dB");
                },
                () =>
                {
                    var b = Shape();
                    if (Written(b.Hz, 0, "Hz") + "|" + Written(b.GainDb, 2, "dB") == start) return;
                    List<(string, string)> changes = [(hzName, Written(b.Hz, 0, "Hz"))];
                    if (b.HasGain) changes.Add((gainName, Written(b.GainDb, 2, "dB")));
                    c.Commit(changes);
                }));
        }

        return c.Peq is { Linear: true } lin
            ? Frame([plot, Note("Drag a band; a cut moves sideways only."), Note($"Linear phase: delay {Ample.Audio.Voice.PeqResponse.LinearDelayMs(lin.Quality):0} ms; the build compensates it."),
                .. FollowNotes(lin)])
            : Frame(plot, Note("Drag a band; a cut moves sideways only."));
    }

    // the cost of the bands that follow curves in linear phase: how often the filter is made again
    private static UIElement[] FollowNotes(Ample.Audio.Voice.PeqPatch lin) => lin.FollowCurves
        ? [Note($"Follows curves: {Ample.Audio.Voice.PeqResponse.LinearRedesignsPerSecond(lin.Quality):0} filter redesigns per second per part.")]
        : [];

    private static FrameworkElement Compressor(EffectPanelContext c, Dictionary<string, string> live)
    {
        static double X(double db) => 36 + ((db + 60) / 60 * 400);
        static double Y(double db) => 200 - ((db + 60) / 60 * 186);
        double Threshold() => Value(c, live, "threshold", -18);
        double Ratio() => Value(c, live, "ratio", 4);
        // with sections the curve is the one the engine reduces with (knee, type, range, a ratio below 1); without, the 1.x model
        double Output(double db) => c.Compressor is { } patch ? Ample.Audio.Engine.CompressorTransfer.OutputDb(db, Threshold(), Ratio(), patch) : EffectMath.CompressorOutput(db, Threshold(), Ratio());
        double minRatio = c.Compressor is null ? 1 : 0.4, maxRatio = c.Compressor is null ? 20 : 30;
        Rect GrWell = new(470, 14, 18, 186);
        double GrRange() => c.Compressor is { RangeDb: > 0 } p ? Math.Min(40, p.RangeDb) : 40;
        bool GrUp() => Ratio() < 1;   // below 1 the part over the threshold is turned up: the zero line is in the middle
        double GrZero() => GrUp() ? GrWell.Y + (GrWell.Height / 2) : GrWell.Y;
        double GrY(double db) => GrZero() + (EffectMath.Clamp(db, -GrRange(), GrRange()) / GrRange() * (GrUp() ? GrWell.Height / 2 : GrWell.Height));
        double? Now() => c.LiveReduction?.Invoke() ?? c.PlayedReduction?.Invoke();
        EffectPlot plot = new("Compressor input and output transfer curve", 520, 216, (dc, plot) =>
        {
            Pen grid = new(EffectPlot.Paint(0x3F, 0x3F, 0x46), 1);
            foreach (int db in new[] { -60, -45, -30, -15, 0 })
            {
                dc.DrawLine(grid, new Point(X(db), 14), new Point(X(db), 200));
                dc.DrawLine(grid, new Point(36, Y(db)), new Point(436, Y(db)));
                plot.Label(dc, db.ToString(CultureInfo.InvariantCulture), new Point(X(db), 201), 9, TextAlignment.Center);
                if (db > -60) plot.Label(dc, db.ToString(CultureInfo.InvariantCulture), new Point(32, Y(db) - 7), 9, TextAlignment.Right);   // -60 once, under the corner
            }

            dc.DrawLine(new Pen(EffectPlot.Paint(0x6A, 0x6A, 0x70), 1) { DashStyle = DashStyles.Dash }, new Point(X(-60), Y(-60)), new Point(X(0), Y(0)));
            IEnumerable<Point> line = Enumerable.Range(-60, 61).Select(db => new Point(X(db), Y(Math.Clamp(Output(db), -60, 0))));
            dc.DrawGeometry(null, new Pen(EffectPlot.Paint(0x5F, 0xB3, 0xFF), 2), EffectPlot.Line(line));

            // the GR column: the box, the labels and the tick of a full-scale input here; the bar that moves with the song is the overlay layer
            double fullScale = -Output(0);
            Rect well = GrWell;
            dc.DrawRectangle(EffectPlot.Paint(0x2D, 0x2D, 0x30), new Pen(EffectPlot.Paint(0x3F, 0x3F, 0x46), 1), well);
            double tick = GrY(fullScale);
            dc.DrawLine(new Pen(EffectPlot.Paint(0xE6, 0xE6, 0xE6), 1.5), new Point(well.X - 3, tick), new Point(well.Right + 3, tick));
            plot.Label(dc, "GR", new Point(479, 0), 9, TextAlignment.Center);
            plot.Label(dc, GrUp() ? "+" + Knob.Format(GrRange(), 0) : "0", new Point(466, well.Y - 7), 9, TextAlignment.Right);
            plot.Label(dc, GrUp() ? "0" : "-" + Knob.Format(GrRange(), 0), new Point(466, (GrUp() ? GrZero() : well.Bottom) - 7), 9, TextAlignment.Right);
            if (GrUp()) plot.Label(dc, "-" + Knob.Format(GrRange(), 0), new Point(466, well.Bottom - 7), 9, TextAlignment.Right);
            plot.Label(dc, "input dB", new Point(430, 184), 9, TextAlignment.Right);   // inside the lower right corner, clear of the axis numbers
            plot.Label(dc, "output dB", new Point(40, 0), 9);
        });
        // the bar that plays now is its own layer, drawn again only when the song moves and the value changed (nothing runs while it is stopped)
        plot.Overlay = (dc, p) =>
        {
            double? now = Now();
            if (now is { } playing && Math.Abs(playing) > 0.001)
            {
                double end = GrY(playing);
                dc.DrawRectangle(EffectPlot.Paint(0xF4, 0x87, 0x71), null, new Rect(GrWell.X + 1, Math.Min(GrZero(), end), GrWell.Width - 2, Math.Max(1, Math.Abs(end - GrZero()))));
            }

            p.Label(dc, now is { } n ? (n < 0 ? "+" : "-") + Knob.Format(Math.Abs(n), 1) : "-", new Point(479, 201), 9, TextAlignment.Center);
        };
        double? shown = null;
        Action moved = () =>
        {
            double? now = Now();
            if (now == shown) return;
            shown = now;
            plot.RedrawOverlay();
        };
        if (c.WatchPlay is not null)
        {
            plot.Loaded += (_, _) => c.WatchPlay(moved);
            plot.Unloaded += (_, _) => c.UnwatchPlay?.Invoke(moved);
        }

        string startThreshold = Written(Threshold(), 0, "dB"), startRatio = Written(Ratio(), 0, string.Empty);
        plot.Add(new PlotHandle(
            "Threshold",
            () => new Point(X(Threshold()), Y(Threshold())),
            p => live["threshold"] = Written(EffectMath.Clamp(((p.X - 36) / 400 * 60) - 60, -60, 0), 0, "dB"),
            (x, y) => live["threshold"] = Written(EffectMath.Clamp(Math.Round(Threshold()) + x + y, -60, 0), 0, "dB"),
            () =>
            {
                string now = Written(Threshold(), 0, "dB");
                if (now != startThreshold) c.Commit([("threshold", now)]);
            }));
        plot.Add(new PlotHandle(
            "Ratio",
            () => new Point(X(0), Y(Math.Clamp(Output(0), -60, 0))),
            p =>
            {
                double output = EffectMath.Clamp(((200 - p.Y) / 186 * 60) - 60, Threshold(), 0);
                live["ratio"] = Written(EffectMath.Clamp((0 - Threshold()) / Math.Max(0.001, output - Threshold()), minRatio, maxRatio), 0, string.Empty);
            },
            (x, y) => live["ratio"] = Written(EffectMath.Clamp(Math.Round(Ratio()) - y - x, minRatio, maxRatio), 0, string.Empty),
            () =>
            {
                string now = Written(Ratio(), 0, string.Empty);
                if (now != startRatio) c.Commit([("ratio", now)]);
            }));
        return Frame(
            plot,
            Knobs(
                Control(c, live, "threshold", "Threshold", -60, 0, "dB", false, plot.Redraw),
                Control(c, live, "ratio", "Ratio", 1, 20, string.Empty, false, plot.Redraw),
                Control(c, live, "attack", "Attack", 1, 500, "ms", true),
                Control(c, live, "release", "Release", 5, 2000, "ms", true),
                Control(c, live, "makeup", "Makeup", 0, 12, "dB", false),
                Control(c, live, "keyFilter", "Key filter", 0, 8000, "Hz", false)),
            Note("Drag: threshold on the curve, ratio at 0 dB."));
    }

    private static FrameworkElement Limiter(EffectPanelContext c, Dictionary<string, string> live)
    {
        // input level -48 .. 12 dB on x, output level -48 .. 0 dB on y; the curve is the one the engine reduces with
        static double X(double db) => 36 + ((db + 48) / 60 * 400);
        static double Y(double db) => 200 - ((db + 48) / 48 * 186);
        double Ceiling() => Value(c, live, "ceiling", -1);
        double Gain() => c.Limiter is { } p
            && double.TryParse(p.Gain.Replace("dB", string.Empty, StringComparison.OrdinalIgnoreCase).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double g) ? g : 0;
        double Knee() => c.Limiter?.KneeDb ?? 0;
        EffectPlot plot = new("Limiter input and output transfer curve", 520, 216, (dc, plot) =>
        {
            Pen grid = new(EffectPlot.Paint(0x3F, 0x3F, 0x46), 1);
            foreach (int db in new[] { -48, -36, -24, -12, 0 })
            {
                dc.DrawLine(grid, new Point(X(db), 14), new Point(X(db), 200));
                dc.DrawLine(grid, new Point(36, Y(db)), new Point(436, Y(db)));
                plot.Label(dc, db.ToString(CultureInfo.InvariantCulture), new Point(X(db), 201), 9, TextAlignment.Center);
                if (db > -48) plot.Label(dc, db.ToString(CultureInfo.InvariantCulture), new Point(32, Y(db) - 7), 9, TextAlignment.Right);
            }

            dc.DrawLine(new Pen(EffectPlot.Paint(0x6A, 0x6A, 0x70), 1) { DashStyle = DashStyles.Dash }, new Point(X(-48), Y(-48)), new Point(X(0), Y(0)));
            IEnumerable<Point> line = Enumerable.Range(-48, 61).Select(db => new Point(X(db), Y(Math.Clamp(Ample.Audio.Voice.LimiterTransfer.OutputDb(db, Gain(), Ceiling(), Knee()), -48, 0))));
            dc.DrawGeometry(null, new Pen(EffectPlot.Paint(0x5F, 0xB3, 0xFF), 2), EffectPlot.Line(line));
            plot.Label(dc, "input dB", new Point(430, 184), 9, TextAlignment.Right);
            plot.Label(dc, "output dB", new Point(40, 0), 9);
        });
        string startCeiling = Written(Ceiling(), 0, "dB");
        plot.Add(new PlotHandle(
            "Ceiling",
            () => new Point(X(0), Y(Math.Clamp(Ceiling(), -24, 0))),
            p => live["ceiling"] = Written(EffectMath.Clamp(((200 - p.Y) / 186 * 48) - 48, -24, 0), 0, "dB"),
            (x, y) => live["ceiling"] = Written(EffectMath.Clamp(Math.Round(Ceiling()) - y + x, -24, 0), 0, "dB"),
            () =>
            {
                string now = Written(Ceiling(), 0, "dB");
                if (now != startCeiling) c.Commit([("ceiling", now)]);
            }));
        return Frame(
            plot,
            Knobs(
                Control(c, live, "ceiling", "Ceiling", -24, 0, "dB", false, plot.Redraw),
                Control(c, live, "release", "Release", 10, 1000, "ms", true),
                Control(c, live, "lookahead", "Look-ahead", 1, 20, "ms", false)),
            Note("Drag: the ceiling at the top of the curve."));
    }

    private static FrameworkElement Gate(EffectPanelContext c, Dictionary<string, string> live)
    {
        // input level -72 .. 0 dB on x, output level -72 .. 0 dB on y; the curve is the one the engine reduces with while the gate is closed
        static double X(double db) => 36 + ((db + 72) / 72 * 400);
        static double Y(double db) => 200 - ((db + 72) / 72 * 186);
        static string Plain(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        if (c.Gate is { } g)
        {
            live.TryAdd("curve.ratio", Plain(g.Ratio));
            live.TryAdd("curve.knee", Plain(g.KneeDb));
            live.TryAdd("curve.range", Plain(g.RangeDb));
            live.TryAdd("curve.hysteresis", Plain(g.HysteresisDb));
            live.TryAdd("detector.lookahead", Plain(g.LookaheadMs));
        }

        double Threshold() => Value(c, live, "threshold", -50);
        double Hysteresis() => c.Gate is null ? 0 : Value(c, live, "curve.hysteresis", 0);
        Ample.Audio.Voice.GatePatch? Patch() => c.Gate is { } g
            ? g with { Ratio = Value(c, live, "curve.ratio", 20), KneeDb = Value(c, live, "curve.knee", 0), RangeDb = Value(c, live, "curve.range", 80) }
            : null;
        double Output(double db) => Ample.Audio.Voice.GateTransfer.OutputDb(db, Threshold(), Patch());
        EffectPlot plot = new("Gate input and output transfer curve", 520, 216, (dc, plot) =>
        {
            Pen grid = new(EffectPlot.Paint(0x3F, 0x3F, 0x46), 1);
            foreach (int db in new[] { -72, -54, -36, -18, 0 })
            {
                dc.DrawLine(grid, new Point(X(db), 14), new Point(X(db), 200));
                dc.DrawLine(grid, new Point(36, Y(db)), new Point(436, Y(db)));
                plot.Label(dc, db.ToString(CultureInfo.InvariantCulture), new Point(X(db), 201), 9, TextAlignment.Center);
                if (db > -72) plot.Label(dc, db.ToString(CultureInfo.InvariantCulture), new Point(32, Y(db) - 7), 9, TextAlignment.Right);
            }

            dc.DrawLine(new Pen(EffectPlot.Paint(0x6A, 0x6A, 0x70), 1) { DashStyle = DashStyles.Dash }, new Point(X(-72), Y(-72)), new Point(X(0), Y(0)));
            if (Hysteresis() > 0)
            {
                double close = Math.Max(-72, Threshold() - Hysteresis());
                dc.DrawLine(new Pen(EffectPlot.Paint(0xE5, 0xC0, 0x7B), 1) { DashStyle = DashStyles.Dot }, new Point(X(close), 14), new Point(X(close), 200));
                plot.Label(dc, "close", new Point(X(close) - 3, 0), 9, TextAlignment.Right);
            }

            IEnumerable<Point> line = Enumerable.Range(-72, 73).Select(db => new Point(X(db), Y(Math.Clamp(Output(db), -72, 0))));
            dc.DrawGeometry(null, new Pen(EffectPlot.Paint(0x5F, 0xB3, 0xFF), 2), EffectPlot.Line(line));
            plot.Label(dc, "input dB", new Point(430, 184), 9, TextAlignment.Right);
            plot.Label(dc, "output dB", new Point(40, 0), 9);
        });
        string startThreshold = Written(Threshold(), 0, "dB"), startClose = Written(Hysteresis(), 0, "dB");
        plot.Add(new PlotHandle(
            "Threshold",
            () => new Point(X(Threshold()), Y(Threshold())),
            p => live["threshold"] = Written(EffectMath.Clamp(((p.X - 36) / 400 * 72) - 72, -80, 0), 0, "dB"),
            (x, y) => live["threshold"] = Written(EffectMath.Clamp(Math.Round(Threshold()) + x + y, -80, 0), 0, "dB"),
            () =>
            {
                string now = Written(Threshold(), 0, "dB");
                if (now != startThreshold) c.Commit([("threshold", now)]);
            }));
        if (c.Gate is not null)
        {
            plot.Add(new PlotHandle(
                "Close level",
                () => new Point(X(Threshold() - Hysteresis()), Y(Math.Clamp(Output(Threshold() - Hysteresis()), -72, 0))),
                p => live["curve.hysteresis"] = Plain(EffectMath.Clamp(Math.Round(Threshold() - (((p.X - 36) / 400 * 72) - 72)), 0, 30)),
                (x, y) => live["curve.hysteresis"] = Plain(EffectMath.Clamp(Math.Round(Hysteresis()) - x, 0, 30)),
                () =>
                {
                    string now = Written(Hysteresis(), 0, "dB");
                    if (now != startClose) c.Commit([("curve.hysteresis", now)]);
                }));
        }

        List<FrameworkElement> knobs =
        [
            Control(c, live, "threshold", "Threshold", -80, 0, "dB", false, plot.Redraw),
            Control(c, live, "attack", "Attack", 0, 200, "ms", false),
            Control(c, live, "hold", "Hold", 0, 4000, "ms", false),
            Control(c, live, "release", "Release", 1, 4000, "ms", true),
        ];
        if (c.Gate is not null)
        {
            knobs.Add(Control(c, live, "curve.ratio", "Ratio", 1, 20, string.Empty, false, plot.Redraw, 20));
            knobs.Add(Control(c, live, "curve.range", "Range", 0, 80, "dB", false, plot.Redraw, 80));
            knobs.Add(Control(c, live, "curve.knee", "Knee", 0, 24, "dB", false, plot.Redraw, 0));
            knobs.Add(Control(c, live, "curve.hysteresis", "Hysteresis", 0, 30, "dB", false, plot.Redraw, 0));
            knobs.Add(Control(c, live, "detector.lookahead", "Look-ahead", 0, 50, "ms", false, null, 0));
        }

        return Frame(plot, Knobs([.. knobs]), Note("Drag: the threshold on the curve, the close level at the dotted line."));
    }

    private static FrameworkElement Duck(EffectPanelContext c, Dictionary<string, string> live)
    {
        string pattern = StepRow.Clean(live.GetValueOrDefault("pattern", "x...x...x...x..."), 16);
        StepRow steps = new("Duck pattern", pattern);
        EffectPlot plot = new("Duck gain envelope over one bar", 520, 110, (dc, plot) =>
        {
            Pen grid = new(EffectPlot.Paint(0x3F, 0x3F, 0x46), 1);
            for (int beat = 0; beat <= 4; beat++) dc.DrawLine(grid, new Point(10 + (beat * 125), 8), new Point(10 + (beat * 125), 100));
            double release = EffectMath.ReleaseInSteps(Value(c, live, "release", 160), c.Tempo, c.BeatsPerBar);
            double depth = Value(c, live, "depth", 10);
            IEnumerable<Point> line = Enumerable.Range(0, 161).Select(i => new Point(10 + (i * 500 / 160.0), 100 - (EffectMath.DuckGain(i / 10.0, steps.Pattern, depth, release) * 88)));
            dc.DrawGeometry(null, new Pen(EffectPlot.Paint(0x5F, 0xB3, 0xFF), 2), EffectPlot.Line(line));
        });
        steps.Committed += next =>
        {
            plot.Redraw();
            c.Commit([("pattern", next)]);
        };
        return Frame(
            steps,
            plot,
            Knobs(Control(c, live, "depth", "Depth", 0, 40, "dB", false, plot.Redraw), Control(c, live, "release", "Release", 10, 2000, "ms", true, plot.Redraw)),
            Note(string.Create(CultureInfo.InvariantCulture, $"16 steps per bar · tempo {c.Tempo:0.##} BPM. Click a step or drag across steps.")));
    }

    private static FrameworkElement Delay(EffectPanelContext c, Dictionary<string, string> live)
    {
        TextBlock timing = Note(string.Empty);
        void Retime() => timing.Text = EffectMath.DelayTiming(Value(c, live, "time", 250), live.GetValueOrDefault("sync"), c.Tempo);
        Retime();
        EffectPlot plot = new("Delay echo tap levels", 520, 110, (dc, plot) =>
        {
            dc.DrawLine(new Pen(EffectPlot.Paint(0x6A, 0x6A, 0x70), 1), new Point(10, 100), new Point(510, 100));
            Pen tap = new(EffectPlot.Paint(0x00, 0x7A, 0xCC), 4);   // the theme's accent (Z20)
            double feedback = Value(c, live, "feedback", 35), mix = Value(c, live, "mix", 50);
            int echoes = c.SectionValues.TryGetValue("echo.count", out string? count) && SectionRows.Number(count) is double n and > 0 ? (int)Math.Min(n, 6) : 6;
            double dry = c.SectionValues.TryGetValue("echo.dry", out string? dryText) && SectionRows.Number(dryText) is double d ? Math.Clamp(d, 0, 100) / 100 : 1;
            for (int i = 0; i <= echoes; i++)
            {
                double level = (i == 0 ? 1 : mix / 100.0) * EffectMath.DelayTapGain(feedback, Math.Max(0, i - 1));
                if (i == 0) level = dry;
                dc.DrawLine(i == 0 ? new Pen(EffectPlot.Paint(0x9D, 0x9D, 0x9D), 4) : tap, new Point(30 + (i * 70), 100), new Point(30 + (i * 70), 100 - (level * 86)));
            }

            plot.Label(dc, "dry", new Point(30, 100), 9, TextAlignment.Center);
        });
        return Frame(
            plot,
            Knobs(
                Control(c, live, "time", "Time", 1, 2000, "ms", true, Retime),
                Control(c, live, "feedback", "Feedback", 0, 90, "%", false, plot.Redraw),
                c.HasSections ? null : Control(c, live, "mix", "Mix", 0, 100, "%", false, plot.Redraw)),
            timing);
    }

    private static FrameworkElement Reverb(EffectPanelContext c, Dictionary<string, string> live)
    {
        TextBlock estimate = Note(string.Empty);
        string? roomTime = EffectMath.NectarRoomTime(c.SectionValues) ?? EffectMath.FreeverbRoomTime(c.SectionValues) ?? c.SectionValues.GetValueOrDefault("room.time");
        string rtName = roomTime is null ? "Estimated RT60" : "RT60";
        double Rt() => EffectMath.Rt60(Value(c, live, "size", 50), Value(c, live, "decay", 60), roomTime);
        void Estimate() => estimate.Text = string.Create(CultureInfo.InvariantCulture, $"{rtName}: {Rt():0.0} s");
        Estimate();
        EffectPlot plot = new("Reverb room and decay tail estimate", 520, 130, (dc, plot) =>
        {
            double size = Value(c, live, "size", 50), rt60 = EffectMath.Rt60(size, Value(c, live, "decay", 60), roomTime);
            double width = 40 + (size * 1.6), height = 24 + (size * 0.7);
            dc.DrawRoundedRectangle(EffectPlot.Paint(0x00, 0x7A, 0xCC, 0x30), new Pen(EffectPlot.Paint(0x00, 0x7A, 0xCC), 1), new Rect(110 - (width / 2), 118 - height, width, height), 6, 6);
            dc.DrawLine(new Pen(EffectPlot.Paint(0x6A, 0x6A, 0x70), 1), new Point(220, 118), new Point(510, 118));
            IEnumerable<Point> tail = Enumerable.Range(0, 101).Select(i => i * 6.0 / 100).Select(t => new Point(220 + (t / 6 * 290), 118 - (Math.Pow(10, -3 * t / rt60) * 100)));
            dc.DrawGeometry(null, new Pen(EffectPlot.Paint(0x5F, 0xB3, 0xFF), 2), EffectPlot.Line(tail));
            plot.Label(dc, "0 s", new Point(220, 118), 9);
            plot.Label(dc, "6 s", new Point(510, 118), 9, TextAlignment.Right);
        });
        void Moved()
        {
            plot.Redraw();
            Estimate();
        }

        return Frame(
            plot,
            Knobs(
                c.HasSections ? null : Control(c, live, "size", "Room size", 1, 100, "%", false, Moved),
                c.HasSections ? null : Control(c, live, "decay", "Decay", 0, 95, "%", false, Moved),
                c.HasSections ? null : Control(c, live, "mix", "Mix", 0, 100, "%", false)),
            estimate);
    }

    private static FrameworkElement Distortion(EffectPanelContext c, Dictionary<string, string> live)
    {
        EffectPlot plot = new("Distortion input and output transfer curve", 520, 130, (dc, plot) =>
        {
            Pen grid = new(EffectPlot.Paint(0x3F, 0x3F, 0x46), 1);
            dc.DrawLine(grid, new Point(10, 65), new Point(510, 65));
            dc.DrawLine(grid, new Point(260, 6), new Point(260, 124));
            string mode = live.TryGetValue("mode", out string? m) ? m.Trim().Trim('"') : "soft";
            double drive = Value(c, live, "drive", 12);
            IEnumerable<Point> line = Enumerable.Range(0, 101).Select(i => (i / 50.0) - 1).Select(x => new Point(260 + (x * 250), 65 - (EffectMath.DistortionSample(x, drive, mode) * 58)));
            dc.DrawGeometry(null, new Pen(EffectPlot.Paint(0x5F, 0xB3, 0xFF), 2), EffectPlot.Line(line));
            plot.Label(dc, "in", new Point(510, 66), 9, TextAlignment.Right);
            plot.Label(dc, "out", new Point(264, 4), 9);
        });
        // a saturation model (saturation { model density3 }) has its own knobs in its section; the flat drive, tone, level and mix are not read
        bool model = c.SectionValues.TryGetValue("saturation.model", out string? chosen)
            && chosen.Trim().Trim('"') is "density3" or "purestdrive" or "mackity" or "tube2";
        return Frame(
            plot,
            Knobs(
                model ? null : Control(c, live, "drive", "Drive", 0, 36, "dB", false, plot.Redraw),
                model ? null : Control(c, live, "tone", "Tone", 500, 16000, "Hz", true),
                model ? null : Control(c, live, "level", "Level", -24, 12, "dB", false),
                c.HasSections ? null : Control(c, live, "mix", "Mix", 0, 100, "%", false)),
            Note(model
                ? "The knobs of the model are in its section below; the curve above is the plain distortion."
                : "Mode is in the list below. The transfer curve is an approximation of the effect."));
    }
}
