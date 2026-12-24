using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A rewind of the rewind block: where it stops, how long the scratch lasts and how far it jumps back (seconds), and how it was written.</summary>
/// <param name="At">The stop, seconds from the start of the block.</param>
/// <param name="Scratch">The length of the scratch, seconds.</param>
/// <param name="Back">The jump back, seconds.</param>
/// <param name="Raw">The text it was written as (kept for an event that is not edited, so bars stay bars), or null for a new or edited one.</param>
public sealed record RewindEvent(double At, double Scratch, double Back, string? Raw = null);

/// <summary>
/// The editors of the special effects (plan/native-studio-gaps.md F9, the web's <c>web/app/studio/panels</c> autotune, chop, denoise, rewind and vocoder): drawn from
/// the block's parameters and, after a build, the waveform of the sound that comes in. They write the block's text parameters (events, fixes, key, the noise window)
/// as one change each.
/// </summary>
public static partial class EffectPanels
{
    /// <summary>The roots of a key.</summary>
    public static readonly IReadOnlyList<string> Roots = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    /// <summary>The scales of the autotune and their steps above the root.</summary>
    public static readonly IReadOnlyDictionary<string, int[]> Scales = new Dictionary<string, int[]>(StringComparer.Ordinal)
    {
        ["major"] = [0, 2, 4, 5, 7, 9, 11],
        ["minor"] = [0, 2, 3, 5, 7, 8, 10],
        ["dorian"] = [0, 2, 3, 5, 7, 9, 10],
        ["mixolydian"] = [0, 2, 4, 5, 7, 9, 10],
        ["harmonic-minor"] = [0, 2, 3, 5, 7, 8, 11],
        ["pentatonic"] = [0, 2, 4, 7, 9],
        ["minor-pentatonic"] = [0, 3, 5, 7, 10],
        ["blues"] = [0, 3, 5, 6, 7, 10],
    };

    /// <summary>The pitch classes (0 is C) a key allows: every one for auto and chromatic, else the scale on the root; null when the key cannot be read.</summary>
    public static IReadOnlySet<int>? PitchClasses(string? key)
    {
        string k = (key ?? "auto").Trim().Trim('"');
        if (k is "auto" or "chromatic" or "") return new HashSet<int>(Enumerable.Range(0, 12));
        string[] words = k.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int root = words.Length > 0 ? RootIndex(words[0]) : -1;
        string scale = words.Length > 1 ? words[1] : "major";
        if (root < 0 || !Scales.TryGetValue(scale, out int[]? steps)) return null;
        return new HashSet<int>(steps.Select(s => (root + s) % 12));
    }

