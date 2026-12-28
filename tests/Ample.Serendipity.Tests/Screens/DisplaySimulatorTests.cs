using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Ample.Serendipity.Screens;

namespace Ample.Serendipity.Tests.Screens;

/// <summary>The simulator: whole steps, the place it was at, no focus, another profile than the device, and no timer without a screen. Its windows are shown beside the screens.</summary>
public sealed class DisplaySimulatorTests
{
    private static readonly ScreenProfile Launchkey = ScreenProfiles.All[1], Generic = ScreenProfiles.All[^1];

    // the window has 20 besides the display in both directions
    [Theory]
    [InlineData(2, 404, 212, 404, 212, 3)]    // the right edge: 384 for the display is 3 times 128
    [InlineData(2, 460, 212, 404, 212, 3)]    // 440 is 3.4 times
    [InlineData(2, 470, 212, 532, 276, 4)]    // 450 is 3.5 times: the next step
    [InlineData(6, 404, 330, 660, 340, 5)]    // the lower edge counts by its height
    [InlineData(2, 100, 100, 276, 148, 2)]    // not smaller than twice
    [InlineData(2, 9999, 100, 1300, 660, 10)] // nor larger than ten times
    public void The_window_has_whole_steps(int edge, int right, int bottom, int wantRight, int wantBottom, int step)
    {
        Assert.Equal((new PixelBox(0, 0, wantRight, wantBottom), step), SimulatorSize.Snap(new(0, 0, right, bottom), edge, 20, 20, Launchkey));
    }

