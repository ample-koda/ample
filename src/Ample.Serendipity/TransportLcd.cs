using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The three ways the position display counts (owner, 2026-12-08), in the order a click goes through them.</summary>
public static class PositionFormats
{
    /// <summary>Time: 0:12.345.</summary>
    public const string Time = "time";

    /// <summary>Bar and beat: 7:1.</summary>
    public const string Bars = "bars";

    /// <summary>Bar, beat and step (the sixteenth within the beat): 7:1:3.</summary>
    public const string Steps = "steps";

    /// <summary>Gets the formats in click order, with their names and an example.</summary>
    public static IReadOnlyList<(string Value, string Label)> Choices { get; } = [(Time, "Time"), (Bars, "Bar:beat"), (Steps, "Bar:beat:step")];

    /// <summary>Gets the example of each format, shown in the menu of the display.</summary>
    public static IReadOnlyDictionary<string, string> Examples { get; } = new Dictionary<string, string> { [Time] = "0:12.345", [Bars] = "7:1", [Steps] = "7:1:3" };

    /// <summary>A format from a file or a call, held to a known one (time for anything else).</summary>
    /// <param name="value">The value.</param>
    /// <returns>The format.</returns>
    public static string Known(string? value) => value is Bars or Steps ? value : Time;

    /// <summary>The format a click goes to: time, bars, steps, then time again.</summary>
    /// <param name="value">The format now.</param>
    /// <returns>The next one.</returns>
    public static string Next(string value) => Known(value) switch { Time => Bars, Bars => Steps, _ => Time };
}

/// <summary>
/// The position display of the transport bar: a recessed well with the play position in large cyan monospace digits as time (0:12.345), bar:beat (7:1) or
/// bar:beat:step (7:1:3) (a left click goes to the next, a right click opens a menu of the three), and a second line with the mode, the song's tempo
/// and its meter ("min:sec · 120 BPM · 4/4", read-only); the tempo is left out where a <see cref="TempoBox"/> stands beside it. The host calls
/// <see cref="ShowPosition"/> from its frame or data timer; a text changes only when it differs.
/// </summary>
public sealed class TransportLcd : UserControl
{
    /// <summary>The width of the display (room for 1:02:05.500).</summary>
    public const double DisplayWidth = 168;

