using Ample.Serendipity.Screens;

namespace Ample.Serendipity.Tests.Screens;

/// <summary>What the shared vectors (device-screens) cannot say: every screen on every size, hostile text, letters that are whole, and no garbage per frame.</summary>
public sealed class ScreenPainterTests
{
    private const string Test = "Agjpqy ÉÅ";

    [Theory]
    [InlineData(128, 64)]
    [InlineData(160, 80)]
    [InlineData(40, 24)]
    [InlineData(256, 128)]
    public void Every_screen_draws_on_every_size(int width, int height)
    {
        PixelCanvas canvas = new(width, height);
        ScreenPainter painter = new();
        string[] names = ["", "bass", Test, new string('W', 200), "\U0001F3B9 \u05e9\u05dc\u05d5\u05dd \u202e", "\u0000\u0001", "\uD83D"];
        foreach (ScreenKind kind in Enum.GetValues<ScreenKind>())
        {
            foreach (string name in names)
            {
                ScreenModel model = new()
                {
                    Kind = kind,
                    Title = name,
                    Name = name,
                    Value = name,
                    Tempo = 999.99,
                    Beat = 1e12,
                    BeatsPerBar = 0,
                    Left = double.NaN,
                    Right = double.PositiveInfinity,
                    Norm = 5,
                    Count = 1000,
                    Length = -3,
                    BarCount = 8,
                    Marked = 40,
                    Lit = -1,
                    Place = "Song 1 / 2",
                };
                painter.Draw(canvas, model, 1000);
                if (kind != ScreenKind.Blank && width >= 128) Assert.Contains((byte)1, canvas.Cells.ToArray());
            }
        }
    }

    [Theory]
    [InlineData(PixelSize.Small)]
    [InlineData(PixelSize.Medium)]
    [InlineData(PixelSize.Large)]
    public void The_room_of_a_line_holds_the_accents_and_the_descenders(PixelSize size)
    {
        PixelText text = PixelFont.Shape(Test);
        int width = PixelFont.Width(text, size), above = PixelFont.Above(size), height = PixelFont.LineHeight(size);
        PixelCanvas line = new(width, height), wide = new(width + 40, height + 40);
        PixelFont.Draw(line, 0, above, text, size);
        PixelFont.Draw(wide, 20, above + 20, text, size);
        Assert.Equal(wide.Cells.ToArray().Sum(c => c), line.Cells.ToArray().Sum(c => c));   // not one pixel is cut off
        Assert.Contains((byte)1, line.Cells[..width].ToArray());   // the first row is used, by the ring of the A
        Assert.Contains((byte)1, line.Cells[^width..].ToArray());   // and the last one, by the g
    }

    [Fact]
    public void Every_letter_that_can_be_typed_has_a_drawing()
    {
        string missing = string.Concat(Enumerable.Range(0x21, 0x5E).Concat(Enumerable.Range(0xC0, 0x180 - 0xC0)).Select(c => ((char)c).ToString())
            .Where(c => c is not ("Ð" or "Þ" or "ð" or "þ" or "÷" or "Ħ" or "ħ" or "ı" or "Ĳ" or "ĳ" or "ĸ" or "Ŀ" or "ŀ" or "ŉ" or "Ŋ" or "ŋ" or "Ŧ" or "ŧ" or "ſ"))
            .Where(c => PixelFont.Shape(c).Letters.SequenceEqual(PixelFont.Shape("\u5B57").Letters)));
        Assert.Equal(string.Empty, missing);
    }

    // a text in its window is the same text drawn whole and cut: the letters, the accents and the descenders
    [Theory]
    [InlineData(PixelSize.Small)]
    [InlineData(PixelSize.Medium)]
    [InlineData(PixelSize.Large)]
    public void A_part_of_a_text_is_the_whole_text_seen_through_a_window(PixelSize size)
    {
        PixelText text = PixelFont.Shape("Ìjï Agjpqy ÉÅ ïìÎ l");
        int wide = PixelFont.Width(text, size), high = PixelFont.LineHeight(size), above = PixelFont.Above(size);
        const int Left = 11, Room = 37;
        PixelCanvas whole = new(wide + 40, high), part = new(Left + Room + 30, high);
        PixelFont.Draw(whole, 20, above, text, size);
        for (int offset = 0; offset <= wide - Room; offset++)
        {
            part.Clear();
            PixelFont.DrawPart(part, Left, above, text, size, Room, offset);
            for (int y = 0; y < high; y++)
            {
                for (int x = 0; x < part.Width; x++) Assert.Equal(x is >= Left and < Left + Room && whole.At(x - Left + offset + 20, y), part.At(x, y));
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_warm_frame_makes_no_garbage(bool scrolls)
    {
        long clock = 0;
        CountingScreen screen = new();
        using FramePump pump = new(screen, () => clock);
        ScreenModel model = new() { Kind = ScreenKind.Rest, Name = scrolls ? string.Concat(Enumerable.Repeat("Agj ÉÅ ", 28)) : "bass", Playing = true, Scrolls = scrolls };
        void Frame(int i)
        {
            clock += 50;
            model.Beat = i % 64;
            model.Left = model.Right = (i % 10) / 10.0;
            pump.Show(model, ScreenContent.Picture, default);
            pump.Tick();
        }

        for (int i = 0; i < 200; i++) Frame(i);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) Frame(i);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(screen.Frames > 300);   // it did draw and send
    }

    private sealed class CountingScreen : IScreenOutput
    {
        public event Action? Ready
        {
            add { }
            remove { }
        }

        public int Width => 128;

        public int Height => 64;

        public bool OwnText => false;

        public bool Answers => false;

        public int Frames { get; private set; }

        public bool Send(PixelCanvas frame)
        {
            Frames++;
            return true;
        }

        public void Clear()
        {
        }
    }
}