    [Fact]
    public void The_edge_that_is_not_dragged_stays()
    {
        (PixelBox box, int step) = SimulatorSize.Snap(new(100, 100, 510, 320), 4, 20, 20, Launchkey);   // the corner above on the left: 390 is 3 times
        Assert.Equal((new PixelBox(106, 108, 510, 320), 3), (box, step));
    }

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(-1900, 100, true)]    // on the monitor to the left
    [InlineData(2500, 100, false)]    // that monitor is gone
    [InlineData(1870, 100, false)]    // 50 pixels are too few to take hold of
    [InlineData(100, 1075, false)]    // the title is below the edge
    [InlineData(100, -50, false)]
    public void A_place_that_cannot_be_reached_is_not_used(double left, double top, bool reachable) =>
        Assert.Equal(reachable, SimulatorSize.IsReachable(left, top, 400, [(0, 0, 1920, 1080), (-1920, 0, 1920, 1080)]));

    [Fact]
    public void What_a_file_says_is_held_to_its_ranges()
    {
        DisplaySettings settings = new()
        {
            Mode = "loud",
            SimulatorStep = 400,
            SimulatorProfile = "nothing",
            SimulatorLeft = double.NaN,
            Profiles = new() { ["a"] = "plain", ["b"] = "something", [""] = "plain", [new string('x', 300)] = "plain" },
        };
        settings.Normalize();
        Assert.Equal(("graphics", 10, "follow", (double?)null), (settings.Mode, settings.SimulatorStep, settings.SimulatorProfile, settings.SimulatorLeft));
        Assert.Equal(["a"], settings.Profiles.Keys);
    }

    [Fact]
    public void It_opens_without_the_focus_and_shows_the_logo_without_a_device() => WpfThread.Run(() =>
    {
        using Rig rig = new();
        Assert.False(rig.Host.Runs);   // no timer without a screen
        rig.Host.ShowSimulator(true);
        DisplaySimulator window = rig.Host.Simulator!;
        Assert.False(window.ShowActivated);
        Assert.False(window.IsActive);
        Assert.True(rig.Host.Runs);
        Assert.Equal("Simulated display: Launchkey MK4", window.Title);
        rig.Clock += 1000;
        rig.Tick();
        Assert.Equal(ScreenKind.Splash, rig.Host.Center.Director.Model.Kind);
        Assert.Contains((byte)1, window.View.Copy().Cells.ToArray());
        Assert.False(window.IsActive);
        rig.Host.ShowSimulator(false);
        Assert.False(rig.Host.Runs);
        Assert.False(rig.Settings.SimulatorOpen);
    });

    [Fact]
    public void It_can_be_another_display_than_the_device_and_follows_it_by_default() => WpfThread.Run(() =>
    {
        using Rig rig = new();
        rig.Host.ShowSimulator(true);
        DisplaySimulator window = rig.Host.Simulator!;
        rig.Host.Center.Device = Launchkey;
        Assert.Equal(Launchkey, window.Profile);
        window.ChooseProfile(Generic.Id);
        rig.Tick();
        Assert.Equal((160, 80), (window.View.Copy().Width, window.View.Copy().Height));
        rig.Host.Center.Device = null;
        Assert.Equal(Generic, window.Profile);
        Assert.Equal(1, rig.Pumps.Count(p => p.Sent > 0 && rig.Runs(p)));   // the display it was before gets nothing more
    });

    [Fact]
    public void Its_size_and_place_are_kept_unless_the_monitor_is_gone() => WpfThread.Run(() =>
    {
        Func<IReadOnlyList<(double Left, double Top, double Width, double Height)>> monitors = DisplaySimulator.Monitors;
        try
        {
            DisplaySimulator.Monitors = () => [(-20000, -20000, 4000, 4000)];
            using Rig rig = new();
            (rig.Settings.SimulatorLeft, rig.Settings.SimulatorTop, rig.Settings.SimulatorStep) = (-19000, -19000, 4);
            rig.Host.ShowSimulator(true);
            DisplaySimulator window = rig.Host.Simulator!;
            Assert.Equal((-19000.0, -19000.0, 4), (window.Left, window.Top, window.View.Step));
            window.ChooseStep(5);
            Assert.Equal(5, rig.Settings.SimulatorStep);
            rig.Host.ShowSimulator(false);
            DisplaySimulator.Monitors = () => [(0, 0, 1920, 1080)];   // the one it was on is gone
            Assert.False(SimulatorSize.IsReachable(-19000, -19000, 640, DisplaySimulator.Monitors()));
        }
        finally
        {
            DisplaySimulator.Monitors = monitors;
        }
    });

    [Fact]
    public void The_end_of_the_studio_keeps_it_open_for_the_next_start() => WpfThread.Run(() =>
    {
        Rig rig = new();
        rig.Host.ShowSimulator(true);
        rig.Host.Dispose();
        Assert.True(rig.Settings.SimulatorOpen);
        Assert.False(rig.Host.Runs);
    });

    [Fact]
    public void Closed_by_its_owner_it_is_open_at_the_next_start_and_closed_by_the_person_it_is_not() => WpfThread.Run(() =>
    {
        Rig rig = new();
        rig.Host.ShowSimulator(true);
        rig.Host.Simulator!.Close();   // what WPF does with an owned window, before the owner says that it closed
        rig.Host.Dispose();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        Assert.True(rig.Settings.SimulatorOpen);

        using Rig other = new();
        other.Host.ShowSimulator(true);
        other.Host.Simulator!.Close();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        Assert.False(other.Settings.SimulatorOpen);
    });

    [Fact]
    public void A_picture_file_has_the_pixels_enlarged() => WpfThread.Run(() =>
    {
        PixelCanvas canvas = new(3, 2);
        canvas.Set(1, 0);
        System.Windows.Media.Imaging.BitmapSource made = PixelView.Enlarge(canvas, 4);
        Assert.Equal((12, 8), (made.PixelWidth, made.PixelHeight));
        byte[] cells = new byte[96];
        made.CopyPixels(cells, 12, 0);
        Assert.Equal(16, cells.Count(c => c == 1));
        Assert.Equal((1, 0), (cells[4], cells[8]));
    });

    [Fact]
    public void The_controls_follow_a_choice_made_elsewhere() => WpfThread.Run(() =>
    {
        using Rig rig = new();
        ComboBox mode = DisplayControls.Display(rig.Host), profile = DisplayControls.Profile(rig.Host, "USB MIDI Interface");
        Assert.Equal(["Graphics", "Text", "Mixed"], mode.Items.Cast<string>());
        Assert.Equal("Automatic (Plain keyboard)", profile.SelectedItem);
        profile.SelectedIndex = 2;
        Assert.Equal("launchkey-mini-mk4", rig.Host.ProfileOf("MIDIIN2 (USB MIDI Interface)"));
        Assert.Equal(1, rig.PortsAsked);
        profile.SelectedIndex = 0;
        Assert.Empty(rig.Settings.Profiles);
        mode.SelectedIndex = 1;
        Assert.Equal(("text", DisplayMode.Text), (rig.Settings.Mode, rig.Host.Center.Mode));
    });

    private sealed class Rig : IDisposable
    {
        private readonly HashSet<FramePump> running = [];
        private readonly Window owner = new() { Left = -10000, Top = -10000, Width = 200, Height = 100, ShowActivated = false, ShowInTaskbar = false };

        public Rig()
        {
            owner.Show();
            Host = new DisplayHost(new DisplayParts
            {
                Settings = Settings,
                Save = () => { },
                Feed = new FakeFeed(),
                PortsChanged = () => PortsAsked++,
                Now = () => Clock,
                Clock = () => new DateTime(2027, 3, 4, 12, 0, 0),
                Owner = () => owner,
                Run = pump =>
                {
                    Pumps.Add(pump);
                    running.Add(pump);
                    return new Stop(() => running.Remove(pump));
                },
            });
        }

        public DisplaySettings Settings { get; } = new();

        public DisplayHost Host { get; }

        public List<FramePump> Pumps { get; } = [];

        public int PortsAsked { get; private set; }

        public long Clock { get; set; } = 10_000;

        public bool Runs(FramePump pump) => running.Contains(pump);

        // the window takes the newest frame when it paints
        public void Tick()
        {
            Host.Center.Poll();
            foreach (FramePump pump in running) pump.Tick();
            owner.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        }

        public void Dispose()
        {
            Host.Dispose();
            owner.Close();
        }

        private sealed class Stop(Action act) : IDisposable
        {
            public void Dispose() => act();
        }
    }
}