    private readonly TextBlock position = new() { FontSize = 20 };
    private readonly TextBlock glow = new() { FontSize = 20, Margin = new Thickness(0.5, 0.5, 0, 0), IsHitTestVisible = false };
    private readonly TextBlock sub = new() { FontSize = 11, Padding = new Thickness(0, 0, 0, 1), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock seekLabel = new()
    {
        FontSize = 11,
        FontWeight = FontWeights.SemiBold,
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Bottom,
        Visibility = Visibility.Collapsed,
        IsHitTestVisible = false,
        Padding = new Thickness(0, 0, 0, 1),
    };

    private readonly Grid digitsRow = new();
    private readonly BlockSegments segments = new() { Height = 3, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly PieMark pie = new()
    {
        Width = 9,
        Height = 9,
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Top,
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed,
    };

    private readonly System.Windows.Shapes.Ellipse liveDot = new()
    {
        Width = 7,
        Height = 7,
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top,
        Margin = new Thickness(-9, 11, 0, 0),
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed,
    };

    private readonly System.Windows.Shapes.Ellipse recDot = new()
    {
        Width = 7,
        Height = 7,
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(0, 0, -8, -1),
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed,
    };

    private System.Windows.Threading.DispatcherTimer? blink;
    private bool blinkOn = true;
    private LcdVisual shown = LcdVisual.Plain;
    private string words = string.Empty;
    private bool pressed;
    private bool dragging;
    private double pressX;
    private double pressSeconds;
    private double lastTarget;
    private double seconds;
    private double songTempo = 120;
    private ProjectInfo? map;   // the composition line of a song whose tempo or meter changes, or null
    private int meterTop = 4;
    private int meterBottom = 4;
    private string format = PositionFormats.Time;
    private double seekLength;
    private bool tempoBeside;
    private bool oneLine;
    private bool stacked;
    private IReadOnlyList<BlockCell> shownCells = [];
    private readonly List<TransportLcd> followers = [];

    /// <summary>Initializes a new instance of the <see cref="TransportLcd"/> class.</summary>
    public TransportLcd()
    {
        FontFamily mono = new("Cascadia Mono, Consolas");
        foreach (TextBlock digits in new[] { glow, position })
        {
            digits.FontFamily = mono;
            digits.LineHeight = 20 * 1.25;
            digits.LineStackingStrategy = LineStackingStrategy.MaxHeight;   // the line keeps the full glyph height
        }

        glow.SetResourceReference(TextBlock.ForegroundProperty, "BarDigitsGlow");   // a soft second copy behind the digits instead of a blur effect
        position.SetResourceReference(TextBlock.ForegroundProperty, "BarDigits");
        sub.SetResourceReference(TextBlock.ForegroundProperty, "BarMuted");
        StackPanel lines = new() { VerticalAlignment = VerticalAlignment.Center, Children = { sub } };
        liveDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "BarInfoPulse");
        recDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "BarRecDot");
        liveDot.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Color.FromRgb(0x9F, 0xE7, 0xB4), BlurRadius = 6, ShadowDepth = 0, Opacity = 0.8 };
        seekLabel.SetResourceReference(TextBlock.ForegroundProperty, "BarSeekLabel");
        digitsRow.Children.Add(glow);
        digitsRow.Children.Add(position);
        digitsRow.Children.Add(segments);
        lines.Children.Insert(0, digitsRow);
        Grid inside = new() { Children = { lines, liveDot, pie, recDot, seekLabel } };
        Border face = Well.Around(inside, "BarLcdBack", "BarLcdShade", 6, 5, new Thickness(12, 2, 12, 2));
        face.Width = DisplayWidth;
        face.Cursor = Cursors.Hand;
        Hint.SetText(face, "Drag to seek. Click: next format. Right click: all formats");
        face.ToolTip = Hint.GetText(face);
        face.ToolTipOpening += (_, e) =>
        {
            if (Tip is { } tip) face.ToolTip = tip;
            else e.Handled = true;
        };
        face.MouseLeftButtonDown += (_, e) =>
        {
            pressed = true;
            dragging = false;
            pressX = e.GetPosition(face).X;
            pressSeconds = seconds;
            face.Focusable = true;
            face.Focus();
            face.CaptureMouse();
            e.Handled = true;
        };
        face.MouseMove += (_, e) =>
        {
            if (!pressed) return;
            double dx = e.GetPosition(face).X - pressX;
            if (!dragging && Math.Abs(dx) < SeekPolicy.DragStartPx) return;
            dragging = true;
            lastTarget = SeekPolicy.Target(pressSeconds, dx, SeekLength);
            ShowSeekTarget(lastTarget);
            SeekMoved?.Invoke(lastTarget);
        };
        face.MouseLeftButtonUp += (_, e) =>
        {
            if (!pressed) return;
            bool wasDrag = dragging;
            EndPress(face);
            if (wasDrag) SeekCommitted?.Invoke(lastTarget);
            else Toggle();
            e.Handled = true;
        };
        face.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || !pressed) return;
            bool wasDrag = dragging;
            EndPress(face);
            if (wasDrag) SeekCancelled?.Invoke(pressSeconds);
            e.Handled = true;
        };
        face.LostMouseCapture += (_, _) =>
        {
            if (!pressed) return;
            bool wasDrag = dragging;
            EndPress(face);
            if (wasDrag) SeekCancelled?.Invoke(pressSeconds);
        };
        face.ContextMenu = FormatMenu(face);
        Content = face;
        Focusable = false;
        AutomationProperties.SetName(this, "Position");
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Off);
        Render();
    }

    /// <summary>Shows what the playback is doing: dimmed or amber digits, the pie or the segments, the dots and the words on the sub line.</summary>
    /// <param name="visual">What shows (<see cref="LcdStateRules.Map"/>).</param>
    /// <param name="cells">The state of each block, for the segments.</param>
    public void ShowState(LcdVisual visual, IReadOnlyList<BlockCell> cells)
    {
        segments.Set(cells);
        shownCells = cells;
        foreach (TransportLcd each in followers) each.ShowState(visual, cells);
        if (visual == shown) return;
        shown = visual;
        position.Opacity = glow.Opacity = visual.DigitsOpacity;
        string key = visual.DigitsRed ? "BarRecDot" : visual.DigitsAmber ? "BarInfoBuild" : "BarDigits";
        position.SetResourceReference(TextBlock.ForegroundProperty, key);
        glow.SetResourceReference(TextBlock.ForegroundProperty, visual.DigitsRed || visual.DigitsAmber ? key : "BarDigitsGlow");
        glow.Opacity = visual.DigitsOpacity * (visual.DigitsRed || visual.DigitsAmber ? 0.35 : 1);
        pie.Visibility = visual.Pie is null ? Visibility.Collapsed : Visibility.Visible;
        if (visual.Pie is { } fill) pie.Fill = fill;
        segments.Visibility = visual.Segments ? Visibility.Visible : Visibility.Collapsed;
        liveDot.Visibility = visual.LiveDot ? Visibility.Visible : Visibility.Collapsed;
        recDot.Visibility = visual.RecordDot ? Visibility.Visible : Visibility.Collapsed;
        words = visual.Words;
        bool blinks = SystemParameters.ClientAreaAnimation && (visual.LiveDot || visual.RecordDot || segments.Blinks);
        if (blinks && blink is null)
        {
            blink = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            blink.Tick += (_, _) =>
            {
                blinkOn = !blinkOn;
                liveDot.Opacity = recDot.Opacity = blinkOn ? 1 : 0.25;
                segments.Blink(blinkOn);
            };
            blink.Start();
        }
        else if (!blinks && blink is not null)
        {
            blink.Stop();
            blink = null;
            blinkOn = true;
            liveDot.Opacity = recDot.Opacity = 1;   // steady with reduced motion, and when nothing blinks
            segments.Blink(true);
        }

        Render();
    }

    /// <summary>Shows the target of a drag in the place of the sub line (the digits and the corner marks are never covered); null puts the sub line back.</summary>
    /// <param name="target">The target in seconds, or null.</param>
    public void ShowSeekTarget(double? target)
    {
        if (target is { } seconds)
        {
            seekLabel.Text = "Seek " + FormatTime(seconds);
            seekLabel.Visibility = Visibility.Visible;
            sub.Visibility = oneLine ? Visibility.Collapsed : Visibility.Hidden;   // keeps its room, so nothing moves
            if (oneLine) digitsRow.Visibility = Visibility.Hidden;
        }
        else
        {
            seekLabel.Visibility = Visibility.Collapsed;
            sub.Visibility = oneLine ? Visibility.Collapsed : Visibility.Visible;
            digitsRow.Visibility = Visibility.Visible;
        }
    }

    /// <summary>Gets the label of a drag (for a layout check).</summary>
    public FrameworkElement SeekLabelBox => seekLabel;

    /// <summary>Gets the time digits (for a layout check).</summary>
    public FrameworkElement DigitsBox => position;

    /// <summary>Gets the corner pie (for a layout check).</summary>
    public FrameworkElement PieBox => pie;

    /// <summary>Gets the line under the time (for a layout check).</summary>
    public FrameworkElement SubBox => sub;

    private void EndPress(Border face)
    {
        pressed = false;
        dragging = false;
        ShowSeekTarget(null);
        if (face.IsMouseCaptured) face.ReleaseMouseCapture();
    }

    /// <summary>Gets or sets the length of the song in seconds, the end of a drag (0 when unknown).</summary>
    public double SeekLength
    {
        get => seekLength;
        set
        {
            seekLength = value;
            foreach (TransportLcd each in followers) each.SeekLength = value;
        }
    }

    /// <summary>Gets or sets whether a hint panel shows the hint of this display now; while none does, the hint is its tooltip.</summary>
    internal Func<bool> HintElsewhere { get; set; } = () => false;

    /// <summary>Gets the tooltip of this moment, or null for none.</summary>
    internal string? Tip => HintElsewhere() ? null : Hint.GetText((DependencyObject)Content);

    /// <summary>Gets or sets whether a box beside this display shows the tempo (the bar of the main window), so that the second line does not say it again.</summary>
    public bool TempoBeside
    {
        get => tempoBeside;
        set
        {
            tempoBeside = value;
            ShowSub();
        }
    }

    /// <summary>Gets or sets whether only the digits show, in a smaller size (the compact header of a song window); the target of a drag takes their place.</summary>
    public bool OneLine
    {
        get => oneLine;
        set
        {
            oneLine = value;
            position.FontSize = glow.FontSize = value ? 15 : 20;
            position.LineHeight = glow.LineHeight = position.FontSize * 1.25;
            ((Border)Content).Width = value ? 124 : DisplayWidth;
            ShowSeekTarget(null);
        }
    }

    /// <summary>Gets or sets whether the display is the small one of AMPLE Metal: the time above, the bar and the beat below, both in the colour of the digits.</summary>
    internal bool Stacked
    {
        get => stacked;
        set
        {
            stacked = value;
            if (!value) return;
            Border face = (Border)Content;
            (face.Width, face.Height) = (StudioSizes.TimeDisplay, StudioSizes.Display);
            ((Border)((Grid)face.Child).Children[0]).Padding = new Thickness(8, 0, 4, 0);
            position.FontSize = glow.FontSize = 13;
            position.FontWeight = glow.FontWeight = FontWeights.SemiBold;
            foreach ((TextBlock line, double high) in new[] { (glow, 16.0), (position, 16.0), (sub, 13.0) })
            {
                line.LineHeight = high;
                line.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            }

            glow.Visibility = Visibility.Collapsed;   // a second copy half a pixel aside makes small digits unclear
            sub.Padding = default;
            sub.SetResourceReference(TextBlock.ForegroundProperty, "BarDigits");
            sub.Opacity = 0.85;
            ShowSub();
        }
    }

    /// <summary>Makes another display show what this one shows, until <see cref="Unfollow"/>; a format chosen on one is chosen on both.</summary>
    /// <param name="display">The other display.</param>
    public void Follow(TransportLcd display)
    {
        ArgumentNullException.ThrowIfNull(display);
        followers.Add(display);
        display.FormatChanged += Choose;
        display.Format = format;
        display.SetSong(songTempo, meterTop, meterBottom);
        if (map is { } later) display.SetSong(later);
        display.SeekLength = seekLength;
        display.ShowPosition(seconds);
        if (shown is { } state) display.ShowState(state, shownCells);
    }

    /// <summary>Lets go of a display that followed.</summary>
    /// <param name="display">The other display.</param>
    public void Unfollow(TransportLcd display)
    {
        ArgumentNullException.ThrowIfNull(display);
        followers.Remove(display);
        display.FormatChanged -= Choose;
    }

    /// <summary>Raised while a drag goes, with the target in seconds.</summary>
    public event Action<double>? SeekMoved;

    /// <summary>Raised when a drag ends with the button released, with the target in seconds.</summary>
    public event Action<double>? SeekCommitted;

    /// <summary>Raised when a drag is cancelled (Esc, or the mouse was lost), with the place where it began.</summary>
    public event Action<double>? SeekCancelled;

    /// <summary>Gets the label that shows the target of a drag (visible only while it goes).</summary>
    public string SeekLabelText => seekLabel.Visibility == Visibility.Visible ? seekLabel.Text : string.Empty;

    /// <summary>Raised when a click or the menu chose another format (the host saves <see cref="Format"/>).</summary>
    public event Action<string>? FormatChanged;

    /// <summary>Gets or sets how the position is counted (<see cref="PositionFormats"/>).</summary>
    public string Format
    {
        get => format;
        set
        {
            string known = PositionFormats.Known(value);
            if (format == known) return;
            format = known;
            foreach (TransportLcd each in followers) each.Format = known;
            Render();
        }
    }

    /// <summary>Gets the position text shown now.</summary>
    public string PositionText => position.Text;

    /// <summary>Gets the second line shown now, for example "min:sec · 4/4".</summary>
    public string SubText => sub.Text;

    /// <summary>Formats a time as m:ss.fff (h:mm:ss.fff from an hour on).</summary>
    /// <param name="seconds">The time.</param>
    /// <returns>The text, for example "0:12.345".</returns>
    public static string FormatTime(double seconds)
    {
        long ms = (long)Math.Floor(Math.Max(0, double.IsFinite(seconds) ? seconds : 0) * 1000 + 1e-6);
        long h = ms / 3_600_000, m = ms / 60_000 % 60, s = ms / 1000 % 60, f = ms % 1000;
        return h > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{h}:{m:00}:{s:00}.{f:000}")
            : string.Create(CultureInfo.InvariantCulture, $"{m}:{s:00}.{f:000}");
    }

    /// <summary>
    /// Formats a time as bar:beat at one tempo and meter, both counted from 1. The bar comes from <see cref="PlaylistPreview.BarAt"/> (a bar is
    /// 4 × top / bottom quarter notes); a beat is a note of the meter's bottom number (an eighth in 6/8). A song with later tempos or meters goes by its clock (<see cref="SetSong(ProjectInfo)"/>).
    /// </summary>
    /// <param name="seconds">The time from the song start.</param>
    /// <param name="tempo">Quarter notes a minute.</param>
    /// <param name="top">The top number of the meter.</param>
    /// <param name="bottom">The bottom number of the meter.</param>
    /// <returns>The text, for example "5:3".</returns>
    public static string FormatBars(double seconds, double tempo, int top, int bottom)
    {
        int beats = Math.Max(1, top);
        double quarters = 4.0 * beats / Math.Max(1, bottom);
        return BarsText(PlaylistPreview.BarAt(Math.Max(0, double.IsFinite(seconds) ? seconds : 0), tempo > 0 ? tempo : 120, quarters), beats);
    }

    private static string BarsText(double bar, int beats)
    {
        double whole = Math.Floor(bar + 1e-9);
        int beat = Math.Clamp((int)Math.Floor(((bar - whole) * beats) + 1e-9), 0, beats - 1) + 1;
        return string.Create(CultureInfo.InvariantCulture, $"{(long)whole}:{beat}");
    }

    /// <summary>
    /// Formats a time as bar:beat:step, all counted from 1: the bar and beat of <see cref="FormatBars"/>, and the step, the sixteenth note within the beat
    /// (1 to 4 in 4/4, 1 to 2 in 6/8; a beat shorter than a sixteenth has one step).
    /// </summary>
    /// <param name="seconds">The time from the song start.</param>
    /// <param name="tempo">Quarter notes a minute.</param>
    /// <param name="top">The top number of the meter.</param>
    /// <param name="bottom">The bottom number of the meter.</param>
    /// <returns>The text, for example "7:1:3".</returns>
    public static string FormatSteps(double seconds, double tempo, int top, int bottom)
    {
        int beats = Math.Max(1, top), steps = Math.Max(1, 16 / Math.Max(1, bottom));
        double quarters = 4.0 * beats / Math.Max(1, bottom);
        return StepsText(PlaylistPreview.BarAt(Math.Max(0, double.IsFinite(seconds) ? seconds : 0), tempo > 0 ? tempo : 120, quarters), beats, steps);
    }

    private static string StepsText(double bar, int beats, int steps)
    {
        double whole = Math.Floor(bar + 1e-9), inBeats = (bar - whole) * beats;
        int beat = Math.Clamp((int)Math.Floor(inBeats + 1e-9), 0, beats - 1);
        int step = Math.Clamp((int)Math.Floor(((inBeats - beat) * steps) + 1e-9), 0, steps - 1);
        return string.Create(CultureInfo.InvariantCulture, $"{(long)whole}:{beat + 1}:{step + 1}");
    }

    /// <summary>Formats a time in a format.</summary>
    /// <param name="format">The format (<see cref="PositionFormats"/>).</param>
    /// <param name="seconds">The time from the song start.</param>
    /// <param name="tempo">Quarter notes a minute.</param>
    /// <param name="top">The top number of the meter.</param>
    /// <param name="bottom">The bottom number of the meter.</param>
    /// <returns>The text.</returns>
    public static string FormatIn(string format, double seconds, double tempo, int top, int bottom) => PositionFormats.Known(format) switch
    {
        PositionFormats.Bars => FormatBars(seconds, tempo, top, bottom),
        PositionFormats.Steps => FormatSteps(seconds, tempo, top, bottom),
        _ => FormatTime(seconds),
    };

    /// <summary>Formats a tempo, for example "120 BPM" or "92.5 BPM".</summary>
    /// <param name="tempo">Quarter notes a minute.</param>
    /// <returns>The text.</returns>
    public static string FormatTempo(double tempo) => (tempo > 0 && double.IsFinite(tempo) ? tempo : 120).ToString("0.##", CultureInfo.InvariantCulture) + " BPM";

    /// <summary>Formats a time in a format by the clock of a song: the bar, the beat in the meter of that bar, and the step.</summary>
    /// <param name="format">The format (<see cref="PositionFormats"/>).</param>
    /// <param name="seconds">The time from the song start.</param>
    /// <param name="project">The composition line.</param>
    /// <returns>The text.</returns>
    public static string FormatIn(string format, double seconds, ProjectInfo project)
    {
        string known = PositionFormats.Known(format);
        if (known == PositionFormats.Time) return FormatTime(seconds);
        double bar = SongPlaces.BarsAt(project, Math.Max(0, double.IsFinite(seconds) ? seconds : 0));
        (int top, int bottom) = SongPlaces.MeterAt(project, (int)Math.Floor(bar + 1e-9));
        return known == PositionFormats.Bars ? BarsText(bar, top) : StepsText(bar, top, Math.Max(1, 16 / Math.Max(1, bottom)));
    }

    /// <summary>Sets the song the display counts in, with its later tempos and meters.</summary>
    /// <param name="project">The composition line.</param>
    public void SetSong(ProjectInfo project)
    {
        ArgumentNullException.ThrowIfNull(project);
        foreach (TransportLcd each in followers) each.SetSong(project);   // each works out the tempo of its own place
        ProjectInfo? next = SongPlaces.Changes(project) ? project : null;
        bool other = !Equals(next, map);
        map = next;
        if (map is null) SetSong(project.Tempo, project.MeterNumerator, project.MeterDenominator);
        if (other) Render();
    }

    /// <summary>Sets the song the display counts in.</summary>
    /// <param name="tempo">Quarter notes a minute.</param>
    /// <param name="top">The top number of the meter.</param>
    /// <param name="bottom">The bottom number of the meter.</param>
    public void SetSong(double tempo, int top = 4, int bottom = 4)
    {
        int newTop = Math.Max(1, top), newBottom = Math.Max(1, bottom);
        if (songTempo == tempo && meterTop == newTop && meterBottom == newBottom) return;
        songTempo = tempo;
        meterTop = newTop;
        meterBottom = newBottom;
        foreach (TransportLcd each in followers) each.SetSong(tempo, top, bottom);
        Render();
    }

    /// <summary>Shows a play position.</summary>
    /// <param name="at">The position in seconds from the song start.</param>
    public void ShowPosition(double at)
    {
        seconds = at;
        foreach (TransportLcd each in followers) each.ShowPosition(at);
        if (map is { } line)
        {
            // the tempo and the meter of the bar that sounds
            double bar = SongPlaces.BarsAt(line, Math.Max(0, double.IsFinite(at) ? at : 0));
            (int top, int bottom) = SongPlaces.MeterAt(line, (int)Math.Floor(bar + 1e-9));
            double now = Math.Round(SongPlaces.TempoAt(line, bar), 1);
            if (now != songTempo || top != meterTop || bottom != meterBottom)
            {
                (songTempo, meterTop, meterBottom) = (now, top, bottom);
                ShowSub();
            }
        }

        string text = map is { } song ? FormatIn(format, at, song) : FormatIn(format, at, songTempo, meterTop, meterBottom);
        SetText(position, text);
        SetText(glow, text);
        if (stacked && words.Length == 0) ShowSub();
    }

    /// <summary>Goes to the next format, as a click does, and raises <see cref="FormatChanged"/>.</summary>
    public void Toggle() => Choose(PositionFormats.Next(format));

    /// <summary>Chooses a format, as the menu does, and raises <see cref="FormatChanged"/> when it changed.</summary>
    /// <param name="value">The format.</param>
    public void Choose(string value)
    {
        string was = format;
        Format = value;
        if (format != was) FormatChanged?.Invoke(format);
    }

    /// <summary>Takes the choice from the settings and writes every click back to them.</summary>
    /// <param name="appearance">The appearance settings.</param>
    /// <param name="save">Saves the settings (none in a picture run or a test).</param>
    public void UseSetting(AppearanceSettings appearance, Action? save)
    {
        ArgumentNullException.ThrowIfNull(appearance);
        Format = appearance.PositionFormat;
        FormatChanged += chosen =>
        {
            appearance.PositionFormat = chosen;
            save?.Invoke();
        };
    }

    /// <summary>Puts any text in the position field (the pictures check that glyphs are drawn whole).</summary>
    /// <param name="text">The text.</param>
    internal void ShowRawForTests(string text) => position.Text = glow.Text = text;

    private static void SetText(TextBlock block, string text)
    {
        if (!string.Equals(block.Text, text, StringComparison.Ordinal)) block.Text = text;
    }

    private void Render()
    {
        ShowPosition(seconds);
        ShowSub();
        if (Content is Border { ContextMenu: { } menu }) SyncMenu(menu);
    }

    private void ShowSub()
    {
        if (stacked)
        {
            // the time and the place in bars, whichever of the two is the large one
            string other = format == PositionFormats.Time ? PositionFormats.Bars : PositionFormats.Time;
            SetText(sub, words.Length > 0 ? words : map is { } song ? FormatIn(other, seconds, song) : FormatIn(other, seconds, songTempo, meterTop, meterBottom));
            return;
        }

        string unit = format switch { PositionFormats.Bars => "bar:beat", PositionFormats.Steps => "bar:beat:step", _ => "min:sec" };
        SetText(sub, words.Length > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{words} · {FormatTempo(songTempo)}")
            : tempoBeside ? string.Create(CultureInfo.InvariantCulture, $"{unit} · {meterTop}/{meterBottom}")
            : string.Create(CultureInfo.InvariantCulture, $"{unit} · {FormatTempo(songTempo)} · {meterTop}/{meterBottom}"));
    }

    // the menu of the right click: the three formats, a dot on the one in use, an example in the digits' colour on the right
    private ContextMenu FormatMenu(Border face)
    {
        ContextMenu menu = new();
        foreach ((string value, string label) in PositionFormats.Choices)
        {
            MenuItem item = new() { Header = label, Tag = value, InputGestureText = PositionFormats.Examples[value], IsCheckable = true };
            item.Click += (_, _) => Choose(value);
            menu.Items.Add(item);
        }

        menu.Resources["MenuMarkText"] = "\u25CF";   // a dot, not a check
        menu.Resources["MenuGestureText"] = TryFindResource("BarDigits") ?? Brushes.Cyan;
        menu.Resources["MenuGestureFont"] = new FontFamily("Cascadia Mono, Consolas");
        menu.Opened += (_, _) => SyncMenu(menu);
        face.ContextMenuOpening += (_, e) =>
        {
            // the menu is opened here, by the popup rule; left to WPF it opens at the pointer, which can lie over the display
            e.Handled = true;
            OpenMenu(menu);
        };
        return menu;
    }

    /// <summary>
    /// Where the menu of the right click goes: the rule of every popup (<see cref="TipCallers.DisplayMenu"/>): under the display when it fits, else above
    /// it, else on the side with more room, capped (the menu scrolls); never over the display. Its left edge is the display's.
    /// </summary>
    /// <param name="display">The display's box.</param>
    /// <param name="size">The size the menu wants.</param>
    /// <param name="room">The work area of the screen, in the same coordinates.</param>
    /// <returns>The left, the top and the height.</returns>
    internal static (double Left, double Top, double Height) MenuPlace(Rect display, Size size, Rect room)
    {
        TipPlace place = TipCallers.DisplayMenu(size.Width, size.Height, display.Top, display.Bottom, new TipBox(display.Left, display.Top, display.Right, display.Bottom),
            new TipBox(room.Left, room.Top, room.Right, room.Bottom));
        return (place.Left, place.Top, place.MaxHeight ?? size.Height);
    }

    /// <summary>
    /// Opens the menu by <see cref="MenuPlace"/>: the place is worked out when the popup opens, from its real size and the work area of the screen the
    /// display is on (<see cref="System.Windows.Controls.Primitives.PlacementMode.Custom"/>), so WPF does not move it; a menu taller than both sides is
    /// capped first and scrolls.
    /// </summary>
    /// <param name="menu">The menu.</param>
    internal void OpenMenu(ContextMenu menu)
    {
        ArgumentNullException.ThrowIfNull(menu);
        if (Content is not FrameworkElement face || PresentationSource.FromVisual(face) is null) return;
        menu.ClearValue(MaxHeightProperty);
        Rect display = new(0, 0, face.ActualWidth, face.ActualHeight);
        Rect room = CodeEditor.WorkAreaInView(face, new Point(display.Width / 2, display.Height / 2));
        menu.ApplyTemplate();
        menu.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        (_, _, double height) = MenuPlace(display, menu.DesiredSize, room);
        if (height < menu.DesiredSize.Height) menu.MaxHeight = height;
        menu.PlacementTarget = face;
        menu.HorizontalOffset = 0;
        menu.VerticalOffset = 0;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Custom;
        menu.CustomPopupPlacementCallback = (popup, target, offset) =>
        {
            // the sizes come in device pixels; the rule works in the display's units
            double sx = display.Width > 0 ? target.Width / display.Width : 1, sy = display.Height > 0 ? target.Height / display.Height : 1;
            Rect now = CodeEditor.WorkAreaInView(face, new Point(display.Width / 2, display.Height / 2));
            (double left, double top, _) = MenuPlace(display, new Size(popup.Width / sx, popup.Height / sy), now);
            return [new System.Windows.Controls.Primitives.CustomPopupPlacement(new Point(left * sx, top * sy), System.Windows.Controls.Primitives.PopupPrimaryAxis.None)];
        };
        menu.IsOpen = true;
    }

    private void SyncMenu(ContextMenu menu)
    {
        foreach (MenuItem item in menu.Items.OfType<MenuItem>()) item.IsChecked = (string)item.Tag == format;
    }

    /// <summary>Gets the menu of the right click (for a test).</summary>
    internal ContextMenu? Menu => (Content as Border)?.ContextMenu;
}
