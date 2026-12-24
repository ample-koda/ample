using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>Where a note sits on a staff and how its head and stem look (plan I3, the notation view: one voice on one staff). Pure, so it is tested without a window.</summary>
public static class Notation
{
    // the pitch classes as a step of the C major scale and a sharp (C C# D D# E F F# G G# A A# B)
    private static readonly (int Step, bool Sharp)[] Spelling =
    [
        (0, false), (0, true), (1, false), (1, true), (2, false), (3, false), (3, true), (4, false), (4, true), (5, false), (5, true), (6, false),
    ];

    // the lengths in beats that have a sign: whole, dotted half, half, dotted quarter, quarter, dotted eighth, eighth, dotted sixteenth, sixteenth
    private static readonly (double Beats, bool Filled, int Flags, bool Dot, bool Stem)[] Signs =
    [
        (4, false, 0, false, false), (3, false, 0, true, true), (2, false, 0, false, true), (1.5, true, 0, true, true), (1, true, 0, false, true),
        (0.75, true, 1, true, true), (0.5, true, 1, false, true), (0.375, true, 2, true, true), (0.25, true, 2, false, true),
    ];

    /// <summary>The clef a line of notes is written in: bass when most of it lies under middle C.</summary>
    /// <param name="midis">The pitches.</param>
    /// <returns>"treble" or "bass".</returns>
    public static string ClefOf(IReadOnlyCollection<int> midis) => midis.Count > 0 && midis.Average() < 57 ? "bass" : "treble";

    /// <summary>The place of a pitch on the staff: 0 is the bottom line, each step is half a space (8 is the top line); under 0 and over 8 are ledger lines.</summary>
    /// <param name="midi">The MIDI pitch.</param>
    /// <param name="clef">"treble" (bottom line E4) or "bass" (bottom line G2).</param>
    /// <returns>The step and whether the note is sharp (written with a sharp sign).</returns>
    public static (int Step, bool Sharp) Place(int midi, string clef)
    {
        (int step, bool sharp) = Spelling[((midi % 12) + 12) % 12];
        int diatonic = (int)Math.Floor(midi / 12.0) * 7 + step;
        int bottom = clef == "bass" ? (3 * 7) + 4 : (5 * 7) + 2;   // G2 and E4
        return (diatonic - bottom, sharp);
    }

    /// <summary>How many ledger lines a step needs (under the staff or over it).</summary>
    /// <param name="step">The step from <see cref="Place"/>.</param>
    /// <returns>The count (0 inside the staff).</returns>
    public static int LedgerLines(int step) => step <= -2 ? -step / 2 : step >= 10 ? (step - 8) / 2 : 0;

    /// <summary>The sign of the nearest length that has one.</summary>
    /// <param name="beats">The length in beats.</param>
    /// <returns>Whether the head is filled, the flags of the stem, whether it is dotted and whether it has a stem at all.</returns>
    public static (bool Filled, int Flags, bool Dot, bool Stem) SignOf(double beats)
    {
        var best = Signs.OrderBy(s => Math.Abs(s.Beats - beats)).First();
        return (best.Filled, best.Flags, best.Dot, best.Stem);
    }

    /// <summary>Whether the stem points up (notes under the middle line) or down.</summary>
    /// <param name="step">The step.</param>
    /// <returns>True for up.</returns>
    public static bool StemUp(int step) => step < 4;
}

/// <summary>The notation view of the melody editor: the notes of the line on one staff with bar lines, as a picture (the roll and the list stay the places to edit).</summary>
internal sealed class NotationView : FrameworkElement
{
    private const double Space = 12, Left = 64, BeatPx = 44, Top = 70;
    private static readonly Typeface Music = new("Segoe UI Symbol");
    private Melody melody = new([], [], 0, 0, string.Empty);
    private RollBars bars = RollBars.Of(4);
    private double totalBeats = 32;

    /// <summary>Gets the clef the line is written in now.</summary>
    internal string Clef { get; private set; } = "treble";

    /// <summary>Gets how many notes the view draws.</summary>
    internal int NoteCount => melody.Notes.Count;

    /// <summary>Shows a melody.</summary>
    /// <param name="value">The melody.</param>
    /// <param name="grid">The bars of the clip, or the beats of a bar.</param>
    /// <param name="total">The beats the clip covers.</param>
    internal void Show(Melody value, RollBars grid, double total)
    {
        melody = value;
        bars = grid;
        totalBeats = Math.Max(bars.First, total);
        Clef = Notation.ClefOf([.. value.Notes.Select(n => n.Midi)]);
        Width = Left + (totalBeats * BeatPx) + 24;
        Height = Top + (Space * 4) + 110;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        Brush ink = TryFindResource("Text") as Brush ?? Brushes.Gainsboro;
        Brush faint = TryFindResource("Muted") as Brush ?? Brushes.Gray;
        Pen staff = new(faint, 1), bar = new(faint, 1), stem = new(ink, 1.3);
        double bottom = Top + (Space * 4);   // the bottom line
        for (int i = 0; i < 5; i++) dc.DrawLine(staff, new Point(Left - 8, bottom - (i * Space)), new Point(Left + (totalBeats * BeatPx), bottom - (i * Space)));
        string clefSign = Clef == "bass" ? "\U0001D122" : "\U0001D11E";
        FormattedText clef = new(clefSign, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Music, Space * 4.2, ink, 1.25);
        dc.DrawText(clef, new Point(6, bottom - (Space * 4.4)));
        for (int number = 1; bars.Start(number) <= totalBeats + 0.001; number++)
        {
            double beat = bars.Start(number);
            double x = Left + (beat * BeatPx);
            dc.DrawLine(bar, new Point(x, bottom - (Space * 4)), new Point(x, bottom));
            if (beat < totalBeats) dc.DrawText(new FormattedText(number.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10, faint, 1.25), new Point(x + 3, bottom - (Space * 4) - 16));
        }

        foreach (MelodyNote note in melody.Notes)
        {
            (int step, bool sharp) = Notation.Place(note.Midi, Clef);
            double x = Left + (note.At * BeatPx) + 10, y = bottom - (step * Space / 2);
            (bool filled, int flags, bool dot, bool hasStem) = Notation.SignOf(note.Length);
            int ledgers = Notation.LedgerLines(step);
            for (int k = 1; k <= ledgers; k++)
            {
                double ly = step < 0 ? bottom + (k * Space) : bottom - (4 * Space) - (k * Space);
                dc.DrawLine(staff, new Point(x - 9, ly), new Point(x + 9, ly));
            }

            dc.DrawEllipse(filled ? ink : null, new Pen(ink, 1.3), new Point(x, y), Space * 0.62, Space * 0.45);
            if (sharp) dc.DrawText(new FormattedText("♯", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Music, Space * 1.5, ink, 1.25), new Point(x - 22, y - (Space * 0.95)));
            if (dot) dc.DrawEllipse(ink, null, new Point(x + 12, y - 2), 1.8, 1.8);
            if (!hasStem) continue;
            bool up = Notation.StemUp(step);
            double sx = up ? x + (Space * 0.6) : x - (Space * 0.6), end = up ? y - (Space * 3.2) : y + (Space * 3.2);
            dc.DrawLine(stem, new Point(sx, y), new Point(sx, end));
            for (int f = 0; f < flags; f++)
            {
                double fy = up ? end + (f * 5) : end - (f * 5);
                dc.DrawLine(stem, new Point(sx, fy), new Point(sx + 7, up ? fy + 9 : fy - 9));
            }
        }
    }
}
