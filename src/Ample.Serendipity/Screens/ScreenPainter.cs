using System.Globalization;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Screens;

/// <summary>
/// Draws a <see cref="ScreenModel"/> on a canvas of any size; every place follows from the size. One painter belongs to one thread. Once it has seen a text it allocates
/// nothing. The twin of web/lib/device-screens.mjs; both are held to spec-tests/twins/device-screens.json.
/// </summary>
public sealed partial class ScreenPainter
{
    /// <summary>How long the logo moves, in milliseconds.</summary>
    public const int SplashMoves = 700;

    private const PixelSize Small = PixelSize.Small, Medium = PixelSize.Medium, Large = PixelSize.Large, Huge = PixelSize.Huge;
    private const int Header = 17, Foot = 12, MostKept = 256;
    private const int Edge = 2, First = 4;   // the pixels beside a text; the first line of capitals, so an accent on it is whole and off the edge

    // the logo of web/assets/logo/ample-logo.svg as lines, in its own units (560 wide): the letters, one group each
    private static readonly int[][][] Letters =
    [
        [[26, 138, 64, 36, 102, 138]],
        [[136, 138, 136, 36, 178, 102, 220, 36, 220, 138]],
        [[254, 138, 254, 36, 286, 36, 304, 44, 312, 62, 304, 80, 286, 88, 254, 88]],
        [[342, 36, 342, 138, 398, 138]],
        [[478, 36, 436, 36, 436, 138, 478, 138], [436, 87, 468, 87]],
    ];

    private static readonly int[] Wave = [38, 106, 46, 90, 52, 104, 58, 118, 64, 104, 70, 90, 76, 104, 82, 118, 90, 102];
    private static readonly int[] Flag = [519, 42, 519, 12, 529, 18, 534, 28];
    private static readonly string?[] Numbers = new string?[10_000];

