using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>The three parts for the transport bar: the audio load measure and meter, the position display and the hint panel.</summary>
public sealed class BarPartsTests
{
    private static readonly long F = Stopwatch.Frequency;

    // --- AudioLoad: the measure of the audio thread

    [Fact]
    public void Load_is_the_render_time_over_the_time_the_buffer_plays()
    {
        AudioLoad load = new();
        load.Reset(40);
        long budget = 480 * F / 48000;   // 10 ms
        load.Record(1000, 1000 + (budget / 4), 480, 48000);   // a quarter of the budget
        load.Record(1000 + budget, 1000 + budget + (budget / 2), 480, 48000);   // a half
        AudioLoadReading reading = load.Read();
        Assert.Equal(0.375, reading.Load, 3);
        Assert.Equal(0.5, reading.Peak, 3);
        Assert.Equal(0, load.Read().Load);   // the window starts again
    }

    [Fact]
    public void A_dropout_is_a_gap_between_two_fills_longer_than_the_latency()
    {
        AudioLoad load = new();
        load.Reset(40);
        long ms = F / 1000;
        load.Record(0 + 1, 1 * ms, 480, 48000);   // the first fill after a reset has nothing before it
        load.Record(10 * ms, 11 * ms, 480, 48000);   // 10 ms after: fine
        load.Record(50 * ms, 50 * ms + 10, 480, 48000);   // 39 ms after the last end: still inside the 40 ms queue
        Assert.Equal(0, load.Read().Dropouts);
        load.Record(95 * ms, 96 * ms, 480, 48000);   // 46 ms after: the queue ran dry
        Assert.Equal(1, load.Read().Dropouts);
        Assert.Equal(1, load.Read().Dropouts);   // the count stays until a reset
    }

    [Fact]
    public void A_reset_at_play_start_clears_the_dropouts_and_forgets_the_last_fill()
    {
        AudioLoad load = new();
        load.Reset(40);
        long ms = F / 1000;
        load.Record(1, ms, 480, 48000);
        load.Record(100 * ms, 101 * ms, 480, 48000);
        Assert.Equal(1, load.Read().Dropouts);
        load.Reset(40);
        Assert.Equal(new AudioLoadReading(0, 0, 0), load.Read());
        load.Record(500 * ms, 501 * ms, 480, 48000);   // long after the fill before the reset: not a dropout
        Assert.Equal(0, load.Read().Dropouts);
    }

    [Fact]
    public void The_output_measures_every_fill_of_the_device()
    {
        using StudioAudioOutput output = StudioAudioOutput.ForTests();
        IWaveProvider provider = output.AttachForTests(new AudioMix(48000, 2));
        byte[] bytes = new byte[512 * 2 * 4];
        output.Load.Read();
        provider.Read(bytes, 0, bytes.Length);
        AudioLoadReading reading = output.Load.Read();
        Assert.True(reading.Load > 0, "the fill was not measured");
        Assert.True(reading.Load < 50, $"a silent mix took {reading.Load:0.00} of its buffer");
    }

    // --- AudioLoadMeter: what the control shows

    [Fact]
    public void The_meter_text_says_the_load_and_the_dropouts()
    {
        Assert.Equal("Audio load 23 % · 0 dropouts", AudioLoadMeter.Text(0.234, 0));
        Assert.Equal("Audio load 100 % · 1 dropout", AudioLoadMeter.Text(0.996, 1));
        Assert.Equal("Audio load 0 % · 3 dropouts", AudioLoadMeter.Text(double.NaN, 3));
        Assert.Equal(AudioLoadLevel.Normal, AudioLoadMeter.Level(0.69));
        Assert.Equal(AudioLoadLevel.High, AudioLoadMeter.Level(0.7));
        Assert.Equal(AudioLoadLevel.Over, AudioLoadMeter.Level(0.9));
        Assert.Equal(0.3, AudioLoadMeter.Smooth(0, 1), 6);
    }

