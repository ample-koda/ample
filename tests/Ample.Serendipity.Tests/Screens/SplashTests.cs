using System.IO;
using System.Windows.Controls;
using Ample.Serendipity.Screens;

namespace Ample.Serendipity.Tests.Screens;

/// <summary>
/// What the shared vectors (device-screens, screen-director) cannot say about the splashes: that each can be read in time, ends on the version and stands still, on every size
/// and without garbage; and that a choice is kept.
/// </summary>
public sealed class SplashTests
{
    private const string Product = "Version 0.3.0", Line = "Connected", Device = "Launchkey Mini MK4 37";

    /// <summary>Gets every splash.</summary>
    public static TheoryData<SplashLook> All => [.. Enum.GetValues<SplashLook>()];

    [Theory]
    [MemberData(nameof(All))]
    public void It_can_be_read_when_a_key_may_end_it(SplashLook look)
    {
        foreach ((int width, int height) in new[] { (128, 64), (160, 80) })
        {
            PixelCanvas then = Draw(look, ScreenDirector.SplashLeastMs, width, height), end = Draw(look, ScreenDirector.SplashMs - 1, width, height);
            int text = height - 32 - (2 * Math.Max(0, (height - 64) / 4));   // the first row of the version
            (int missing, int extra, int lit) = Compare(then, end, text, height);
            Assert.InRange(missing, 0, lit / 100);   // the three lines are whole
            Assert.InRange(extra, 0, lit * 30 / 100);   // paper can fall over them, or the last of a wave
            (missing, _, lit) = Compare(then, end, 0, text);
            // the letters are there; on the dance floor they still jump, and a light goes through the cables and the steps
            Assert.InRange(missing, 0, lit * (look == SplashLook.Dance ? 45 : 20) / 100);
        }
    }

    [Theory]
    [MemberData(nameof(All))]
    public void It_ends_on_the_version_what_happened_and_the_device(SplashLook look)
    {
        uint end = Draw(look, ScreenDirector.SplashMs - 1).Hash();
        Assert.NotEqual(end, Draw(look, ScreenDirector.SplashMs - 1, version: "Version 0.4.0").Hash());
        Assert.NotEqual(end, Draw(look, ScreenDirector.SplashMs - 1, line: "Hello").Hash());
        Assert.NotEqual(end, Draw(look, ScreenDirector.SplashMs - 1, device: "Launchkey MK4 49").Hash());
        PixelCanvas logo = Draw(SplashLook.Logo, ScreenDirector.SplashMs - 1), its = Draw(look, ScreenDirector.SplashMs - 1);
        bool elsewhere = look is SplashLook.Cassette or SplashLook.Fill;   // these have the lines on the label and in the light
        (int missing, int extra, _) = Compare(its, logo, 32, 64);
        Assert.Equal(elsewhere, missing + extra > 0);   // the others have the same three lines on the same rows
    }

    [Theory]
    [MemberData(nameof(All))]
    public void It_moves_until_its_time_and_then_stands_still(SplashLook look)
    {
        PixelCanvas canvas = new(128, 64);
        ScreenPainter painter = new();
        ScreenModel model = ModelOf(look);
        int moves = ScreenPainter.MovesOf(look);
        Assert.InRange(moves, 0, ScreenDirector.SplashMs - 500);   // the end is seen for half a second at least
        painter.Draw(canvas, model, moves - 1);
        Assert.Equal(0, painter.Next);
        painter.Draw(canvas, model, moves);
        uint still = canvas.Hash();
        Assert.True(painter.Next < 0);
        for (int age = moves; age <= ScreenDirector.SplashMs; age += 10)
        {
            painter.Draw(canvas, model, age);
            Assert.Equal(still, canvas.Hash());
        }
    }

    [Fact]
    public void No_two_look_the_same()
    {
        SplashLook[] looks = Enum.GetValues<SplashLook>();
        foreach (int age in new[] { 400, 700 })
        {
            Assert.Equal(looks.Length, looks.Select(look => Draw(look, age).Hash()).Distinct().Count());
        }

        foreach (SplashLook look in looks.Skip(1))
        {
            Assert.InRange(Enumerable.Range(0, 30).Select(i => Draw(look, i * 50).Hash()).Distinct().Count(), 12, 30);   // it moves
        }
    }

    [Theory]
    [InlineData(40, 24)]
    [InlineData(128, 64)]
    [InlineData(160, 80)]
    [InlineData(256, 128)]
    [InlineData(1, 1)]
    public void It_draws_on_every_size_whatever_the_names_are(int width, int height)
    {
        ScreenPainter painter = new();
        PixelCanvas canvas = new(width, height);
        foreach (SplashLook look in Enum.GetValues<SplashLook>())
        {
            foreach (string name in new[] { string.Empty, "Agjpqy ÉÅ", new string('W', 200), "\u0000\uD83D" })
            {
                ScreenModel model = new() { Kind = ScreenKind.Splash, Look = look, Title = name, Name = name, Value = name, Count = int.MaxValue };
                for (int age = 0; age <= 3000; age += 125) painter.Draw(canvas, model, age);
                Assert.True(width < 128 || canvas.Cells.Contains((byte)1));
            }
        }
    }

