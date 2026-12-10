using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>One note of a notes row of the Sequencer: bar from 1, beat and length in beats, pitch and velocity.</summary>
/// <param name="Bar">The bar, from 1.</param>
/// <param name="Beat">The beat in the bar.</param>
/// <param name="Length">The length in beats.</param>
/// <param name="Pitch">The MIDI pitch.</param>
/// <param name="Velocity">The velocity.</param>
public readonly record struct RowNote(int Bar, double Beat, double Length, int Pitch, int Velocity);

/// <summary>The rules of the roll of a notes row (no window): writing the row text, moving a note, and what lies where.</summary>
public static class RowRoll
{
    /// <summary>The grid of the roll in beats.</summary>
    public const double Grid = 0.5;

    /// <summary>Reads the notes of a row (a formula or drum steps give none).</summary>
    /// <param name="row">The row text.</param>
    /// <returns>The notes in time order.</returns>
    public static List<RowNote> Read(string? row) =>
        [.. SequenceEdits.NotesOf(row).Select(n => new RowNote(n.Bar, n.Beat, n.Length, n.Pitch, n.Velocity)).OrderBy(n => n.Bar).ThenBy(n => n.Beat).ThenBy(n => n.Pitch)];

    /// <summary>Writes notes as the row text (<c>bar:beat:length:pitch:velocity</c> entries); no notes give an empty text, which removes the row.</summary>
    /// <param name="notes">The notes.</param>
    /// <returns>The row text.</returns>
    public static string Write(IEnumerable<RowNote> notes) => string.Join(
        ' ',
        notes.OrderBy(n => n.Bar).ThenBy(n => n.Beat).ThenBy(n => n.Pitch).Select(n => string.Create(
            CultureInfo.InvariantCulture,
            $"{n.Bar}:{Number(n.Beat)}:{Number(n.Length)}:{n.Pitch}:{n.Velocity}")));

    /// <summary>Gives the position of a beat counted from the start of the pattern as a bar and a beat.</summary>
    /// <param name="beat">The beat from the start of the pattern (snapped to the grid).</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <param name="bars">The bars of the pattern.</param>
    /// <returns>The bar (from 1) and the beat, or null outside the pattern.</returns>
    public static (int Bar, double Beat)? Place(double beat, double beatsPerBar, int bars)
    {
        double snapped = Math.Floor(Math.Max(0, beat) / Grid) * Grid;
        int bar = (int)Math.Floor(snapped / beatsPerBar) + 1;
        return bar < 1 || bar > bars ? null : (bar, snapped - ((bar - 1) * beatsPerBar));
    }

    /// <summary>The start of a note in beats from the start of the pattern.</summary>
    /// <param name="note">The note.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The beats.</returns>
    public static double StartOf(RowNote note, double beatsPerBar) => ((note.Bar - 1) * beatsPerBar) + note.Beat;

    private static string Number(double value) => Math.Round(value, 4).ToString("0.####", CultureInfo.InvariantCulture);
}

/// <summary>I1: the roll of a notes row of the Sequencer. Click draws a note, drag moves it, the right edge resizes it, right click removes it; every change is one change of the sequence text.</summary>
public sealed class RowRollWindow : Window
{
    private const int Low = 24, High = 108;
    private const double KeyRow = 11, BeatWidth = 40, KeysWidth = 40;
    private readonly SequencerView owner;
    private readonly string channel;
    private readonly string pattern;
    private readonly RollCanvas canvas;
    private readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private string written;