    [Fact]
    public void The_meter_shows_the_numbers_it_is_given_in_its_tooltip_and_name()
    {
        WpfThread.Run(() =>
        {
            AudioLoadMeter meter = new();
            meter.Show(0.42, 2);
            Assert.Equal("Audio load 42 % · 2 dropouts", meter.ToolTip);
            Assert.Equal("Audio load 42 % · 2 dropouts", AutomationProperties.GetName(meter));
            Assert.Equal(2, meter.ShownDropouts);
            Assert.Equal("42 % · 2", meter.ValueText);
            Assert.Equal(AutomationLiveSetting.Off, AutomationProperties.GetLiveSetting(meter));
        });
    }

    // --- TransportLcd: the position display

    [Theory]
    [InlineData(0, "0:00.000")]
    [InlineData(12.345, "0:12.345")]
    [InlineData(65.0, "1:05.000")]
    [InlineData(3725.5, "1:02:05.500")]
    [InlineData(-3, "0:00.000")]
    public void Time_is_minutes_seconds_and_thousandths(double seconds, string expected) => Assert.Equal(expected, TransportLcd.FormatTime(seconds));

    [Theory]
    [InlineData(0, 120, 4, 4, "1:1")]
    [InlineData(0.5, 120, 4, 4, "1:2")]
    [InlineData(1.99, 120, 4, 4, "1:4")]
    [InlineData(2.0, 120, 4, 4, "2:1")]
    [InlineData(9.0, 120, 4, 4, "5:3")]
    [InlineData(1.5, 120, 3, 4, "2:1")]   // 3/4: a bar is 1.5 s
    [InlineData(0.75, 120, 6, 8, "1:4")]   // 6/8: a beat is an eighth, 0.25 s
    [InlineData(1.5, 120, 6, 8, "2:1")]
    [InlineData(1.75, 120, 7, 8, "2:1")]   // 7/8: 3.5 quarters, 1.75 s
    [InlineData(3.0, 60, 4, 4, "1:4")]
    public void Bars_and_beats_follow_the_tempo_and_the_meter(double seconds, double tempo, int top, int bottom, string expected) =>
        Assert.Equal(expected, TransportLcd.FormatBars(seconds, tempo, top, bottom));

    [Fact]
    public void Tempo_and_meter_are_shown_next_to_the_position()
    {
        WpfThread.Run(() =>
        {
            TransportLcd lcd = new();
            lcd.SetSong(92.5, 6, 8);
            Assert.Equal("min:sec · 92.5 BPM · 6/8", lcd.SubText);
            lcd.TempoBeside = true;   // the bar of the main window has a box for the tempo
            Assert.Equal("min:sec · 6/8", lcd.SubText);
            lcd.TempoBeside = false;
            lcd.ShowPosition(12.345);
            Assert.Equal("0:12.345", lcd.PositionText);
            lcd.Format = PositionFormats.Bars;
            Assert.Equal("bar:beat · 92.5 BPM · 6/8", lcd.SubText);
            lcd.Format = PositionFormats.Steps;
            Assert.Equal("bar:beat:step · 92.5 BPM · 6/8", lcd.SubText);
        });
    }

    [Fact]
    public void A_click_switches_to_bars_and_the_choice_is_saved_in_the_settings()
    {
        string file = Path.Combine(Path.GetTempPath(), $"ample-lcd-{Guid.NewGuid():N}.json");
        try
        {
            StudioSettings settings = new();
            Assert.Equal(PositionFormats.Time, settings.Appearance.PositionFormat);   // time by default
            int saves = 0;
            WpfThread.Run(() =>
            {
                TransportLcd lcd = new();
                lcd.SetSong(120);
                lcd.UseSetting(settings.Appearance, () => { saves++; settings.Save(file); });
                lcd.ShowPosition(9.0);
                Assert.Equal("0:09.000", lcd.PositionText);
                lcd.Toggle();
                Assert.Equal("5:3", lcd.PositionText);
            });
            Assert.Equal(1, saves);
            Assert.Equal(PositionFormats.Bars, StudioSettings.Load(file).Appearance.PositionFormat);
            WpfThread.Run(() =>
            {
                TransportLcd next = new();
                next.UseSetting(StudioSettings.Load(file).Appearance, null);
                next.SetSong(120);
                next.ShowPosition(9.0);
                Assert.Equal("5:3", next.PositionText);   // the next start shows bars again
            });
        }
        finally
        {
            File.Delete(file);
        }
    }