    [Theory]
    [MemberData(nameof(All))]
    public void A_warm_frame_makes_no_garbage(SplashLook look)
    {
        ScreenPainter painter = new();
        PixelCanvas canvas = new(160, 80);
        ScreenModel model = ModelOf(look);
        void Play()
        {
            for (int age = 0; age <= 3000; age += 50) painter.Draw(canvas, model, age);
        }

        long least = long.MaxValue;
        for (int i = 0; i < 8; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Play();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);   // the runtime itself can make something once while it compiles again
        }

        Assert.Equal(0, least);   // what a frame makes, it makes every time
    }

    [Fact]
    public void Each_has_a_name_and_an_easter_egg_cannot_be_chosen()
    {
        Assert.Equal(10, SplashLooks.Choices.Count);
        Assert.Equal(9, SplashLooks.Eggs.Count);
        Assert.Equal(19, Enum.GetValues<SplashLook>().Select(SplashLooks.NameOf).Distinct().Count());
        foreach (SplashLook look in SplashLooks.Choices) Assert.Equal(SplashLooks.IdOf(look), SplashLooks.Known(SplashLooks.IdOf(look)));
        foreach (SplashLook look in SplashLooks.Eggs) Assert.Equal("random", SplashLooks.Known(SplashLooks.IdOf(look)));
        Assert.Equal(("random", "random", "random"), (SplashLooks.Known(null), SplashLooks.Known("Cables"), SplashLooks.Known("random")));
    }

    [Fact]
    public void The_choices_and_the_count_of_starts_are_kept_in_the_settings()
    {
        string folder = Directory.CreateTempSubdirectory("ample-splash-").FullName, path = Path.Combine(folder, "settings.json");
        try
        {
            StudioSettings settings = new();
            DisplaySettings none = settings.Midi.Display;
            Assert.Equal(("random", true, 0), (none.Splash, none.EasterEggs, none.Starts));
            (none.Splash, none.EasterEggs, none.Starts, none.LastSplash, none.LastNight) = ("grains", false, 99, "hop", "2027-03-05");
            Assert.True(settings.Save(path));
            DisplaySettings read = StudioSettings.Load(path).Midi.Display;
            Assert.Equal(("grains", false, 99, "hop", "2027-03-05"), (read.Splash, read.EasterEggs, read.Starts, read.LastSplash, read.LastNight));

            (none.Splash, none.Starts, none.LastSplash) = ("sparkles", -4, null!);
            Assert.True(settings.Save(path));
            read = StudioSettings.Load(path).Midi.Display;
            read.Normalize();
            Assert.Equal(("random", 0, string.Empty), (read.Splash, read.Starts, read.LastSplash));

            File.WriteAllText(path, "{ \"Midi\": { \"Display\": { \"Starts\": \"many\" } } }");   // it cannot be read
            Assert.Equal(("random", true, 0), (StudioSettings.Load(path).Midi.Display.Splash, StudioSettings.Load(path).Midi.Display.EasterEggs, StudioSettings.Load(path).Midi.Display.Starts));

            File.WriteAllText(path, "{ \"Midi\": { \"Display\": { \"Splash\": \"logo\", \"Starts\": 3 } } }");   // the first builds wrote the logo without a choice
            Assert.Equal(("random", 3), (StudioSettings.Load(path).Midi.Display.Splash, StudioSettings.Load(path).Midi.Display.Starts));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void The_host_shows_the_chosen_one_and_saves_what_it_has_to_remember() => WpfThread.Run(() =>
    {
        DisplaySettings settings = new() { Splash = "logo", Starts = 98 };
        int saves = 0;
        DateTime clock = new(2027, 3, 4, 12, 0, 0);
        FakeFeed feed = new();
        using DisplayHost host = new(new DisplayParts
        {
            Settings = settings,
            Save = () => saves++,
            Feed = feed,
            PortsChanged = () => { },
            Now = () => 1000,
            Clock = () => clock,
            Random = _ => 0,
            Run = _ => new Nothing(),
        });
        ScreenDirector director = host.Center.Director;
        FakeScreen screen = new(128, 64);
        host.Center.Add(screen);
        SplashLook Shown(bool arrives = false)
        {
            director.Splash("Version 1", "Connected", "Mini", arrives);
            return director.Model.Look;
        }

        host.CountStart();
        Assert.Equal((99, 1, SplashLook.Logo), (settings.Starts, saves, Shown()));
        host.SplashChoice = "tape";
        Assert.Equal("random", settings.Splash);
        host.SplashChoice = "voltage";
        Assert.Equal(("voltage", 3, SplashLook.Voltage), (settings.Splash, saves, Shown()));
        host.CountStart();
        Assert.Equal((SplashLook.Hundredth, 100), (Shown(), director.Model.Count));
        Assert.Equal((SplashLook.Voltage, 4), (Shown(), saves));   // nothing to remember
        host.SplashChoice = "random";
        Assert.Equal((SplashLook.Logo, SplashLook.Cables, "cables", 7), (Shown(), Shown(), settings.LastSplash, saves));
        clock = new(2027, 3, 5, 1, 0, 0);
        host.SplashChoice = "hop";
        feed.Playing = true;
        Assert.Equal(SplashLook.Hop, Shown(true));   // a song plays
        feed.Playing = false;
        Assert.Equal((SplashLook.Night, SplashLook.Hop, 9), (Shown(true), Shown(true), saves));
        clock = new(2027, 10, 2, 9, 0, 0);
        Assert.Equal(SplashLook.Birthday, Shown());
        host.EasterEggs = false;
        Assert.Equal((false, SplashLook.Hop), (director.Eggs, Shown()));
        host.Splash(SplashLook.Run);   // asked for by its name it always comes
        Assert.Equal((SplashLook.Run, "hop"), (director.Model.Look, settings.Splash));
        host.Splash(SplashLook.Hundredth);
        Assert.Equal((SplashLook.Hundredth, 100), (director.Model.Look, director.Model.Count));
    });

    [Fact]
    public void The_controls_and_the_menu_have_all_of_them() => WpfThread.Run(() =>
    {
        DisplaySettings settings = new() { SimulatorLeft = -20000, SimulatorTop = -20000 };
        using DisplayHost host = new(new DisplayParts
        {
            Settings = settings,
            Save = () => { },
            Feed = new FakeFeed(),
            PortsChanged = () => { },
            Now = () => 1000,
            Clock = () => new(2027, 3, 4),
            Run = _ => new Nothing(),
        });
        ComboBox box = DisplayControls.Splash(host);
        string[] names = [.. SplashLooks.Choices.Select(SplashLooks.NameOf)], eggs = [.. SplashLooks.Eggs.Select(SplashLooks.NameOf)];
        Assert.Equal([.. names, "Random"], box.Items.Cast<string>());
        Assert.Equal("Random", box.SelectedItem);
        box.SelectedItem = "Cassette";
        Assert.Equal("cassette", settings.Splash);
        box.SelectedItem = "Random";
        Assert.Equal("random", settings.Splash);
        Assert.True(DisplayControls.EasterEggs(host).IsChecked);

        host.ShowSimulator(true);
        MenuItem menu = host.Simulator!.MenuOf("_Splash");
        string[] items = [.. menu.Items.OfType<MenuItem>().Select(i => (string)i.Header)];
        Assert.Equal(["Show again", .. names, .. eggs], items);
        foreach (SplashLook look in Enum.GetValues<SplashLook>())
        {
            menu.Items.OfType<MenuItem>().Single(i => (string)i.Header == SplashLooks.NameOf(look)).RaiseEvent(new(MenuItem.ClickEvent));
            Assert.Equal(look, host.Center.Director.Model.Look);
        }

        Assert.Equal("random", settings.Splash);   // to show one is no choice
        MenuItem display = host.Simulator!.MenuOf("_Display");
        Assert.DoesNotContain(display.Items.OfType<MenuItem>(), i => (string)i.Header == "Easter eggs");   // only in the details of the device
        MenuItem which = display.Items.OfType<MenuItem>().Single(i => (string)i.Header == "S_plash");
        Assert.Equal([.. names, "Random"], which.Items.OfType<MenuItem>().Select(i => (string)i.Header));
        Assert.Equal("Random", which.Items.OfType<MenuItem>().Single(i => i.IsChecked).Header);
        which.Items.OfType<MenuItem>().First(i => (string)i.Header == "Steps").RaiseEvent(new(MenuItem.ClickEvent));
        Assert.Equal("steps", settings.Splash);
    });

    private static ScreenModel ModelOf(SplashLook look, string version = Product, string line = Line, string device = Device) =>
        new() { Kind = ScreenKind.Splash, Look = look, Title = version, Name = line, Value = device, Count = 100 };

    private static PixelCanvas Draw(SplashLook look, int age, int width = 128, int height = 64, string version = Product, string line = Line, string device = Device)
    {
        PixelCanvas canvas = new(width, height);
        new ScreenPainter().Draw(canvas, ModelOf(look, version, line, device), age);
        return canvas;
    }

    // what is lit at the end and not yet, what is lit and goes, and what is lit at the end
    private static (int Missing, int Extra, int Lit) Compare(PixelCanvas then, PixelCanvas end, int from, int to)
    {
        int missing = 0, extra = 0, lit = 0;
        for (int y = from; y < to; y++)
        {
            for (int x = 0; x < end.Width; x++)
            {
                if (end.At(x, y)) lit++;
                if (end.At(x, y) && !then.At(x, y)) missing++;
                if (!end.At(x, y) && then.At(x, y)) extra++;
            }
        }

        return (missing, extra, lit);
    }

    private sealed class Nothing : IDisposable
    {
        public void Dispose()
        {
        }
    }
}
