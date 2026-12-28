using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Ample.Serendipity.Screens;
using Ample.Serendipity.Tests.Twins;

namespace Ample.Serendipity.Tests.Screens;

/// <summary>
/// The pictures of the screens for the eye: AMPLE_SCREEN_PICTURES names the folder. Every case "screen" of device-screens.json as a png, six times as large with a dark line
/// between the pixels, one sheet of all of them, the logo as a moving gif, and the window of the simulator in the themes.
/// </summary>
public sealed class ScreenPicturesTests
{
    private static readonly int[] Widths = [128, 160];

    private static readonly int[] Moments = [150, 350, 600, 850, 1100, 1300, 1500, 1800, 2950];

    private const int Step = 6;

    [PicturesFact]
    public void Every_screen_as_a_picture() => WpfThread.Run(() =>
    {
        string folder = PicturesFactAttribute.Folder!;
        Directory.CreateDirectory(folder);
        JsonNode file = JsonNode.Parse(File.ReadAllText(Path.Combine(TwinVectors.Folder, "device-screens.json")))!;
        List<(string Name, PixelCanvas Canvas)> all = [];
        foreach (JsonNode? one in file["cases"]!.AsArray().Where(c => c.Word("fn") == "screen"))
        {
            JsonNode a = one!["in"]!;
            PixelCanvas canvas = new(a.Whole("width"), a.Whole("height"));
            ScreenPainter painter = new();
            if (a["lines"] is { } lines) painter.Text(canvas, lines[0]!.GetValue<string>(), lines[1]!.GetValue<string>(), lines[2]!.GetValue<string>());
            else painter.Draw(canvas, DeviceScreensTwin.ModelOf(a["model"]!), a.Whole("age"));
            string name = one.Word("name") + (a["lines"] is null ? string.Empty : " (approximation)");
            all.Add((name, canvas));
            Save(Pixels(canvas), Path.Combine(folder, string.Concat(name.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' ? c : '_')) + ".png"));
        }

        Assert.NotEmpty(all);
        foreach (int width in Widths) Save(Sheet([.. all.Where(p => p.Canvas.Width == width)]), Path.Combine(folder, $"overview-{width}.png"));
        Splash(Path.Combine(folder, "splash.gif"));
    });

    [PicturesFact]
    public void Every_splash_as_a_strip() => WpfThread.Run(() =>
    {
        string folder = Path.Combine(PicturesFactAttribute.Folder!, "splashes");
        Directory.CreateDirectory(folder);
        ScreenPainter painter = new();
        List<string> cost = [];
        foreach (int width in Widths)
        {
            foreach (SplashLook look in Enum.GetValues<SplashLook>())
            {
                ScreenModel model = new()
                {
                    Kind = ScreenKind.Splash,
                    Look = look,
                    Count = 100,
                    Title = "Version " + Product.AmpleVersion,
                    Name = "Connected",
                    Value = "Launchkey Mini MK4 37",
                };
                List<(string Name, PixelCanvas Canvas)> strip = [];
                double most = 0;
                for (int age = 0; age <= 3000; age += 50)
                {
                    PixelCanvas canvas = new(width, width / 2);
                    long from = Stopwatch.GetTimestamp();
                    painter.Draw(canvas, model, age);
                    if (age > 0) most = Math.Max(most, Stopwatch.GetElapsedTime(from).TotalMilliseconds);
                    if (Moments.Contains(age)) strip.Add(($"{SplashLooks.NameOf(look)}, {age} ms", canvas));
                }

                Save(Sheet(strip), Path.Combine(folder, $"{(int)look + 1:00}-{SplashLooks.IdOf(look)}-{width}.png"));
                cost.Add(string.Create(CultureInfo.InvariantCulture, $"{SplashLooks.IdOf(look)} {width} x {width / 2}: {most:0.00} ms for the slowest frame"));
            }
        }

        File.WriteAllLines(Path.Combine(folder, "cost.txt"), cost);
    });

    [PicturesFact]
    public void The_window_in_the_theme_of_the_run() => WpfThread.Run(() =>
    {
        string folder = PicturesFactAttribute.Folder!;
        Directory.CreateDirectory(folder);
        FakeFeed feed = new() { Block = "bassline", Beat = 46, Playing = true, Level = (0.5, 0.4) };
        using DisplayHost host = new(new DisplayParts { Settings = new(), Save = () => { }, Feed = feed, PortsChanged = () => { }, Run = _ => new ByHand() });
        foreach (DisplayMode mode in new[] { DisplayMode.Graphics, DisplayMode.Text })
        {
            host.Mode = mode;
            DisplaySimulator window = new(host, new DisplaySettings { SimulatorLeft = -20000, SimulatorTop = -20000 }, () => { });
            window.Show();
            PixelCanvas canvas = new(window.Profile.Width, window.Profile.Height);
            host.Center.Poll();
            if (mode == DisplayMode.Text) new ScreenPainter().Text(canvas, "AMPLE", "bassline", "120 BPM");
            else new ScreenPainter().Draw(canvas, host.Center.Director.Model, 0);
            window.View.Send(canvas);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            RenderTargetBitmap picture = new((int)Math.Ceiling(window.ActualWidth), (int)Math.Ceiling(window.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            picture.Render((Visual)window.Content);
            Save(picture, Path.Combine(folder, $"simulator-{StudioTheme.Current}-{mode}.png"));
            window.Close();
        }
    });

    private static RenderTargetBitmap Pixels(PixelCanvas canvas)
    {
        DrawingVisual visual = new();
        using (DrawingContext draw = visual.RenderOpen()) Draw(draw, canvas, 0, 0, Step);
        RenderTargetBitmap made = new(canvas.Width * Step, canvas.Height * Step, 96, 96, PixelFormats.Pbgra32);
        made.Render(visual);
        return made;
    }

    private static void Draw(DrawingContext draw, PixelCanvas canvas, double left, double top, int step)
    {
        draw.DrawRectangle(Brushes.Black, null, new Rect(left, top, canvas.Width * step, canvas.Height * step));
        double gap = step >= 4 ? 1 : 0;
        for (int y = 0; y < canvas.Height; y++)
        {
            for (int x = 0; x < canvas.Width; x++)
            {
                Brush brush = canvas.At(x, y) ? Brushes.White : new SolidColorBrush(Color.FromRgb(18, 20, 26));
                draw.DrawRectangle(brush, null, new Rect(left + (x * step), top + (y * step), step - gap, step - gap));
            }
        }
    }

    private static RenderTargetBitmap Sheet(List<(string Name, PixelCanvas Canvas)> all)
    {
        const int Columns = 4, Small = 3, Room = 26;
        int wide = (all[0].Canvas.Width * Small) + 16, high = (all[0].Canvas.Height * Small) + Room, rows = (all.Count + Columns - 1) / Columns;
        DrawingVisual visual = new();
        using (DrawingContext draw = visual.RenderOpen())
        {
            draw.DrawRectangle(Brushes.DimGray, null, new Rect(0, 0, wide * Columns, high * rows));
            for (int i = 0; i < all.Count; i++)
            {
                double x = (i % Columns * wide) + 8, y = i / Columns * high;
                draw.DrawText(new FormattedText(all[i].Name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Brushes.White, 1), new Point(x, y + 3));
                Draw(draw, all[i].Canvas, x, y + 22, Small);
            }
        }

        RenderTargetBitmap made = new(wide * Columns, high * rows, 96, 96, PixelFormats.Pbgra32);
        made.Render(visual);
        return made;
    }

    // the moving logo: ten pictures a second, the last one a second long
    private static void Splash(string path)
    {
        ScreenModel model = new() { Kind = ScreenKind.Splash, Title = "Serendipity", Name = "Connected", Value = "Launchkey Mini MK4 37" };
        List<(PixelCanvas Canvas, int Hundredths)> frames = [];
        for (int age = 0; age <= 900; age += 100)
        {
            PixelCanvas canvas = new(128, 64);
            new ScreenPainter().Draw(canvas, model, age);
            frames.Add((canvas, age == 900 ? 100 : 10));
        }

        File.WriteAllBytes(path, Gif(frames));
    }

    // A gif written by hand, because WPF writes no times. Seven bits a pixel, so a code is one byte as long as the table is emptied (128) before it has 256 entries.
    private static byte[] Gif(List<(PixelCanvas Canvas, int Hundredths)> frames)
    {
        const byte Clear = 128, End = 129;
        int width = frames[0].Canvas.Width * Step, height = frames[0].Canvas.Height * Step;
        List<byte> file = [.. "GIF89a"u8, (byte)width, (byte)(width >> 8), (byte)height, (byte)(height >> 8), 0xF6, 0, 0];
        byte[] colours = new byte[128 * 3];   // 0 between the pixels, 1 dark, 2 lit
        (colours[3], colours[4], colours[5]) = (18, 20, 26);
        colours.AsSpan(6, 3).Fill(255);
        file.AddRange(colours);
        file.AddRange([0x21, 0xFF, 0x0B, .. "NETSCAPE2.0"u8, 0x03, 0x01, 0x00, 0x00, 0x00]);   // for ever
        foreach ((PixelCanvas canvas, int hundredths) in frames)
        {
            file.AddRange([0x21, 0xF9, 0x04, 0x04, (byte)hundredths, 0, 0, 0]);
            file.AddRange([0x2C, 0, 0, 0, 0, (byte)width, (byte)(width >> 8), (byte)height, (byte)(height >> 8), 0, 7]);
            List<byte> codes = [];
            for (int i = 0; i < width * height; i++)
            {
                if (i % 100 == 0) codes.Add(Clear);
                int x = i % width, y = i / width;
                bool between = x % Step == Step - 1 || y % Step == Step - 1;
                codes.Add(between ? (byte)0 : canvas.At(x / Step, y / Step) ? (byte)2 : (byte)1);
            }

            codes.Add(End);
            foreach (byte[] block in codes.Chunk(255))
            {
                file.Add((byte)block.Length);
                file.AddRange(block);
            }

            file.Add(0);
        }

        file.Add(0x3B);
        return [.. file];
    }

    [Fact]
    public void The_moving_picture_is_read_back_as_it_was_written()
    {
        PixelCanvas first = new(4, 2), second = new(4, 2);
        first.Set(1, 0);
        second.Set(3, 1);
        using MemoryStream file = new(Gif([(first, 10), (second, 100)]));
        GifBitmapDecoder read = new(file, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        Assert.Equal(2, read.Frames.Count);
        foreach ((BitmapFrame frame, PixelCanvas canvas) in read.Frames.Zip([first, second]))
        {
            FormatConvertedBitmap grey = new(frame, PixelFormats.Gray8, null, 0);
            byte[] cells = new byte[grey.PixelWidth * grey.PixelHeight];
            grey.CopyPixels(cells, grey.PixelWidth, 0);
            for (int i = 0; i < 8; i++) Assert.Equal(canvas.At(i % 4, i / 4), cells[(((i / 4 * Step) + 1) * grey.PixelWidth) + (i % 4 * Step) + 1] > 200);
        }
    }

    private static void Save(BitmapSource picture, string path)
    {
        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using FileStream file = File.Create(path);
        encoder.Save(file);
    }

    private sealed class PicturesFactAttribute : FactAttribute
    {
        public PicturesFactAttribute()
        {
            if (Folder is null) Skip = "Pictures are made when AMPLE_SCREEN_PICTURES names a folder.";
        }

        public static string? Folder => Environment.GetEnvironmentVariable("AMPLE_SCREEN_PICTURES") is { Length: > 0 } folder ? folder : null;
    }
}