    // --- Hint and HintPanel

    [Fact]
    public void The_use_of_the_computer_is_read_once_a_second_over_all_processors()
    {
        TimeSpan now = TimeSpan.Zero, spent = TimeSpan.FromSeconds(5);
        (long All, long Idle) computer = (1000, 900);
        ProcessUse use = new(() => now, () => spent, () => computer);
        Assert.Equal(0, use.Read()!.Value.Cpu);   // nothing to compare with yet
        now = TimeSpan.FromMilliseconds(900);
        Assert.Null(use.Read());
        now = TimeSpan.FromSeconds(2);
        spent += TimeSpan.FromSeconds(0.5 * Environment.ProcessorCount);
        computer = (2000, 1500);
        (long _, double cpu, double all) = use.Read()!.Value;
        Assert.Equal((0.25, 0.4), (Math.Round(cpu, 6), Math.Round(all, 6)));
        now = TimeSpan.FromSeconds(4);
        spent += TimeSpan.FromSeconds(Environment.ProcessorCount);
        computer = (3000, 2400);
        Assert.Equal(0.5, use.Read()!.Value.All, 6);   // never less than the Studio alone
        Assert.InRange(new ProcessUse().Read()!.Value.Bytes, 1024 * 1024, long.MaxValue);
        Assert.Equal("Memory 812 MB · CPU 14 % (PC 42 %)", ProcessUse.Text(812L * 1024 * 1024, 0.14, 0.42));
        Assert.Equal("Memory 1.5 GB · CPU 0.3 % (PC 10 %)", ProcessUse.Text(1536L * 1024 * 1024, 0.003, 0.0996));
    }

    [Fact]
    public void The_hint_of_the_audio_meter_has_the_memory_and_the_processor_on_its_second_line_and_goes_along()
    {
        WpfThread.Run(() =>
        {
            AudioLoadMeter meter = new();
            HintPanel panel = new();
            panel.MakeLow();
            meter.HintChanged += panel.Again;
            meter.ShowUse(812L * 1024 * 1024, 0.14, 0.42);
            panel.ShowFor(meter);
            Assert.Equal("Audio load 0 % · 0 dropouts\nMemory 812 MB · CPU 14 % (PC 42 %)", panel.HintText);
            meter.Show(0.42, 0);   // the mouse does not move
            Assert.Equal("Audio load 42 % · 0 dropouts\nMemory 812 MB · CPU 14 % (PC 42 %)", panel.HintText);
            Assert.DoesNotContain('\n', panel.ShownText);   // the line that scrolls
            meter.ShowUse(9999L * 1024 * 1024, 1, 1);
            Assert.True(panel.IsLow);   // the longest text fits the two lines
            meter.ShowUse(812L * 1024 * 1024, 0.14, 0.42);
            panel.ShowFor(null);
            meter.Show(0.5, 0);
            Assert.Equal(string.Empty, panel.HintText);
        });
    }

    [Fact]
    public void The_hint_is_the_attached_text_else_the_first_line_of_the_tooltip_of_the_nearest_element()
    {
        WpfThread.Run(() =>
        {
            Button play = new() { ToolTip = "Play the song (F5)\nShift+F5 plays from the cursor." };
            Run inside = new("▶");
            play.Content = new TextBlock(inside);
            Button stop = new() { ToolTip = "A long tooltip that tells far too much", Content = "■" };
            Hint.SetText(stop, "Stop");
            Border plain = new();
            StackPanel root = new() { ToolTip = string.Empty, Children = { play, stop, plain } };
            Assert.Equal("Play the song (F5)", Hint.Find(play));
            Assert.Equal("Play the song (F5)", Hint.Find(inside));   // a text run inside the button
            Assert.Equal("Stop", Hint.Find(stop));
            Assert.Equal(string.Empty, Hint.Find(plain));
            Assert.Equal(string.Empty, Hint.Find(null));
            Assert.NotNull(root);
        });
    }