    private readonly Dictionary<string, PixelText> shaped = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Text, int Most), string[]> wrapped = [];
    private PixelCanvas canvas = new(1, 1);
    private bool scrolls;
    private long clock;

    /// <summary>Gets after how many milliseconds the last picture changes by itself: 0 for at once (the logo), -1 for never.</summary>
    public int Next { get; private set; } = -1;

    /// <summary>How many pixels the name of a chosen sound is too wide for a display of 128.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The pixels; 0 or less when it fits.</returns>
    public static int ChoiceOver(string name) => PixelFont.Width(PixelFont.Shape(name), Large) - (128 - (2 * Edge));

    /// <summary>Draws a screen.</summary>
    /// <param name="on">The canvas; what was on it is gone.</param>
    /// <param name="model">What to show.</param>
    /// <param name="age">How long it is shown already, in milliseconds.</param>
    public void Draw(PixelCanvas on, ScreenModel model, long age)
    {
        ArgumentNullException.ThrowIfNull(on);
        ArgumentNullException.ThrowIfNull(model);
        canvas = on;
        canvas.Clear();
        (scrolls, clock, Next) = (model.Scrolls, model.Since + age, -1);
        switch (model.Kind)
        {
            case ScreenKind.Splash when model.Look == SplashLook.Logo: Splash(model, age); break;
            case ScreenKind.Splash: Splash(model.Look, model, age); break;
            case ScreenKind.Rest: Rest(model); break;
            case ScreenKind.Knob: Knob(model); break;
            case ScreenKind.Bars: Bars(model); break;
            case ScreenKind.Count: Count(model); break;
            case ScreenKind.Record: Record(model); break;
            case ScreenKind.Transport: Transport(model); break;
            case ScreenKind.Drums: Drums(model); break;
            case ScreenKind.Perform: Panel(model.Playing ? "Playing" : "Waiting", model.NameSince, model.Title, model.Name, model.NameSince); break;
            case ScreenKind.Place: Panel(model.Name, model.NameSince, string.Empty, model.Value, model.ValueSince); break;
            case ScreenKind.Message: Panel(model.Name, model.NameSince, "!", model.Value, model.ValueSince); break;
            case ScreenKind.Choice: Choice(model); break;
        }
    }

    /// <summary>Draws three lines, about as a device shows its own text: its real letters are not known.</summary>
    /// <param name="on">The canvas; what was on it is gone.</param>
    /// <param name="title">The first line.</param>
    /// <param name="name">The second.</param>
    /// <param name="value">The third.</param>
    public void Text(PixelCanvas on, string title, string name, string value)
    {
        ArgumentNullException.ThrowIfNull(on);
        canvas = on;
        canvas.Clear();
        Next = -1;
        int row = canvas.Height / 3;
        Middle(Math.Max(3, (row - 7) / 2), title, Small);
        Middle(row + ((row - 10) / 2), name, Medium);
        Middle((2 * row) + ((row - 10) / 2), value, Medium);
    }

    private static int Whole(double value) => (int)Math.Floor(value + 0.5);

    private static int GapOf(PixelSize size) => size switch { Huge => 4, Large => 2, _ => 1 };

    private static string Number(int value)
    {
        int held = Math.Clamp(value, 0, Numbers.Length - 1);
        return Numbers[held] ??= held.ToString(CultureInfo.InvariantCulture);
    }

    private static (int Bar, int Beat) PlaceOf(ScreenModel model)
    {
        double perBar = Math.Max(1, model.BeatsPerBar), beats = Math.Clamp(model.Beat, 0, 1e7), bar = Math.Floor(beats / perBar);
        return ((int)Math.Min(bar, 9998) + 1, (int)Math.Floor(beats - (bar * perBar)) + 1);
    }

    private PixelText Shape(string text)
    {
        if (shaped.TryGetValue(text, out PixelText? made)) return made;
        if (shaped.Count >= MostKept) shaped.Clear();
        return shaped[text] = PixelFont.Shape(text);
    }

    private int Width(string text, PixelSize size) => PixelFont.Width(Shape(text), size);

    private int Put(int x, int y, string text, PixelSize size, int most = int.MaxValue, bool on = true) => PixelFont.Draw(canvas, x, y, Shape(text), size, most, on);

    private void ChangesIn(int ms)
    {
        if (ms >= 0) Next = Next < 0 ? ms : Math.Min(Next, ms);
    }

    // a text in its own window: one that is too wide moves in it from the moment it came, or ends in three dots
    private void Line(int x, int y, string text, PixelSize size, int room, long since)
    {
        if (room <= 0) return;
        PixelText letters = Shape(text);
        int over = PixelFont.Width(letters, size) - room;
        if (!scrolls || over <= 0)
        {
            PixelFont.Draw(canvas, x, y, letters, size, room);
            return;
        }

        (int offset, int next) = Marquee.At(over, clock - since);
        ChangesIn(next);
        PixelFont.DrawPart(canvas, x, y, letters, size, room, offset);
    }

    private void Middle(int y, string text, PixelSize size) => Put(Math.Max(Edge, (canvas.Width - Width(text, size)) / 2), y, text, size, canvas.Width - (2 * Edge));

    // "12.3" for bar 12, beat 3
    private int PlaceWidth((int Bar, int Beat) place, PixelSize size) =>
        Width(Number(place.Bar), size) + Width(".", size) + Width(Number(place.Beat), size) + (2 * GapOf(size));

    private void PutPlace(int x, int y, (int Bar, int Beat) place, PixelSize size)
    {
        int at = x;
        at += Put(at, y, Number(place.Bar), size) + GapOf(size);
        at += Put(at, y, ".", size) + GapOf(size);
        Put(at, y, Number(place.Beat), size);
    }

    // without zeros behind the point: 120, 87.5, 999.99
    private int Tempo(int right, int y, double tempo, bool draw)
    {
        int hundredths = Whole(Math.Clamp(double.IsFinite(tempo) ? tempo : 0, 0, 9999) * 100), part = hundredths % 100;
        string first = Number(hundredths / 100), second = Number(part % 10 == 0 ? part / 10 : part), zero = part is > 0 and < 10 ? "0" : string.Empty;
        int width = Width(first, Medium);
        if (part > 0) width += 1 + Width(".", Medium) + 1 + (zero.Length > 0 ? Width(zero, Medium) + 1 : 0) + Width(second, Medium);
        if (!draw) return width;
        int at = right - width;
        at += Put(at, y, first, Medium) + 1;
        if (part == 0) return width;
        at += Put(at, y, ".", Medium) + 1;
        if (zero.Length > 0) at += Put(at, y, zero, Medium) + 1;
        Put(at, y, second, Medium);
        return width;
    }

    private void Head(ScreenModel model)
    {
        string value = model.Value;
        int width = canvas.Width, taken = Math.Min(Width(value, Medium), width * 2 / 3);
        if (value.Length > 0) Put(width - taken - Edge, First, value, Medium, taken);
        Line(Edge, First, model.Name, Medium, width - taken - (2 * Edge) - (value.Length > 0 ? 6 : 0), model.NameSince);
    }

    // -60 dB to 0 dB
    private void Meter(double level, int y, int rows)
    {
        double db = 6.0206 * ScreenCurve.Log2(double.IsFinite(level) ? Math.Max(0, level) : 0);
        int most = canvas.Width - (2 * Edge);
        canvas.Dither(Edge, y, most, rows, 3);
        canvas.Fill(Edge, y, Whole(Math.Clamp((db + 60) / 60, 0, 1) * most), rows);
    }

    private void Meters(ScreenModel model)
    {
        Meter(model.Left, canvas.Height - 10, 4);
        Meter(model.Right, canvas.Height - 5, 4);
    }

    private void Rest(ScreenModel model)
    {
        int width = canvas.Width, height = canvas.Height, room = height - Header - Foot, middle = Header + (room / 2);
        Line(Edge, First, model.Name, Medium, width - (2 * Edge), model.NameSince);
        (int Bar, int Beat) place = PlaceOf(model);
        int most = width - (2 * Edge) - Math.Max(Tempo(0, 0, model.Tempo, false), Width("BPM", Small)) - 8;
        PixelSize size = room >= 28 && PlaceWidth(place, Huge) <= most ? Huge : PlaceWidth(place, Large) <= most ? Large : Medium;
        PutPlace(Edge, middle - (PixelFont.Capital(size) / 2), place, size);
        Tempo(width - Edge, middle - 11, model.Tempo, true);
        Put(width - Edge - Width("BPM", Small), middle + 4, "BPM", Small);
        if (model.Playing)
        {
            Meters(model);
            return;
        }

        if (model.Title.Length > 0)
        {
            Line(Edge, height - 9, model.Title, Small, width - (2 * Edge), model.TitleSince);   // the song, below the own sound of the keys
            return;
        }

        if (model.Stage is LiveStage.Preparing or LiveStage.Playable or LiveStage.NoEffects or LiveStage.Failed)
        {
            Stage(model.Stage, height - 9);
            return;
        }

        for (int x = Edge; x < width - Edge; x++) canvas.Fill(x, height - 6 - PixelCanvas.Around(x * 9, 3), 1, 2);   // the wave of the logo
    }

    // the sound that was chosen: its name in the largest letters a name has room for, with where it is from below it and how far it is at the bottom
    private void Choice(ScreenModel model)
    {
        int width = canvas.Width, room = width - (2 * Edge), gap = Math.Max(0, (canvas.Height - 64) / 4);   // a higher screen has room between the lines
        Put(Edge, First, model.Place, Small, room);
        Line(Edge, 20 + gap, model.Name, Large, room, model.NameSince);
        Line(Edge, 42 + (2 * gap), model.Value, Small, room, model.ValueSince);
        Stage(model.Stage, canvas.Height - 9);
    }

    // "can be played" on the left and what is still missing on the right; no bar, because nobody knows how much is left
    private void Stage(LiveStage stage, int y)
    {
        const int Dots = 14, DotMs = 300;
        string word = stage switch
        {
            LiveStage.Preparing => "PREPARING",
            LiveStage.Playable or LiveStage.NoEffects => "PLAYABLE",
            LiveStage.Ready => "READY",
            LiveStage.Failed => "FAILED",
            _ => string.Empty,
        };
        string missing = stage == LiveStage.Playable ? "FX INIT" : stage == LiveStage.NoEffects ? "FX FAILED" : string.Empty;
        bool busy = stage is LiveStage.Preparing or LiveStage.Playable;
        int right = canvas.Width - Edge - (busy ? Dots : 0);
        Put(Edge, y, word, Small);
        if (missing.Length > 0) Put(right - Width(missing, Small), y, missing, Small);
        if (!busy) return;
        int lit = (int)(clock / DotMs % 4);
        for (int i = 0; i < lit; i++) canvas.Fill(right + 4 + (i * 4), y + 5, 2, 2);
        ChangesIn((int)(DotMs - (clock % DotMs)));
    }

    private void Knob(ScreenModel model)
    {
        if (model.Curve.Kind != ScreenCurveKind.None)
        {
            Curve(model);
            return;
        }

        const int Top = 29;   // below two lines of text
        int width = canvas.Width, height = canvas.Height;
        Line(Edge, First, model.Title, Small, width - (2 * Edge), model.TitleSince);
        Line(Edge, 16, model.Name, Medium, width - (2 * Edge), model.NameSince);
        int radius = Math.Max(4, Math.Min((height - Top - 5) * 10 / 17, width / 6)), x = radius + 4, y = Top + 2 + radius;
        int to = -135 + Whole(Math.Clamp(model.Norm, 0, 1) * 270);
        canvas.Arc(x, y, radius, 1, -135, 135);
        canvas.Arc(x, y, radius, 3, -135, to);
        canvas.Line(x, y, x + PixelCanvas.Around(to, radius - 5), y - PixelCanvas.Around(to + 90, radius - 5), 3);
        int left = (2 * radius) + 12, most = width - left - Edge;
        PixelSize size = Width(model.Value, Large) <= most ? Large : Medium;   // a long word is not made too small to read
        Line(left, y - (PixelFont.Capital(size) / 2), model.Value, size, most, model.ValueSince);
    }

    private void Curve(ScreenModel model)
    {
        Head(model);
        int width = canvas.Width, rows = canvas.Height - Header - 3, bottom = canvas.Height - 1, before = 0;
        if (model.Curve.Kind == ScreenCurveKind.Eq) for (int x = 0; x < width; x += 4) canvas.Set(x, bottom - (rows / 2));
        for (int x = 0; x < width; x++)
        {
            int y = bottom - Whole(model.Curve.At(x / (double)(width - 1)) * rows);
            canvas.Dither(x, y, 1, bottom - y + 1, 4);
            canvas.Line(x == 0 ? 0 : x - 1, x == 0 ? y : before, x, y, 2);
            before = y;
        }

        if (model.Curve.Mark < 0) return;
        int mark = Whole(Math.Clamp(model.Curve.Mark, 0, 1) * (width - 1));
        for (int y = bottom - rows; y <= bottom; y += 3) canvas.Fill(mark, y, 1, 2);
    }

    private void Bars(ScreenModel model)
    {
        Head(model);
        int step = canvas.Width / ScreenModel.MostBars, wide = Math.Max(3, step - 4), top = Header + 1, rows = canvas.Height - top - 4;
        for (int i = 0; i < ScreenModel.MostBars; i++)
        {
            int x = (i * step) + ((step - wide) / 2);
            if (i >= model.BarCount)
            {
                canvas.Fill(x + (wide / 2) - 1, top + rows - 2, 2, 2);
                continue;
            }

            int lit = Whole(Math.Clamp(model.Bars[i], 0, 1) * (rows - 2)), from = top + rows - 1 - lit;
            canvas.Frame(x, top, wide, rows);
            if (i == model.Marked)
            {
                canvas.Fill(x, from, wide, lit);
                canvas.Fill(x, canvas.Height - 3, wide, 2);
            }
            else
            {
                canvas.Dither(x + 1, from, wide - 2, lit, 8);
                if (lit > 0) canvas.Fill(x, from, wide, 1);
            }
        }
    }

    private void Count(ScreenModel model)
    {
        const int Under = 8;
        Middle(First, "Count-in", Medium);
        int height = canvas.Height, room = height - Header - Under, dots = Math.Clamp(model.Count, 0, 16), x = (canvas.Width - ((dots * 6) - 2)) / 2;
        PixelSize size = room >= 28 ? Huge : Large;
        Middle(Header + ((room - PixelFont.Capital(size)) / 2), Number(model.Count), size);
        for (int i = 0; i < dots; i++) canvas.Fill(x + (i * 6), height - 6, 4, 4);
    }

    private void Record(ScreenModel model)
    {
        const int Top = 20;
        int width = canvas.Width, room = canvas.Height - Top - Foot;
        (int Bar, int Beat) place = PlaceOf(model);
        canvas.Spot(9, 11, 13);
        Put(20, First, "REC", Large);
        PutPlace(width - Edge - PlaceWidth(place, Medium), 6, place, Medium);
        int bars = (int)Math.Clamp(Math.Floor(model.Length / Math.Max(1, model.BeatsPerBar)), 0, 9998) + 1;
        PixelSize size = room >= 28 ? Huge : Large;
        int y = Top + ((room - PixelFont.Capital(size)) / 2), taken = Edge + Put(Edge, y, Number(bars), size) + 6;
        Put(taken, y + PixelFont.Capital(size) - 10, bars == 1 ? "bar" : "bars", Medium, width - taken - Edge);
        Meters(model);
    }

    private void Transport(ScreenModel model)
    {
        const int Side = 28, Left = 6, Beside = Left + Side + 8;
        int top = (canvas.Height - Side) / 2;
        if (model.Playing) for (int i = 0; i < Side; i++) canvas.Fill(Left, top + i, (Math.Min(i, Side - 1 - i) * 2) + 2, 1);
        else canvas.Fill(Left, top + 1, Side - 2, Side - 2);
        Put(Beside, top, model.Playing ? "Play" : "Stop", Large);
        PutPlace(Beside, top + Side - 10, PlaceOf(model), Medium);
    }

    private void Drums(ScreenModel model)
    {
        Line(Edge, First, model.Name.Length > 0 ? model.Name : "Drums", Medium, canvas.Width - (2 * Edge), model.NameSince);
        int wide = canvas.Width / 8, high = (canvas.Height - Header) / 2;
        for (int i = 0; i < ScreenModel.MostCells; i++)
        {
            int x = i % 8 * wide, y = Header + (i / 8 * high);
            bool lit = (model.Lit & (1 << i)) != 0;
            string name = i < model.Cells.Count ? model.Cells[i] : string.Empty;
            if (lit) canvas.Fill(x, y, wide - 1, high - 1);
            else canvas.Frame(x, y, wide - 1, high - 1);
            Put(x + ((wide - 1 - Width(name, Small)) / 2), y + ((high - 8) / 2), name, Small, wide, !lit);
        }
    }

    // a line of small letters above one large text
    private void Panel(string left, long leftSince, string right, string text, long since)
    {
        const int Top = 16, Row = 16;
        int width = canvas.Width, room = canvas.Height - Top, taken = right.Length == 0 ? 0 : Math.Min(Width(right, Small), width / 2);
        if (taken > 0) Put(width - taken - Edge, First, right, Small, taken);
        Line(Edge, First, left, Small, width - taken - (2 * Edge) - (taken > 0 ? 4 : 0), leftSince);
        canvas.Fill(0, 14, width, 1);
        if (Width(text, Large) <= width - (2 * Edge))
        {
            Middle(Top + ((room - 14) / 2) + 1, text, Large);
            return;
        }

        string[] lines = Wrap(text, width - (2 * Edge));
        int most = Math.Min(lines.Length, room / Row), y = Top + ((room - (most * Row)) / 2) + 3;
        if (scrolls && (most < lines.Length || IsWide(lines, width - (2 * Edge))))
        {
            Line(Edge, Top + ((room - 14) / 2) + 1, text, Large, width - (2 * Edge), since);   // more than fits: one large line that moves
            return;
        }

        for (int i = 0; i < most; i++) Middle(y + (i * Row), lines[i], Medium);
        if (most < lines.Length) canvas.Fill(width - 9, canvas.Height - 2, 8, 1);   // there is more
    }

    private bool IsWide(string[] lines, int most)
    {
        foreach (string line in lines) if (Width(line, Medium) > most) return true;
        return false;
    }

    private string[] Wrap(string text, int most)
    {
        if (wrapped.TryGetValue((text, most), out string[]? made)) return made;
        List<string> lines = [];
        foreach (string word in text[..Math.Min(text.Length, 200)].Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (lines.Count > 0 && PixelFont.Width(PixelFont.Shape(lines[^1] + " " + word), Medium) <= most) lines[^1] += " " + word;
            else lines.Add(word);
        }

        if (wrapped.Count >= MostKept) wrapped.Clear();
        return wrapped[(text, most)] = [.. lines];
    }

    private void Splash(ScreenModel model, long age)
    {
        if (age < SplashMoves) ChangesIn(0);
        int height = canvas.Height, size = Math.Max(3, Scale(15)), shown = (int)Math.Clamp(age / 80, 0, Letters.Length);
        for (int i = 0; i < shown; i++) foreach (int[] stroke in Letters[i]) Stroke(stroke, size, true, 0);
        if (shown == Letters.Length)
        {
            Stroke(Wave, size + 3, false, 0);
            Stroke(Wave, 2, true, 0);
        }

        if (age >= 450)
        {
            int up = age < 600 ? -1 : 0;
            canvas.Spot(8 + Scale(512), Scale(44) + up, Math.Max(4, Scale(18)));
            Stroke(Flag, 1, true, up);
        }

        int gap = Math.Max(0, (height - 64) / 4);   // a higher screen has room between the lines
        if (age >= 500 && model.Title.Length > 0) Middle(height - 32 - (2 * gap), model.Title, Small);
        if (age < 650) return;
        Middle(height - (model.Title.Length > 0 ? 22 + gap : 27), model.Name, Medium);   // the message: the biggest of the three
        Middle(height - 10, model.Value, Small);
    }

    private int Scale(int units) => Whole(units * (canvas.Width - 16) / 560.0);

    private void Stroke(int[] points, int size, bool on, int up)
    {
        for (int i = 0; i + 3 < points.Length; i += 2)
        {
            canvas.Line(8 + Scale(points[i]), Scale(points[i + 1]) + up, 8 + Scale(points[i + 2]), Scale(points[i + 3]) + up, size, on);
        }
    }
}