    internal RowRollWindow(SequencerView owner, string channel, string pattern)
    {
        this.owner = owner;
        this.channel = channel;
        this.pattern = pattern;
        Title = $"Roll - {channel} in {pattern}";
        Width = 900;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Back");
        canvas = new RollCanvas(this);
        ScrollViewer scroll = new() { Content = canvas, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Content = scroll;
        written = owner.RowOf(channel, pattern);
        System.Windows.Automation.AutomationProperties.SetName(this, $"Roll of {channel} in {pattern}");
        // an Undo or an edit of the text changes the row from outside: the roll follows it
        watch.Tick += (_, _) =>
        {
            string now = owner.RowOf(channel, pattern);
            if (now != written) { written = now; canvas.Refresh(); }
        };
        Loaded += (_, _) =>
        {
            watch.Start();
            canvas.Refresh();
            double top = Math.Max(0, canvas.YOf(Math.Min(High, (RowRoll.Read(written).DefaultIfEmpty(new RowNote(1, 0, 1, 66, 100)).Max(n => n.Pitch)) + 6)) - 20);
            scroll.ScrollToVerticalOffset(top);
        };
        Closed += (_, _) => watch.Stop();
    }

    internal static bool Playable(string row) => !row.TrimStart().StartsWith('=');

    private void Write(IEnumerable<RowNote> notes, string done)
    {
        string text = RowRoll.Write(notes);
        written = text;
        owner.Edit(s => SequenceEdits.SetRow(s, pattern, channel, text), done);
        canvas.Refresh();
    }

    private sealed class RollCanvas : FrameworkElement
    {
        private static readonly Brush Back = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x1E, 0x1E, 0x1E)));
        private static readonly Brush BlackRow = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x25, 0x25, 0x26)));
        private static readonly Brush WhiteKey = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xD8, 0xD8, 0xD8)));
        private static readonly Brush BlackKey = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x2D, 0x2D, 0x30)));
        private static readonly Brush Text = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x9D, 0x9D, 0x9D)));
        private static readonly Pen BeatLine = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x2D, 0x2D, 0x30)), 1));
        private static readonly Pen BarLine = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x55, 0x55, 0x5E)), 1));
        private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        private readonly RowRollWindow window;
        private List<RowNote> notes = [];
        private (RowNote Note, bool Edge, Point Start)? drag;
        private RowNote? shown;

        public RollCanvas(RowRollWindow window)
        {
            this.window = window;
            Focusable = true;
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Top;
        }

        private double BeatsPerBar => window.owner.BeatsPerBar;

        private int Bars => window.owner.Sequence?.Patterns.FirstOrDefault(p => p.Name == window.pattern)?.Bars ?? 1;

        public double YOf(int pitch) => (High - pitch) * KeyRow;

        public void Refresh()
        {
            notes = RowRoll.Read(window.written);
            Width = KeysWidth + (Bars * BeatsPerBar * BeatWidth) + 8;
            Height = (High - Low + 1) * KeyRow;
            InvalidateVisual();
        }

        private Rect Box(RowNote n) => new(KeysWidth + (RowRoll.StartOf(n, BeatsPerBar) * BeatWidth), YOf(n.Pitch), Math.Max(4, n.Length * BeatWidth - 1), KeyRow - 1);

        private static bool IsBlack(int midi) => (((midi % 12) + 12) % 12) is 1 or 3 or 6 or 8 or 10;

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            dc.DrawRectangle(Back, null, new Rect(0, 0, w, h));
            for (int p = High; p >= Low; p--)
            {
                double y = YOf(p);
                if (IsBlack(p)) dc.DrawRectangle(BlackRow, null, new Rect(KeysWidth, y, w, KeyRow));
                dc.DrawRectangle(IsBlack(p) ? BlackKey : WhiteKey, null, new Rect(0, y, KeysWidth - 2, KeyRow - 1));
                if (p % 12 == 0) dc.DrawText(new FormattedText("C" + ((p / 12) - 1), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 9, Brushes.Black, 1.0), new Point(2, y));
            }

            int beats = (int)(Bars * BeatsPerBar);
            for (int b = 0; b <= beats; b++)
            {
                double x = KeysWidth + (b * BeatWidth);
                dc.DrawLine(b % (int)Math.Max(1, BeatsPerBar) == 0 ? BarLine : BeatLine, new Point(x, 0), new Point(x, h));
            }

            // the other voices of the pattern, faint and not editable, so a line is written against what plays with it (the ghost rows of the web roll)
            if (window.owner.Sequence is { } seq)
            {
                for (int i = 0; i < seq.Channels.Count; i++)
                {
                    Ample.Audio.Engine.SeqChannel other = seq.Channels[i];
                    if (other.Name == window.channel) continue;
                    string row = window.owner.RowOf(other.Name, window.pattern);
                    if (string.IsNullOrWhiteSpace(row) || !RowRollWindow.Playable(row)) continue;
                    Brush ghost = Frozen(new SolidColorBrush(SequencerView.ColorOf(other.Get("color"), i)) { Opacity = 0.28 });
                    foreach (RowNote g in RowRoll.Read(row)) dc.DrawRectangle(ghost, null, Box(g));
                }
            }

            int own = window.owner.Sequence?.Channels.ToList().FindIndex(c => c.Name == window.channel) ?? -1;
            string? ownColour = own >= 0 ? window.owner.Sequence!.Channels[own].Get("color") : null;
            Brush note = Frozen(new SolidColorBrush(SequencerView.ColorOf(ownColour, Math.Max(0, own))));
            foreach (RowNote n in notes) dc.DrawRectangle(note, null, Box(shown is { } s && drag is { } d && d.Note == n ? s : n));
        }

        private RowNote? NoteAt(Point p) => notes.Cast<RowNote?>().LastOrDefault(n => Box(n!.Value).Contains(p));

        private double BeatAt(double x) => (x - KeysWidth) / BeatWidth;

        private static int PitchAt(double y) => Math.Clamp(High - (int)Math.Floor(y / KeyRow), Low, High);

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            Focus();
            e.Handled = true;
            Point p = e.GetPosition(this);
            if (p.X < KeysWidth) return;
            if (NoteAt(p) is { } hit)
            {
                drag = (hit, p.X > Box(hit).Right - 6, p);
                shown = null;
                CaptureMouse();
                return;
            }

            if (RowRoll.Place(BeatAt(p.X), BeatsPerBar, Bars) is not var (bar, beat)) return;
            window.Write([.. notes, new RowNote(bar, beat, 1, PitchAt(p.Y), 100)], $"Drew a note in {window.channel}.");
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (drag is not { } d || !IsMouseCaptured) return;
            Point p = e.GetPosition(this);
            double beats = (p.X - d.Start.X) / BeatWidth;
            if (d.Edge) shown = d.Note with { Length = Math.Max(RowRoll.Grid, Math.Round((d.Note.Length + beats) / RowRoll.Grid) * RowRoll.Grid) };
            else if (RowRoll.Place(RowRoll.StartOf(d.Note, BeatsPerBar) + beats, BeatsPerBar, Bars) is var (bar, beat)) shown = d.Note with { Bar = bar, Beat = beat, Pitch = PitchAt(p.Y) };
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (drag is not { } d) return;
            ReleaseMouseCapture();
            drag = null;
            RowNote? to = shown;
            shown = null;
            if (to is null || to == d.Note) { InvalidateVisual(); return; }
            window.Write(notes.Select(n => n == d.Note ? to.Value : n), $"Changed a note of {window.channel}.");
        }

        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonUp(e);
            if (NoteAt(e.GetPosition(this)) is not { } hit) return;
            e.Handled = true;
            window.Write(notes.Where(n => n != hit), $"Removed a note of {window.channel}.");
        }

        private static T Frozen<T>(T f)
            where T : Freezable
        {
            f.Freeze();
            return f;
        }
    }
}