    /// <summary>Reads the events of a rewind block ("at 6s scratch 0.5s back 2s; at 4.5 ..."; a bare number is bars); the events in order, or the reason.</summary>
    public static (IReadOnlyList<RewindEvent> Events, string? Error) ParseRewind(string? text, double tempo, double beatsPerBar, ProjectInfo? map = null)
    {
        double barSeconds = beatsPerBar * 60 / (tempo > 0 ? tempo : 120);
        bool changes = SongPlaces.Changes(map);
        List<RewindEvent> events = [];
        foreach (string chunk in (text ?? string.Empty).Trim().Trim('"').Split([';', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(c => c.Trim()).Where(c => c.Length > 0))
        {
            string[] words = chunk.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            double? at = null;
            double scratch = 1, back = 0;
            // as the engine: a stop in bars lies where that bar starts, and a scratch or a jump in bars is as long as the bar the stop lies in
            double bar = barSeconds;
            int stopWord = changes ? Array.FindIndex(words, w => w.Equals("at", StringComparison.OrdinalIgnoreCase)) + 1 : 0;
            double? place = stopWord > 0 && stopWord < words.Length ? Place(words[stopWord], map) : null;
            if (place is { } there)
            {
                int inBar = (int)Math.Floor(SongPlaces.BarsAt(map, Math.Max(0, there)) + 1e-6);
                bar = SongPlaces.SecondsAt(map, inBar + 1) - SongPlaces.SecondsAt(map, inBar);
            }

            for (int i = 0; i < words.Length; i += 2)
            {
                if (i + 1 >= words.Length) return ([], $"'{chunk}' ends after '{words[i]}': give a time after it.");
                double? told = place is not null && i + 1 == stopWord ? place : Seconds(words[i + 1], bar);
                if (told is not double value) return ([], $"'{words[i + 1]}' in '{chunk}' is not a time: write seconds (6s), milliseconds (500ms) or bars (4.5).");
                switch (words[i].ToLowerInvariant())
                {
                    case "at": at = value; break;
                    case "scratch": scratch = value; break;
                    case "back": back = value; break;
                    default: return ([], $"'{words[i]}' in '{chunk}' is not known: use at, scratch and back.");
                }
            }

            if (at is not double stop || stop < 0) return ([], $"'{chunk}' has no 'at' (a time from the start of the block).");
            if (scratch is < 0 or > 30) return ([], $"The scratch of '{chunk}' must last 0 to 30 seconds.");
            events.Add(new RewindEvent(stop, scratch, back, chunk));
        }

        return ([.. events.OrderBy(e => e.At)], null);
    }

    /// <summary>Writes rewind events back: one that was not edited as it was written, the others in seconds.</summary>
    public static string FormatRewind(IEnumerable<RewindEvent> events) => string.Join("; ", (events ?? []).OrderBy(e => e.At).Select(e => e.Raw
        ?? string.Create(CultureInfo.InvariantCulture, $"at {Math.Round(e.At, 2)}s scratch {Math.Round(e.Scratch, 2)}s back {Math.Round(e.Back, 2)}s")));

    /// <summary>The fixes of an autotune block as written, one per entry.</summary>
    public static IReadOnlyList<string> FixesOf(string? text) =>
        [.. (text ?? string.Empty).Trim().Trim('"').Split([';', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(c => c.Trim()).Where(c => c.Length > 0)];

    /// <summary>The edges of the vocoder's bands, log-spaced from low to high (bands + 1 edges).</summary>
    public static IReadOnlyList<double> BandEdges(int bands, double low, double high)
    {
        int n = Math.Clamp(bands, 1, 64);
        double lo = Math.Max(1, low), hi = Math.Max(lo * 1.01, high);
        return [.. Enumerable.Range(0, n + 1).Select(i => lo * Math.Pow(hi / lo, i / (double)n))];
    }

    private static int RootIndex(string word)
    {
        string w = word.Length > 1 && word[1] == 'b' ? word[..1].ToUpperInvariant() + "b" : word.Length > 0 ? char.ToUpperInvariant(word[0]) + word[1..] : word;
        int i = Roots.ToList().IndexOf(w);
        if (i >= 0) return i;
        return w.Length == 2 && w[1] == 'b' && Roots.ToList().IndexOf(w[..1]) is int natural and >= 0 ? (natural + 11) % 12 : -1;
    }

    // a place from the start of the block: bars follow the tempos and meters of the song
    private static double? Place(string word, ProjectInfo? map)
    {
        Match m = TimeWord().Match(word);
        if (!m.Success || m.Groups[2].Value.ToLowerInvariant() is "s" or "ms") return Seconds(word, 1);
        if (!double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double bars) || Math.Abs(bars) > 100_000) return null;
        double at = SongPlaces.SecondsAt(map, 1 + bars);
        return Math.Abs(at) > 600 ? null : at;
    }

    private static double? Seconds(string word, double barSeconds)
    {
        Match m = TimeWord().Match(word);
        if (!m.Success || !double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double n)) return null;
        double s = m.Groups[2].Value.ToLowerInvariant() switch { "s" => n, "ms" => n / 1000, _ => n * barSeconds };
        return Math.Abs(s) > 600 ? null : s;
    }

    [GeneratedRegex("^(-?\\d+(?:\\.\\d+)?)(s|ms|bar|bars)?$", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TimeWord();

    // the waveform of the input across a plot of 520 wide; a note when there is none yet
    private static void Wave(DrawingContext dc, EffectPlot plot, WavePeaks? input, double top, double height)
    {
        double mid = top + (height / 2);
        if (input is null || input.Columns == 0)
        {
            plot.Label(dc, "No input sound", new Point(260, mid - 7), 10, TextAlignment.Center);
            return;
        }

        WavePeaks folded = input.Columns > 500 ? input.Fold(500) : input;
        Pen pen = new(EffectPlot.Paint(0x5F, 0xB3, 0xFF, 0xB0), 1);
        for (int i = 0; i < folded.Columns; i++)
        {
            double x = 10 + (i * 500.0 / folded.Columns);
            dc.DrawLine(pen, new Point(x, mid - (folded.Max[i] * height / 2)), new Point(x, mid - (folded.Min[i] * height / 2)));
        }
    }

    private static double SecondsOfX(double x, WavePeaks? input) => EffectMath.Clamp((x - 10) / 500, 0, 1) * (input?.Seconds ?? 0);

    private static double XOfSeconds(double s, WavePeaks? input) => input is { Seconds: > 0 } w ? 10 + (EffectMath.Clamp(s / w.Seconds, 0, 1) * 500) : 10;

    /// <summary>The length of a scratch dragged by the end of its bracket: at least 50 ms (the web's), at most the 30 s the block reads, to the millisecond.</summary>
    /// <param name="seconds">The dragged length.</param>
    public static double RewindScratch(double seconds) => Math.Round(Math.Clamp(seconds, 0.05, 30), 3);

    /// <summary>The jump back of a rewind whose back handle is dragged to a time: the stop minus that time (negative jumps forward), to the millisecond.</summary>
    /// <param name="at">The stop.</param>
    /// <param name="target">Where the music goes on.</param>
    public static double RewindBack(double at, double target) => Math.Round(at - Math.Max(0, target), 3);

    private static FrameworkElement Rewind(EffectPanelContext c, Dictionary<string, string> live)
    {
        (IReadOnlyList<RewindEvent> parsed, string? error) = ParseRewind(live.GetValueOrDefault("events"), c.Tempo, c.BeatsPerBar, c.Song);
        if (error is not null) return Frame(Note("The rewinds cannot be shown: " + error), Note("Fix the events text in the list below."));
        List<RewindEvent> events = [.. parsed];
        string start = FormatRewind(events);
        WavePeaks? input = c.Input;
        EffectPlot plot = new("The sound that comes in, with a flag at every rewind", 520, 130, (dc, plot) =>
        {
            Wave(dc, plot, input, 10, 100);
            Pen flag = new(EffectPlot.Paint(0x00, 0x7A, 0xCC), 2);
            if (input is not { Seconds: > 0 }) return;   // without the sound there is no time axis: the events are listed under the plot
            foreach (RewindEvent e in events)
            {
                double x = XOfSeconds(e.At, input);
                dc.DrawLine(flag, new Point(x, 6), new Point(x, 112));
                dc.DrawRectangle(EffectPlot.Paint(0x00, 0x7A, 0xCC, 0x40), null, new Rect(x, 112, Math.Max(2, XOfSeconds(e.At + e.Scratch, input) - x), 6));
                plot.Label(dc, string.Create(CultureInfo.InvariantCulture, $"back {Math.Round(e.Back, 2)}s"), new Point(x + 3, 116), 9);
                double landing = XOfSeconds(Math.Max(0, e.At - e.Back), input);   // where the music goes on: the back handle
                dc.DrawLine(new Pen(EffectPlot.Paint(0xFF, 0x9F, 0x4A, 0xC0), 1) { DashStyle = DashStyles.Dash }, new Point(landing, 40), new Point(landing, 80));
                dc.DrawLine(new Pen(EffectPlot.Paint(0xFF, 0x9F, 0x4A, 0x80), 1), new Point(x, 60), new Point(landing, 60));
            }
        });
        plot.PlayX = () => c.PlaySeconds?.Invoke() is { } now && input is { Seconds: > 0 } ? XOfSeconds(now, input) : null;   // F9.1
        void Write()
        {
            string now = FormatRewind(events);
            if (now != start) c.Commit([("events", now)]);
        }

        if (input is { Seconds: > 0 })
        {
            for (int i = 0; i < events.Count; i++)
            {
                int index = i;
                plot.Add(new PlotHandle(
                    $"Rewind {i + 1}",
                    () => new Point(XOfSeconds(events[index].At, input), 10),
                    p => events[index] = events[index] with { At = SecondsOfX(p.X, input), Raw = null },
                    (dx, _) => events[index] = events[index] with { At = Math.Max(0, events[index].At + (dx * 0.05)), Raw = null },
                    Write));
                // F9: the end of the bracket is the length of the scratch, the back handle the place the music jumps back to (the web's bracket and "back" label)
                plot.Add(new PlotHandle(
                    $"Rewind {i + 1} scratch end",
                    () => new Point(XOfSeconds(events[index].At + events[index].Scratch, input), 115),
                    p => events[index] = events[index] with { Scratch = RewindScratch(SecondsOfX(p.X, input) - events[index].At), Raw = null },
                    (dx, _) => events[index] = events[index] with { Scratch = RewindScratch(events[index].Scratch + (dx * 0.05)), Raw = null },
                    Write));
                plot.Add(new PlotHandle(
                    $"Rewind {i + 1} back",
                    () => new Point(XOfSeconds(Math.Max(0, events[index].At - events[index].Back), input), 60),
                    p => events[index] = events[index] with { Back = RewindBack(events[index].At, SecondsOfX(p.X, input)), Raw = null },
                    (dx, _) => events[index] = events[index] with { Back = Math.Round(events[index].Back - (dx * 0.05), 3), Raw = null },
                    Write));
            }

            plot.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount != 2) return;
                double at = SecondsOfX(e.GetPosition(plot).X * plot.BoxWidth / Math.Max(1, plot.ActualWidth), input);
                RewindEvent? near = events.FirstOrDefault(x => Math.Abs(XOfSeconds(x.At, input) - XOfSeconds(at, input)) < 8);
                if (near is not null) events.Remove(near);   // a double-click on a flag takes it away
                else events.Add(new RewindEvent(at, 0.5, 1));
                Write();
                e.Handled = true;
            };
        }

        return Frame(
            plot,
            Knobs(
                Control(c, live, "fade", "Fade", 0, 50, "ms", false),
                Control(c, live, "hardness", "Hardness", 0, 100, "%", false),
                Control(c, live, "blend", "Blend", 0, 500, "ms", false),
                Control(c, live, "brake", "Brake", 0, 2000, "ms", false)),
            Note(input is null
                ? "Build the song to place rewinds on the sound. Now: " + (events.Count == 0 ? "no rewinds." : FormatRewind(events))
                : "Double-click the wave to add a rewind, double-click a flag to take it away, drag a flag to move the stop, the end of its bracket for the scratch"
                    + " and the orange handle for where it jumps back to. Sound, curve and end are in the list below."));
    }

    private static FrameworkElement Denoise(EffectPanelContext c, Dictionary<string, string> live)
    {
        WavePeaks? input = c.Input;
        double from = Value(c, live, "learn_from", 0), length = Value(c, live, "learn", 0.5);
        bool marked = live.TryGetValue("noise", out string? noise) && noise.Trim().Trim('"') == "start";
        double dragFrom = from, dragTo = from + length;
        EffectPlot plot = new("The sound that comes in: drag over the part that is only noise", 520, 120, (dc, plot) =>
        {
            if (marked || dragTo > dragFrom)
            {
                double x0 = XOfSeconds(Math.Min(dragFrom, dragTo), input), x1 = XOfSeconds(Math.Max(dragFrom, dragTo), input);
                dc.DrawRectangle(EffectPlot.Paint(0xF4, 0x87, 0x71, 0x40), new Pen(EffectPlot.Paint(0xF4, 0x87, 0x71), 1), new Rect(x0, 6, Math.Max(1, x1 - x0), 108));
            }

            Wave(dc, plot, input, 10, 100);
        });
        plot.PlayX = () => c.PlaySeconds?.Invoke() is { } now && input is { Seconds: > 0 } ? XOfSeconds(now, input) : null;   // F9.1
        TextBlock readout = Note(marked
            ? string.Create(CultureInfo.InvariantCulture, $"Noise: {from:0.##} s to {from + length:0.##} s")
            : "Noise: learned from the quietest part (auto). Drag over the wave to mark it yourself.");
        AutomationProperties.SetName(readout, "Denoise readout");
        if (input is { Seconds: > 0 })
        {
            bool dragging = false;
            plot.MouseLeftButtonDown += (_, e) =>
            {
                dragging = plot.CaptureMouse();
                dragFrom = dragTo = SecondsOfX(e.GetPosition(plot).X * plot.BoxWidth / Math.Max(1, plot.ActualWidth), input);
                e.Handled = true;
            };
            plot.MouseMove += (_, e) =>
            {
                if (!dragging) return;
                dragTo = SecondsOfX(e.GetPosition(plot).X * plot.BoxWidth / Math.Max(1, plot.ActualWidth), input);
                plot.Redraw();
            };
            plot.MouseLeftButtonUp += (_, _) =>
            {
                if (!dragging) return;
                dragging = false;
                plot.ReleaseMouseCapture();
                double a = Math.Min(dragFrom, dragTo), span = EffectMath.Clamp(Math.Abs(dragTo - dragFrom), 0.1, 10);
                if (Math.Abs(dragTo - dragFrom) < 0.02) return;   // a click is no window
                c.Commit(NoiseWindow(a, span));
            };
        }

        return Frame(
            plot,
            readout,
            Knobs(Control(c, live, "reduction", "Reduction", 0, 40, "dB", false), Control(c, live, "sensitivity", "Sensitivity", 0, 100, "%", false)),
            Note("Optimize (speed or memory) is in the list below; it never changes the sound."));
    }

    /// <summary>The parameters that mark a noise window of the denoise block (start and length in seconds), as one change.</summary>
    public static IReadOnlyList<(string Name, string Value)> NoiseWindow(double from, double length) =>
    [
        ("noise", "start"),
        ("learn_from", Written(Math.Max(0, from), 2, "s")),
        ("learn", Written(EffectMath.Clamp(length, 0.1, 10), 2, "s")),
    ];

    private static FrameworkElement Vocoder(EffectPanelContext c, Dictionary<string, string> live)
    {
        EffectPlot plot = new("The bands of the vocoder: the voice above, the carrier below", 520, 120, (dc, plot) =>
        {
            int bands = (int)Math.Round(Value(c, live, "bands", 20));
            double low = Value(c, live, "low", 120), high = Value(c, live, "high", 7500), shift = Value(c, live, "shift", 0), width = Value(c, live, "width", 140) / 100;
            IReadOnlyList<double> edges = BandEdges(bands, low, high);
            double ratio = Math.Pow(2, shift / 12);
            for (int i = 0; i < bands; i++)
            {
                double x0 = XOfHz(edges[i]), x1 = XOfHz(edges[i + 1]);
                dc.DrawRectangle(EffectPlot.Paint(0x5F, 0xB3, 0xFF, 0x70), null, new Rect(x0 + 0.5, 12, Math.Max(1, x1 - x0 - 1), 40));
                double centre = Math.Sqrt(edges[i] * edges[i + 1]) * ratio, half = Math.Pow(edges[i + 1] / edges[i], width / 2);
                double c0 = XOfHz(centre / half), c1 = XOfHz(centre * half);
                dc.DrawRectangle(EffectPlot.Paint(0x00, 0x7A, 0xCC, 0x70), null, new Rect(c0 + 0.5, 66, Math.Max(1, c1 - c0 - 1), 40));
            }

            plot.Label(dc, "voice", new Point(FreqLeft, 0), 9);
            plot.Label(dc, "carrier", new Point(FreqLeft, 54), 9);
            foreach (int hz in new[] { 100, 1000, 10000 }) plot.Label(dc, hz >= 1000 ? $"{hz / 1000}k" : "100", new Point(XOfHz(hz), 107), 9, TextAlignment.Center);
        });
        return Frame(
            plot,
            Knobs(
                Control(c, live, "bands", "Bands", 4, 40, string.Empty, false, plot.Redraw),
                Control(c, live, "low", "Low", 40, 2000, "Hz", true, plot.Redraw),
                Control(c, live, "high", "High", 1000, 16000, "Hz", true, plot.Redraw),
                Control(c, live, "attack", "Attack", 0.1, 100, "ms", true),
                Control(c, live, "release", "Release", 1, 1000, "ms", true),
                Control(c, live, "width", "Width", 50, 300, "%", false, plot.Redraw),
                Control(c, live, "sibilance", "Sibilance", 0, 100, "%", false),
                Control(c, live, "shift", "Shift", -24, 24, "st", false, plot.Redraw),
                Control(c, live, "mix", "Mix", 0, 100, "%", false),
                Control(c, live, "gain", "Gain", -36, 12, "dB", false)));
    }

    private static FrameworkElement Autotune(EffectPanelContext c, Dictionary<string, string> live)
    {
        string key = live.TryGetValue("key", out string? k) ? k.Trim().Trim('"') : "auto";
        IReadOnlySet<int> allowed = PitchClasses(key) ?? new HashSet<int>();
        string[] words = key.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        ComboBox root = new() { ItemsSource = (string[])["auto", "chromatic", .. Roots], MinWidth = 90, Margin = new Thickness(0, 0, 6, 0) };
        root.SelectedItem = words.Length == 0 ? "auto" : words[0] is "auto" or "chromatic" ? words[0] : Roots.FirstOrDefault(r => RootIndex(words[0]) == Roots.ToList().IndexOf(r));
        ComboBox scale = new() { ItemsSource = Scales.Keys.ToArray(), MinWidth = 130, IsEnabled = root.SelectedItem is string r0 && r0 is not ("auto" or "chromatic") };
        scale.SelectedItem = words.Length > 1 && Scales.ContainsKey(words[1]) ? words[1] : "major";
        AutomationProperties.SetName(root, "Key root");
        AutomationProperties.SetName(scale, "Key scale");
        void WriteKey()
        {
            string next = root.SelectedItem is string r && r is "auto" or "chromatic" ? r : $"{root.SelectedItem} {scale.SelectedItem}";
            if (next != key) c.Commit([("key", next)]);   // bare, as the web writes it ("A minor")
        }

        root.SelectionChanged += (_, _) => WriteKey();
        scale.SelectionChanged += (_, _) => WriteKey();
        UniformGrid strip = new() { Rows = 1, Columns = 12, Height = 22, Margin = new Thickness(0, 4, 0, 4) };
        AutomationProperties.SetName(strip, "Notes of the key");
        for (int pc = 0; pc < 12; pc++)
        {
            bool on = allowed.Contains(pc);
            Border cell = new()
            {
                Margin = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                Background = on ? EffectPlot.Paint(0x00, 0x7A, 0xCC) : EffectPlot.Paint(0x2D, 0x2D, 0x30),
                Child = new TextBlock
                {
                    Text = Roots[pc],
                    FontSize = 9,
                    Foreground = EffectPlot.Paint(0xF1, 0xF1, 0xF1),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            AutomationProperties.SetName(cell, Roots[pc] + (on ? " in the key" : " not in the key"));
            strip.Children.Add(cell);
        }

        StackPanel fixes = new() { Margin = new Thickness(0, 4, 0, 0) };
        IReadOnlyList<string> written = FixesOf(live.GetValueOrDefault("fixes"));
        fixes.Children.Add(Note(written.Count == 0 ? "No fixes: every note is pulled to the key." : "Fixes (a time span and the note it sings there):"));
        for (int i = 0; i < written.Count; i++)
        {
            int index = i;
            DockPanel line = new();
            Button remove = new() { Content = "✕", Padding = new Thickness(4, 0, 4, 0), ToolTip = "Take this fix away" };
            AutomationProperties.SetName(remove, $"Remove fix {i + 1}");
            remove.Click += (_, _) =>
            {
                string next = string.Join("; ", written.Where((_, xi) => xi != index));
                c.Commit([("fixes", next.Length == 0 ? "\"\"" : next)]);   // bare, as the web writes it
            };
            DockPanel.SetDock(remove, Dock.Right);
            line.Children.Add(remove);
            line.Children.Add(new TextBlock { Text = written[i], Foreground = EffectPlot.Paint(0xF1, 0xF1, 0xF1), VerticalAlignment = VerticalAlignment.Center });
            fixes.Children.Add(line);
        }

        WrapPanel keyLine = new();
        keyLine.Children.Add(root);
        keyLine.Children.Add(scale);
        return Frame(
            keyLine,
            strip,
            Knobs(
                Control(c, live, "speed", "Speed", 0, 1000, "ms", false),
                Control(c, live, "amount", "Amount", 0, 100, "%", false),
                Control(c, live, "humanize", "Humanize", 0, 100, "%", false)),
            fixes,
            PitchLine(c, written));
    }

    /// <summary>A fix drawn on the pitch line (F9): a span in seconds and the note it sings, as the web's formatFixes writes it.</summary>
    /// <param name="from">The start in seconds.</param>
    /// <param name="to">The end in seconds.</param>
    /// <param name="note">The MIDI note, or null to leave that part alone.</param>
    public static string FixText(double from, double to, int? note)
    {
        double a = Math.Round(Math.Min(from, to), 2), b = Math.Round(Math.Max(from, to), 2);
        if (b <= a) b = a + 0.05;
        string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        return $"{F(a)}s-{F(b)}s {(note is int n ? Ample.Audio.Engine.AutotuneFixes.Name(n) : "off")}";
    }

    /// <summary>The fixes with one more drawn (in the order of their start, the others as they were written).</summary>
    /// <param name="written">The fixes as written.</param>
    /// <param name="added">The new one.</param>
    public static string WithFix(IReadOnlyList<string> written, string added) => string.Join("; ", (written ?? []).Append(added));

    // F9: the sung pitch of the input (detected as the engine's autotune does) as a line over the notes, the fixes as bands; a drag over the line draws a fix of the note
    // under the pointer, Shift+drag a part that is left alone
    private static FrameworkElement PitchLine(EffectPanelContext c, IReadOnlyList<string> written)
    {
        StackPanel host = new();
        if (c.InputAudio is not { } input)
        {
            host.Children.Add(Note("No sung pitch"));
            return host;
        }

        Button show = new() { Content = "Show the sung pitch", Padding = new Thickness(6, 1, 6, 1), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 2) };
        AutomationProperties.SetName(show, "Show the sung pitch");
        TextBlock status = Note("The pitch of the input is worked out when you ask (it builds the input when needed).");
        show.Click += async (_, _) =>
        {
            show.IsEnabled = false;
            status.Text = "Analyzing…";
            (short[] Mono, int Rate)? audio = await input().ConfigureAwait(true);
            if (audio is not { } a || a.Mono.Length == 0)
            {
                status.Text = "No input: build the song first";
                show.IsEnabled = true;
                return;
            }

            // legacy (#2707): the panel draws the pitch that is sung; the build detects again with the block's own maths
            Ample.Audio.Engine.Autotune.Track track = await Task.Run(() => Ample.Audio.Engine.Autotune.Detect(a.Mono, a.Rate, Ample.Audio.Engine.SampleMath.Legacy)).ConfigureAwait(true);
            double seconds = a.Mono.Length / (double)a.Rate;
            double hopSeconds = track.Hop / (double)a.Rate;
            double[] sung = [.. track.Midi.Where(m => m > 0 && double.IsFinite(m))];
            double low = sung.Length > 0 ? Math.Floor(sung.Min()) - 2 : 48, high = sung.Length > 0 ? Math.Ceiling(sung.Max()) + 2 : 72;
            List<(double From, double To, int? Note)> drawn = [];
            foreach (string f in written)
            {
                string[] words = f.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                string[] span = words.Length > 0 ? words[0].Split('-', 2) : [];
                if (span.Length == 2 && span[0].EndsWith('s') && span[1].EndsWith('s')
                    && double.TryParse(span[0].TrimEnd('s'), NumberStyles.Float, CultureInfo.InvariantCulture, out double fa)
                    && double.TryParse(span[1].TrimEnd('s'), NumberStyles.Float, CultureInfo.InvariantCulture, out double fb))
                {
                    drawn.Add((fa, fb, words.Length > 1 ? Ample.Audio.Engine.AutotuneFixes.Note(words[1]) : null));
                }
            }

            double XOf(double s) => 10 + (Math.Clamp(s / seconds, 0, 1) * 500);
            double YOf(double m) => 10 + ((1 - ((Math.Clamp(m, low, high) - low) / Math.Max(1, high - low))) * 150);
            double? dragFrom = null, dragTo = null;
            EffectPlot plot = new("The sung pitch and the fixes", 520, 170, (dc, plot) =>
            {
                Pen grid = new(EffectPlot.Paint(0x3F, 0x3F, 0x46), 1);
                for (int n = (int)low; n <= (int)high; n++)
                {
                    if (n % 12 != 0) continue;
                    dc.DrawLine(grid, new Point(10, YOf(n)), new Point(510, YOf(n)));
                    plot.Label(dc, Ample.Audio.Engine.AutotuneFixes.Name(n), new Point(12, YOf(n) - 11), 9);
                }

                foreach ((double f0, double f1, int? note) in drawn)
                {
                    Brush band = note is null ? EffectPlot.Paint(0xA0, 0xA0, 0xA0, 0x30) : EffectPlot.Paint(0xE5, 0x53, 0x4B, 0x30);
                    dc.DrawRectangle(band, null, new Rect(XOf(f0), 10, Math.Max(2, XOf(f1) - XOf(f0)), 150));
                    if (note is int nn) dc.DrawLine(new Pen(EffectPlot.Paint(0xE5, 0x53, 0x4B), 2), new Point(XOf(f0), YOf(nn)), new Point(XOf(f1), YOf(nn)));
                }

                Pen line = new(EffectPlot.Paint(0x5F, 0xB3, 0xFF), 1.2);
                Point? last = null;
                for (int i = 0; i < track.Midi.Length; i++)
                {
                    double m = track.Midi[i];
                    if (!(m > 0) || !double.IsFinite(m)) { last = null; continue; }
                    Point here = new(XOf(i * hopSeconds), YOf(m));
                    if (last is { } p) dc.DrawLine(line, p, here);
                    last = here;
                }

                if (dragFrom is double d0 && dragTo is double d1)
                {
                    dc.DrawRectangle(EffectPlot.Paint(0xFF, 0xFF, 0xFF, 0x20), null, new Rect(XOf(Math.Min(d0, d1)), 10, Math.Abs(XOf(d1) - XOf(d0)), 150));
                }
            });
            double TimeAt(Point at) => Math.Clamp(((at.X * plot.BoxWidth / Math.Max(1, plot.ActualWidth)) - 10) / 500, 0, 1) * seconds;
            double NoteAt(Point at) => low + ((1 - ((((at.Y * plot.BoxHeight / Math.Max(1, plot.ActualHeight)) - 10) / 150))) * (high - low));
            Point start = default;
            plot.MouseLeftButtonDown += (_, e) =>
            {
                start = e.GetPosition(plot);
                dragFrom = TimeAt(start);
                dragTo = dragFrom;
                plot.CaptureMouse();
                e.Handled = true;
            };
            plot.MouseMove += (_, e) =>
            {
                if (dragFrom is null || !plot.IsMouseCaptured) return;
                dragTo = TimeAt(e.GetPosition(plot));
                plot.Redraw();
            };
            plot.MouseLeftButtonUp += (_, e) =>
            {
                if (dragFrom is not double from) return;
                plot.ReleaseMouseCapture();
                double to = TimeAt(e.GetPosition(plot));
                dragFrom = null;
                dragTo = null;
                if (Math.Abs(to - from) < 0.05) { plot.Redraw(); return; }
                bool leave = System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Shift);
                int? note = leave ? null : (int)Math.Round(NoteAt(start));
                c.Commit([("fixes", WithFix(written, FixText(from, to, note)))]);
            };
            host.Children.Remove(show);
            host.Children.Insert(0, plot);
            status.Text = $"{sung.Length} pitched frames over {seconds.ToString("0.0", CultureInfo.InvariantCulture)} s. "
                + "Drag over the line to draw a fix of the note under the pointer; Shift+drag leaves a part alone.";
        };
        host.Children.Add(show);
        host.Children.Add(status);
        return host;
    }

    // F9: the slices on the input wave (a click adds a cut, a right-click takes the nearest away, "Find the words" goes back to auto), the pattern as a field and as
    // steps (a click cycles the slice of a step, Shift+click its repeat), and the knobs. The cuts are seconds from the start of the block, as the template says.
    private static FrameworkElement Chop(EffectPanelContext c, Dictionary<string, string> live)
    {
        WavePeaks? input = c.Input;
        IReadOnlyList<double>? cuts = ChopSteps.Cuts(live.GetValueOrDefault("slices", "auto"));
        int sliceCount = cuts?.Count ?? 64;   // auto: the block finds the words, the native Studio does not know how many; a step up to 64 is allowed
        string pattern = live.TryGetValue("pattern", out string? p) ? p.Trim().Trim('"') : string.Empty;
        EffectPlot plot = new("The sound that comes in, with its slices", 520, 120, (dc, plot) =>
        {
            Wave(dc, plot, input, 10, 100);
            Pen cut = new(EffectPlot.Paint(0x00, 0x7A, 0xCC), 1.5);
            for (int i = 0; i < (cuts?.Count ?? 0); i++)
            {
                double x = XOfSeconds(cuts![i], input);
                dc.DrawLine(cut, new Point(x, 6), new Point(x, 114));
                plot.Label(dc, (i + 1).ToString(CultureInfo.InvariantCulture), new Point(x + 2, 4), 9);
            }
        });
        plot.PlayX = () => c.PlaySeconds?.Invoke() is { } now && input is { Seconds: > 0 } ? XOfSeconds(now, input) : null;   // F9.1
        if (input is { Seconds: > 0 })
        {
            double TimeAt(Point at) => SecondsOfX(at.X * plot.BoxWidth / Math.Max(1, plot.ActualWidth), input);
            plot.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount != 1) return;
                c.Commit([("slices", ChopSteps.FormatCuts(ChopSteps.AddCut(cuts, TimeAt(e.GetPosition(plot)))))]);
                e.Handled = true;
            };
            plot.MouseRightButtonDown += (_, e) =>
            {
                if (cuts is null || cuts.Count < 2) return;
                c.Commit([("slices", ChopSteps.FormatCuts(ChopSteps.RemoveNearest(cuts, TimeAt(e.GetPosition(plot)))))]);
                e.Handled = true;
            };
        }

        Button auto = new() { Content = "Find the words", Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(0, 2, 6, 2), IsEnabled = cuts is not null };
        auto.ToolTip = "Clear the cuts; detect words from the level";
        AutomationProperties.SetName(auto, "Find the words");
        auto.Click += (_, _) => c.Commit([("slices", "auto")]);
        (IReadOnlyList<ChopStep> steps, string? problem) = ChopSteps.Parse(pattern, sliceCount);
        if (pattern.Length == 0 && cuts is null) steps = [];   // every slice in order, and how many the block finds is not known here
        TextBlock info = Note(problem ?? (cuts is null
            ? pattern.Length == 0 ? "Slices: found at the words (auto), played in order." : $"Slices: found at the words (auto). {steps.Count} steps."
            : $"{cuts.Count} slice{(cuts.Count == 1 ? string.Empty : "s")} · {steps.Count} steps."));
        TextBox field = new()
        {
            Text = pattern,
            MinWidth = 220,
            Margin = new Thickness(0, 2, 6, 2),
            ToolTip = "Steps: slice number, - rest, 3*2 repeats a slice",
        };
        field.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "Chrome");
        field.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "Text");
        AutomationProperties.SetName(field, "Pattern");
        void CommitPattern()
        {
            string typed = field.Text.Trim();
            if (typed == pattern) return;
            (_, string? error) = ChopSteps.Parse(typed, sliceCount);
            if (error is not null)
            {
                info.Text = error;   // nothing is written until the pattern can be read
                info.Foreground = EffectPlot.Paint(0xF4, 0x87, 0x71);
                return;
            }

            c.Commit([("pattern", typed)]);
        }

        field.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            e.Handled = true;
            CommitPattern();
        };
        field.LostKeyboardFocus += (_, _) => CommitPattern();
        WrapPanel stepRow = new() { Margin = new Thickness(0, 2, 0, 2) };
        AutomationProperties.SetName(stepRow, "The steps of the pattern");
        Brush[] colours = [EffectPlot.Paint(0x4A, 0xD6, 0xFF), EffectPlot.Paint(0xFF, 0x9F, 0x4A), EffectPlot.Paint(0x7B, 0xE0, 0x7B), EffectPlot.Paint(0xFF, 0x6F, 0xA8),
            EffectPlot.Paint(0xC7, 0x9B, 0xFF), EffectPlot.Paint(0xFF, 0xD8, 0x4A)];
        for (int i = 0; i < steps.Count && problem is null; i++)
        {
            int index = i;
            ChopStep step = steps[i];
            Button chip = new()
            {
                Content = step.Slice < 0 ? "–" : (step.Slice + 1).ToString(CultureInfo.InvariantCulture) + (step.Times > 1 ? "×" + step.Times.ToString(CultureInfo.InvariantCulture) : string.Empty),
                MinWidth = 26,
                Margin = new Thickness(0, 0, 3, 0),
                Padding = new Thickness(3, 0, 3, 0),
                Background = step.Slice < 0 ? EffectPlot.Paint(0x2D, 0x2D, 0x30) : colours[step.Slice % colours.Length],
                Foreground = step.Slice < 0 ? EffectPlot.Paint(0x9D, 0x9D, 0x9D) : EffectPlot.Paint(0x1E, 0x1E, 0x1E),
                ToolTip = "Click: next slice; Shift+click: repeat 1 to 4 times",
            };
            AutomationProperties.SetName(chip, $"Step {i + 1}");
            AutomationProperties.SetItemStatus(chip, step.Slice < 0 ? "rest" : $"slice {step.Slice + 1} times {step.Times}");
            chip.Click += (_, _) =>
            {
                bool shift = System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Shift);
                IReadOnlyList<ChopStep> next = shift ? ChopSteps.CycleTimes(steps, index) : ChopSteps.Cycle(steps, index, cuts?.Count ?? Math.Max(steps.Max(s => s.Slice) + 2, 2));
                c.Commit([("pattern", ChopSteps.Format(next))]);
            };
            stepRow.Children.Add(chip);
        }

        Button addStep = new() { Content = "+ step", Padding = new Thickness(4, 0, 4, 0), Margin = new Thickness(0, 0, 3, 0), IsEnabled = problem is null };
        AutomationProperties.SetName(addStep, "Add a step");
        addStep.Click += (_, _) => c.Commit([("pattern", ChopSteps.Format([.. steps, new ChopStep(0, 1)]))]);
        Button removeStep = new() { Content = "- step", Padding = new Thickness(4, 0, 4, 0), IsEnabled = problem is null && steps.Count > 1 };
        AutomationProperties.SetName(removeStep, "Remove the last step");
        removeStep.Click += (_, _) => c.Commit([("pattern", ChopSteps.Format(steps.Take(steps.Count - 1)))]);
        stepRow.Children.Add(addStep);
        stepRow.Children.Add(removeStep);
        WrapPanel patternRow = new();
        patternRow.Children.Add(new TextBlock { Text = "Pattern", Foreground = EffectPlot.Paint(0x9D, 0x9D, 0x9D), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        patternRow.Children.Add(field);
        patternRow.Children.Add(auto);
        return Frame(
            plot,
            Note(input is { Seconds: > 0 } ? "Click the wave to add a cut, right-click to take the nearest away." : "Build the song to place cuts on the sound."),
            patternRow,
            info,
            stepRow,
            Knobs(
                Control(c, live, "sensitivity", "Sensitivity", 0, 100, "%", false),
                Control(c, live, "gap", "Gap", 20, 1000, "ms", true),
                Control(c, live, "step", "Step", 0.0625, 16, string.Empty, true),
                Control(c, live, "gate", "Gate", 5, 100, "%", false),
                Control(c, live, "fit", "Fit", 0, 100, "%", false),
                Control(c, live, "repeat", "Repeat", 1, 64, string.Empty, false)));
    }
}
