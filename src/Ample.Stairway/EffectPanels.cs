using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Stairway;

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
    /// <summary>Gets the waveform of the sound that comes in (the upstream block of the last build), or null before a build.</summary>
    public WavePeaks? Input { get; init; }

    /// <summary>
    /// Gets what hears a value while a knob turns (F4: the live chain of Fuse or Pulse takes it at once, <c>FuseChainHost.Preview</c>): the parameter and the
    /// value as it would be written; false when the block does not run live now. Null: nothing is heard before the change is written.
    /// </summary>
    public Func<string, string, bool>? Audition { get; init; }

    /// <summary>Gets the live meter of the block in the chain that plays (<c>FuseChainHost.Meter</c>), asked again while the panel is shown; null for no meter row.</summary>
    public Func<Playback.BlockMeter?>? LiveMeter { get; init; }

    /// <summary>Gets what starts the live chain of the block (Listen), or null.</summary>
    public Action? GoLive { get; init; }

    /// <summary>Gets what gives the sound that comes in as mono samples and its rate (F9: the sung pitch of the autotune), building the input when needed; null for none.</summary>
    public Func<Task<(short[] Mono, int Rate)?>>? InputAudio { get; init; }

    /// <summary>Gets what plays the block on its own (built when needed; again: stop), for the play bar of the special panels (F9), or null.</summary>
    public Action? PlayBlock { get; init; }

    /// <summary>Gets the name of the block (drafts a panel keeps while it is drawn again, I13), or null.</summary>
    public string? Block { get; init; }

    /// <summary>
    /// Gets the hook for the live spectrum of the block (F4; Fuse and Pulse have none yet, so this is null and the panel says so): the magnitudes in dB of bands from
    /// 20 Hz to 20 kHz on a log scale, or null while the block does not run live.
    /// </summary>
    public Func<IReadOnlyList<double>?>? LiveSpectrum { get; init; }

    /// <summary>Gets the hook for the true gain reduction of a compressor or duck in the live chain (F4), in dB, or null to fall back on in minus out.</summary>
    public Func<double?>? LiveReduction { get; init; }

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
        "eq", "peq", "filter", "compressor", "duck", "delay", "reverb", "distortion",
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

        if (context.PlayBlock is { } play && context.Type is "autotune" or "chop" or "denoise" or "rewind" or "vocoder")
        {
            // F9: the play bar of a special panel: the block on its own as it is built, and Live through the live chain when it can run live
            WrapPanel bar = new() { Margin = new Thickness(6, 4, 6, 0) };
            Button playButton = new()
            {
                Content = "▶ Play the block", Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(0, 0, 6, 0),
                ToolTip = "Builds the block when needed and plays it on its own; again: stop",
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
        withMeter.Children.Add(new LiveMeterStrip(context.LiveMeter, context.GoLive, context.Type is "compressor" or "duck") { Reduction = context.LiveReduction, Spectrum = context.LiveSpectrum });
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

    private static WrapPanel Knobs(params UIElement[] knobs)
    {
        WrapPanel row = new() { Margin = new Thickness(0, 2, 0, 2) };
        foreach (UIElement k in knobs) row.Children.Add(k);
        return row;
    }

    private static TextBlock Note(string text) => new()
    {
        Text = text, Foreground = EffectPlot.Paint(0x9D, 0x9D, 0x9D), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0), FontSize = 11,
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
    private static FrameworkElement Control(EffectPanelContext c, Dictionary<string, string> live, string name, string label, double min, double max, string unit, bool log, Action? moved = null)
    {
        (double lo, double hi, string u, double? step) = Range(c, name, min, max, unit);
        if (live.TryGetValue(name, out string? written) && written.Contains('(', StringComparison.Ordinal))
        {
            TextBlock automated = new() { Text = $"{label}\nautomated", Width = 64, TextAlignment = TextAlignment.Center, Foreground = EffectPlot.Paint(0x9D, 0x9D, 0x9D), FontSize = 10.5 };
            automated.ToolTip = written;
            return automated;
        }

        int decimals = Decimals(c.Type, name, u, lo, step);
        Knob knob = new(label, Value(c, live, name, lo), lo, hi, u, decimals, log);
        knob.Previewed += v =>
        {
            live[name] = Written(v, decimals, u);
            c.Audition?.Invoke(name, live[name]);   // heard at once when the block runs live in the chain that plays
            moved?.Invoke();
        };
        knob.Committed += v => c.Commit([(name, Written(v, decimals, u))]);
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
        EffectPlot plot = FrequencyPlot("Equalizer frequency response, 20 Hz to 20 kHz", hz => EffectMath.EqualizerResponse(hz, live));
        void Band(string gain, string? corner, double lo, double hi)
        {
            double Hz() => corner is null ? Math.Sqrt(Value(c, live, "low_hz", 250) * Value(c, live, "high_hz", 3000)) : Value(c, live, corner, gain == "low" ? 250 : 3000);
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

        Band("low", "low_hz", 40, 2000);
        Band("mid", null, 0, 0);
        Band("high", "high_hz", 1000, 12000);
        return Frame(
            plot,
            Knobs(
                Control(c, live, "low", "Low", -12, 12, "dB", false, plot.Redraw),
                Control(c, live, "mid", "Mid", -12, 12, "dB", false, plot.Redraw),
                Control(c, live, "high", "High", -12, 12, "dB", false, plot.Redraw),
                Control(c, live, "low_hz", "Low corner", 40, 2000, "Hz", true, plot.Redraw),
                Control(c, live, "high_hz", "High corner", 1000, 12000, "Hz", true, plot.Redraw)),
            Note("Drag a band on the curve (up and down for the gain, sideways for its corner) or turn a knob. The curve is a model of the eq."));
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
        EffectPlot plot = FrequencyPlot("Parametric equalizer frequency response, 20 Hz to 20 kHz", hz => EffectMath.PeqResponse(hz, live));
        foreach (int index in EffectMath.PeqBands)
        {
            string hzName = $"band{index}_hz", gainName = $"band{index}_gain";
            var first = EffectMath.BandOf(live, index);
            if (!first.Enabled) continue;
            string start = Written(first.Hz, 0, "Hz") + "|" + Written(first.Gain, 2, "dB");
            plot.Add(new PlotHandle(
                $"Band {index}",
                () =>
                {
                    var b = EffectMath.BandOf(live, index);
                    return new Point(XOfHz(b.Hz), YOfDb(EffectMath.IsCut(b.Type) ? 0 : b.Gain));
                },
                p =>
                {
                    live[hzName] = Written(EffectMath.Clamp(HzOfX(p.X), 20, 20000), 0, "Hz");
                    if (!EffectMath.IsCut(first.Type)) live[gainName] = Written(DbOfY(p.Y), 2, "dB");
                },
                (x, y) =>
                {
                    var b = EffectMath.BandOf(live, index);
                    if (x != 0) live[hzName] = Written(EffectMath.Clamp(b.Hz * Math.Pow(2, x / 12.0), 20, 20000), 0, "Hz");
                    if (y != 0 && !EffectMath.IsCut(b.Type)) live[gainName] = Written(EffectMath.Clamp(b.Gain + (y * 0.5), -24, 24), 2, "dB");
                },
                () =>
                {
                    var b = EffectMath.BandOf(live, index);
                    if (Written(b.Hz, 0, "Hz") + "|" + Written(b.Gain, 2, "dB") == start) return;
                    List<(string, string)> changes = [(hzName, Written(b.Hz, 0, "Hz"))];
                    if (!EffectMath.IsCut(b.Type)) changes.Add((gainName, Written(b.Gain, 2, "dB")));
                    c.Commit(changes);
                }));
        }

        return Frame(plot, Note("Six bands: drag a band (a low or high cut moves sideways only). Type, Q and on/off of each band are in the list below."));
    }

    private static FrameworkElement Compressor(EffectPanelContext c, Dictionary<string, string> live)
    {
        static double X(double db) => 36 + ((db + 60) / 60 * 400);
        static double Y(double db) => 200 - ((db + 60) / 60 * 186);
        double Threshold() => Value(c, live, "threshold", -18);
        double Ratio() => Value(c, live, "ratio", 4);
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
            IEnumerable<Point> line = Enumerable.Range(-60, 61).Select(db => new Point(X(db), Y(EffectMath.CompressorOutput(db, Threshold(), Ratio()))));
            dc.DrawGeometry(null, new Pen(EffectPlot.Paint(0x5F, 0xB3, 0xFF), 2), EffectPlot.Line(line));

            // the gain reduction meter at a full-scale input (what the curve takes away at 0 dB in)
            double reduction = -EffectMath.CompressorOutput(0, Threshold(), Ratio());
            Rect well = new(470, 14, 18, 186);
            dc.DrawRectangle(EffectPlot.Paint(0x2D, 0x2D, 0x30), new Pen(EffectPlot.Paint(0x3F, 0x3F, 0x46), 1), well);
            double depth = EffectMath.Clamp(reduction / 40, 0, 1) * well.Height;
            dc.DrawRectangle(EffectPlot.Paint(0xF4, 0x87, 0x71), null, new Rect(well.X + 1, well.Y + 1, well.Width - 2, Math.Max(0, depth - 1)));
            plot.Label(dc, "GR", new Point(479, 0), 9, TextAlignment.Center);
            plot.Label(dc, Knob.Format(reduction, 1), new Point(479, 201), 9, TextAlignment.Center);
            plot.Label(dc, "input dB", new Point(430, 184), 9, TextAlignment.Right);   // inside the lower right corner, clear of the axis numbers
            plot.Label(dc, "output dB", new Point(40, 0), 9);
        });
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
            () => new Point(X(0), Y(EffectMath.CompressorOutput(0, Threshold(), Ratio()))),
            p =>
            {
                double output = EffectMath.Clamp(((200 - p.Y) / 186 * 60) - 60, Threshold(), 0);
                live["ratio"] = Written(EffectMath.Clamp((0 - Threshold()) / Math.Max(0.001, output - Threshold()), 1, 20), 0, string.Empty);
            },
            (x, y) => live["ratio"] = Written(EffectMath.Clamp(Math.Round(Ratio()) - y - x, 1, 20), 0, string.Empty),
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
            Note("Drag the threshold along the curve and the ratio up and down at 0 dB in. GR: the reduction of a full-scale input. The curve is a display model."));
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
            for (int i = 0; i < 7; i++)
            {
                double level = (i == 0 ? 1 : mix / 100.0) * EffectMath.DelayTapGain(feedback, Math.Max(0, i - 1));
                if (i == 0) level = 1;
                dc.DrawLine(i == 0 ? new Pen(EffectPlot.Paint(0x9D, 0x9D, 0x9D), 4) : tap, new Point(30 + (i * 70), 100), new Point(30 + (i * 70), 100 - (level * 86)));
            }

            plot.Label(dc, "dry", new Point(30, 100), 9, TextAlignment.Center);
        });
        return Frame(
            plot,
            Knobs(
                Control(c, live, "time", "Time", 1, 2000, "ms", true, Retime),
                Control(c, live, "feedback", "Feedback", 0, 90, "%", false, plot.Redraw),
                Control(c, live, "mix", "Mix", 0, 100, "%", false, plot.Redraw)),
            timing);
    }

    private static FrameworkElement Reverb(EffectPanelContext c, Dictionary<string, string> live)
    {
        TextBlock estimate = Note(string.Empty);
        void Estimate() => estimate.Text = string.Create(CultureInfo.InvariantCulture, $"Estimated RT60: {EffectMath.EstimatedRt60(Value(c, live, "size", 50), Value(c, live, "decay", 60)):0.0} s");
        Estimate();
        EffectPlot plot = new("Reverb room and decay tail estimate", 520, 130, (dc, plot) =>
        {
            double size = Value(c, live, "size", 50), rt60 = EffectMath.EstimatedRt60(size, Value(c, live, "decay", 60));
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
                Control(c, live, "size", "Room size", 1, 100, "%", false, Moved),
                Control(c, live, "decay", "Decay", 0, 95, "%", false, Moved),
                Control(c, live, "mix", "Mix", 0, 100, "%", false)),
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
        return Frame(
            plot,
            Knobs(
                Control(c, live, "drive", "Drive", 0, 36, "dB", false, plot.Redraw),
                Control(c, live, "tone", "Tone", 500, 16000, "Hz", true),
                Control(c, live, "level", "Level", -24, 12, "dB", false),
                Control(c, live, "mix", "Mix", 0, 100, "%", false)),
            Note("Mode is in the list below. The transfer curve is an approximation of the effect."));
    }
}