    [Fact]
    public void The_hint_of_the_display_is_its_tooltip_only_while_no_hint_panel_shows_it()
    {
        WpfThread.Run(() =>
        {
            HintPanel panel = new() { Width = 160 };
            BarFold.SetFoldOrder(panel, 1);
            TransportLcd lcd = new();
            BarFold row = new() { Gap = 8 };
            row.Children.Add(panel);
            row.Children.Add(lcd);
            lcd.HintElsewhere = () => !row.Folded.Contains(panel);
            row.Measure(new Size(600, 60));
            Assert.Null(lcd.Tip);
            row.Measure(new Size(200, 60));
            Assert.Equal("Drag to seek. Click: next format. Right click: all formats", lcd.Tip);
            Assert.False(row.HasMenu);
        });
    }

    [Fact]
    public void The_panel_shows_the_hint_on_enter_and_clears_it_on_leave()
    {
        WpfThread.Run(() =>
        {
            HintPanel panel = new() { SongName = "Agjpqy ÉÅ" };
            Button play = new() { ToolTip = "Play" };
            panel.ShowFor(play);
            Assert.Equal("Play", panel.HintText);
            Assert.Equal("Play", panel.ShownText);
            panel.ShowFor(null);
            Assert.Equal(string.Empty, panel.HintText);
            Assert.Equal("Ready. F5 builds and plays the active song.", panel.ShownText);   // never an empty line: the state at rest
            panel.RestText = TransportRules.Rest(TransportAct.Pause, PlayMode.Fuse, starting: false, new PlayKey("F5", true));
            Assert.Equal("Playing · Fuse", panel.ShownText);
            panel.ShowFor(play);
            Assert.Equal("Play", panel.ShownText);   // a hint wins over the state
            Assert.Equal("Building", TransportRules.Rest(TransportAct.Play, PlayMode.Build, starting: true, new PlayKey("F5", true)));
            Assert.Equal("Starting · Fuse", TransportRules.Rest(TransportAct.Play, PlayMode.Fuse, starting: true, new PlayKey("F5", true)));
            Assert.Equal("Paused", TransportRules.Rest(TransportAct.Resume, PlayMode.Build, starting: false, new PlayKey("F5", true)));
            Assert.Equal("Ready. F5 builds and plays the active song.", TransportRules.Rest(TransportAct.Play, PlayMode.Build, starting: false, new PlayKey("F5", true)));
            Assert.Equal("Agjpqy ÉÅ", panel.SongName);
            Assert.Equal(AutomationLiveSetting.Off, AutomationProperties.GetLiveSetting(panel));
        });
    }

    [Fact]
    public void A_watched_root_passes_the_mouse_moves_and_the_leave_to_the_panel()
    {
        WpfThread.Run(() =>
        {
            HintPanel panel = new();
            Button play = new() { ToolTip = "Play" };
            StackPanel root = new() { Children = { play } };
            panel.Watch(root);
            play.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.PreviewMouseMoveEvent });
            Assert.Equal("Play", panel.HintText);
            root.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseLeaveEvent });
            Assert.Equal(string.Empty, panel.HintText);
            panel.Watch(null);
            play.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.PreviewMouseMoveEvent });
            Assert.Equal(string.Empty, panel.HintText);   // no longer watched
        });
    }

    [Fact]
    public void A_click_goes_time_bars_steps_and_back()
    {
        Assert.Equal(PositionFormats.Bars, PositionFormats.Next(PositionFormats.Time));
        Assert.Equal(PositionFormats.Steps, PositionFormats.Next(PositionFormats.Bars));
        Assert.Equal(PositionFormats.Time, PositionFormats.Next(PositionFormats.Steps));
        Assert.Equal(PositionFormats.Bars, PositionFormats.Next("nonsense"));   // an unknown value counts as time
    }

    [Theory]
    // 120 BPM in 4/4: a quarter is 0.5 s, a bar 2 s. 12.345 s is 6.1725 bars, so bar 7; 0.1725 of a bar is 0.69 beats, so beat 1;
    // 0.69 of a beat is 2.76 sixteenths, so step 3
    [InlineData(12.345, 120, 4, 4, "0:12.345", "7:1", "7:1:3")]
    // 120 BPM in 4/4 at 9 s: 4.5 bars, so bar 5 and half a bar in, beat 3, at its start, step 1
    [InlineData(9.0, 120, 4, 4, "0:09.000", "5:3", "5:3:1")]
    // 90 BPM in 6/8: a quarter is 2/3 s, an eighth 1/3 s, a bar of 3 quarters 2 s; 3.5 s is 1.75 bars, so bar 2; 0.75 x 6 = 4.5 eighths, so beat 5;
    // a beat (an eighth) has 2 sixteenths and 0.5 of it is step 2
    [InlineData(3.5, 90, 6, 8, "0:03.500", "2:5", "2:5:2")]
    public void Each_format_counts_a_place_worked_out_by_hand(double seconds, double tempo, int top, int bottom, string time, string bars, string steps)
    {
        Assert.Equal(time, TransportLcd.FormatIn(PositionFormats.Time, seconds, tempo, top, bottom));
        Assert.Equal(bars, TransportLcd.FormatIn(PositionFormats.Bars, seconds, tempo, top, bottom));
        Assert.Equal(steps, TransportLcd.FormatIn(PositionFormats.Steps, seconds, tempo, top, bottom));
    }

    [Theory]
    [InlineData("{\"Appearance\":{\"PositionInBars\":true}}", PositionFormats.Bars)]     // the switch of before: on is bar:beat
    [InlineData("{\"Appearance\":{\"PositionInBars\":false}}", PositionFormats.Time)]
    [InlineData("{\"Appearance\":{}}", PositionFormats.Time)]                              // left out: time
    [InlineData("{\"Appearance\":{\"PositionFormat\":\"time\"}}", PositionFormats.Time)]  // the default written: the same as left out
    [InlineData("{\"Appearance\":{\"PositionFormat\":\"steps\",\"PositionInBars\":true}}", PositionFormats.Steps)]   // a written format wins
    [InlineData("{\"Appearance\":{\"PositionFormat\":\"bogus\"}}", PositionFormats.Time)]
    public void The_old_bars_switch_becomes_a_format_and_is_never_written_again(string json, string expected)
    {
        string file = Path.Combine(Path.GetTempPath(), $"ample-format-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(file, json);
            StudioSettings read = StudioSettings.Load(file);
            Assert.Equal(expected, read.Appearance.PositionFormat);
            read.Save(file);
            string written = File.ReadAllText(file);
            Assert.DoesNotContain("PositionInBars", written, StringComparison.Ordinal);
            Assert.Equal(expected, StudioSettings.Load(file).Appearance.PositionFormat);   // and it stays after a save
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void The_menu_of_the_display_sets_the_format_and_dots_the_one_in_use()
    {
        WpfThread.Run(() =>
        {
            TransportLcd lcd = new();
            lcd.SetSong(120);
            lcd.ShowPosition(12.345);
            List<string> chosen = [];
            lcd.FormatChanged += chosen.Add;
            ContextMenu menu = lcd.Menu!;
            MenuItem[] items = [.. menu.Items.OfType<MenuItem>()];
            Assert.Equal(["Time", "Bar:beat", "Bar:beat:step"], items.Select(i => (string)i.Header));
            Assert.Equal(["0:12.345", "7:1", "7:1:3"], items.Select(i => i.InputGestureText));
            Assert.Equal([true, false, false], items.Select(i => i.IsChecked));
            items[2].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(PositionFormats.Steps, lcd.Format);
            Assert.Equal("7:1:3", lcd.PositionText);
            Assert.Equal([PositionFormats.Steps], chosen);
            Assert.Equal([false, false, true], items.Select(i => i.IsChecked));
            Assert.Equal("●", menu.Resources["MenuMarkText"]);   // a dot, not the check of other menus
        });
    }

    [Theory]
    [InlineData(100, 600, "below")]   // room under the display
    [InlineData(520, 600, "above")]   // the display near the bottom of the screen
    [InlineData(40, 120, "above")]    // a short screen: 40 above, 32 below; the larger side, capped
    public void The_format_menu_never_covers_the_display(double displayTop, double screenBottom, string side)
    {
        Rect display = new(200, displayTop, TransportLcd.DisplayWidth, 48);
        Size menu = new(184, 87);
        Rect room = new(0, 0, 1280, screenBottom);
        (double left, double top, double height) = TransportLcd.MenuPlace(display, menu, room);
        Rect box = new(left, top, menu.Width, height);
        Assert.False(box.IntersectsWith(new Rect(display.Left, display.Top, display.Width, display.Height - 0.01)), $"the menu {box} lies over the display {display}");
        Assert.Equal(side, top >= display.Bottom ? "below" : "above");
        Assert.True(box.Top >= room.Top && box.Bottom <= room.Bottom, $"the menu {box} leaves the screen {room}");
        Assert.Equal(display.Left, left);
    }

    [Fact]
    public void The_format_menu_of_a_shown_display_opens_beside_it()
    {
        WpfThread.Run(() =>
        {
            TransportLcd lcd = new();
            Window win = new() { Content = lcd, ShowActivated = false, Left = 100, Top = 100, Width = 300, Height = 120, SizeToContent = SizeToContent.Manual };
            win.Show();
            try
            {
                lcd.UpdateLayout();
                ContextMenu menu = lcd.Menu!;
                lcd.OpenMenu(menu);
                FrameworkElement face = (FrameworkElement)lcd.Content;
                Assert.Equal(System.Windows.Controls.Primitives.PlacementMode.Custom, menu.Placement);
                Assert.Same(face, menu.PlacementTarget);
                Assert.NotNull(menu.CustomPopupPlacementCallback);
                menu.IsOpen = false;
            }
            finally
            {
                win.Close();
            }
        });
    }

    [Theory]
    [InlineData(true)]    // the display in the bottom 100 px of the work area: the menu goes above
    [InlineData(false)]   // the display high on the screen: below
    public void A_right_click_shows_the_format_menu_off_the_display_on_the_screen(bool low)
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            TransportLcd lcd = new();
            Rect work = SystemParameters.WorkArea;
            Window win = new()
            {
                Content = lcd,
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                SizeToContent = SizeToContent.WidthAndHeight,
                ShowActivated = false,
                Left = work.Left + 200,
                Top = low ? work.Bottom - 70 : work.Top + 100,
            };
            ContextMenu menu = lcd.Menu!;
            try
            {
                win.Show();
                lcd.UpdateLayout();
                FrameworkElement face = (FrameworkElement)lcd.Content;
                // the route of a right click: WPF's own popup service raises ContextMenuOpening on the display and opens the menu unless a handler did
                object service = typeof(FrameworkElement).GetProperty("PopupControlService", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                    .GetValue(null)!;
                System.Reflection.MethodInfo raise = service.GetType().GetMethod("RaiseContextMenuOpeningEvent", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                    [typeof(IInputElement), typeof(double), typeof(double), typeof(bool)])!;
                Point pointer = face.TranslatePoint(new Point(face.ActualWidth / 2, face.ActualHeight / 2), win);   // a click in the middle of the display
                raise.Invoke(service, [face, pointer.X, pointer.Y, true]);
                WpfThread.PumpUntil(() => menu.IsOpen && menu.ActualHeight > 0, leastMs: 100, limitMs: 5000);
                Point a = face.PointToScreen(default), b = face.PointToScreen(new Point(face.ActualWidth, face.ActualHeight));
                Point c = menu.PointToScreen(default), d = menu.PointToScreen(new Point(menu.ActualWidth, menu.ActualHeight));
                Rect display = new(a, b), shown = new(c, d);
                Rect inner = new(display.Left, display.Top + 0.5, display.Width, Math.Max(0, display.Height - 1));
                Assert.False(shown.IntersectsWith(inner), $"the shown menu {shown} lies over the display {display}");
                Assert.Equal(low ? "above" : "below", shown.Bottom <= display.Top + 0.5 ? "above" : "below");
                Assert.True(Math.Abs(shown.Left - display.Left) < 1.5, $"the menu starts at {shown.Left}, the display at {display.Left}");
            }
            catch (Exception exception) { failure = exception; }
            finally
            {
                menu.IsOpen = false;
                win.Close();
            }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }
}
