using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ample.Language;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Pictures of the Keyboard panel in both themes at 100, 125 and 150 % (only when AMPLE_SHOTS_DIR is set), with the letters of the computer keyboard on its keys. Every layout is also
/// measured (<see cref="CutText"/>): the test is red when a text is cut or a button is outside the panel. It shows windows, beside the screen and without taking the focus.
/// </summary>
public sealed class KeyboardPanelShotTests
{
    private const string Strings = "Agjpqy ÉÅ strings", Bass = "ÉÅ bass gjpqy", First = "Agjpqy ÉÅ first song.amplet", Second = "Agjpqy ÉÅ second song.amplet";

    private const string FirstSong = $$"""
        composition "first" { ample 3  tempo 120  master-seed 1 }

        midi-clip line {
          notes 1:0:1:50:90
        }

        synth "{{Strings}}" {
          from line.notes -> notes
          wave saw
        }

        synth "{{Bass}}" {
          from line.notes -> notes
          wave sine
        }

        mixer mix {
          from "{{Strings}}".audio -> audio1
          from "{{Bass}}".audio -> audio2
        }

        master master {
          from mix.audio -> audio
        }

        """;

    private const string SecondSong = """
        composition "second" { ample 3  tempo 120  master-seed 1 }

        gm "Agjpqy ÉÅ choir" {
          program 52
        }

        mixer mix {
          from "Agjpqy ÉÅ choir".audio -> audio1
        }

        master master {
          from mix.audio -> audio
        }

        """;

    private readonly List<string> faults = [];
    private string theme = StudioTheme.Dark;

    [ShotFact]
    public async Task The_Keyboard_panel_is_drawn_in_each_state_and_nothing_is_cut()
    {
        string dir = Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR")!;   // ShotFact skips the test when it is not set
        Directory.CreateDirectory(dir);
        await InEachState(dir);
    }

    /// <summary>The same measure without a window and without pictures: only laid out, so it runs with the other tests.</summary>
    [Fact]
    public Task Nothing_of_the_Keyboard_panel_is_cut_in_any_size() => InEachState(null);

    private async Task InEachState(string? dir)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-keyboard-shot-" + Guid.NewGuid().ToString("N")[..8]);
        using (StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot()))
        {
            foreach (string one in dir is null ? [StudioTheme.Dark] : new[] { StudioTheme.Dark, StudioTheme.Neon })
            {
                theme = one;
                Themed(() => Rest(dir));
                Themed(() => Recording(dir));
                Themed(() => Review(dir, session, folder));
                if (dir is not null) Themed(() => Sounds(dir, session, folder));   // a menu needs a window
            }
        }

        try
        {
            Directory.Delete(folder, true);
        }
        catch (IOException)
        {
            // a file of the project is still held: the next clean-up takes it
        }

        Assert.True(faults.Count == 0, $"{faults.Count} faults:{Environment.NewLine}{string.Join(Environment.NewLine, faults)}");
    }

    private void Themed(Action draw) => WpfThread.Run(() =>
    {
        using InTheme colours = new(theme);
        draw();
    });

    private void Rest(string? dir)
    {
        using Shown shown = new(dir is not null, new KeyboardPanel(Host(() => null, new TakeSession())));
        foreach ((string keyboard, Func<int, char, char> letterAt) in new (string, Func<int, char, char>)[] { ("qwerty", (_, letter) => letter), ("azerty", Azerty) })
        {
            shown.Letters(letterAt);
            Assert.True(shown.Keys.Caps.Count > 20, "no letters on the keys");
            foreach ((double wide, double high) in new[] { (900.0, 260.0), (560, 200) }) Picture(shown, dir, "rest-" + keyboard, wide, high);
        }

        Sweep(shown, dir, "rest");
        int before = shown.Panel.First;
        shown.Panel.Octave(1);
        Assert.Equal(before + 12, shown.Panel.First);
        shown.Letters((_, letter) => letter);
        Assert.Equal('Z', shown.Keys.Caps[shown.Panel.First].Letter);   // the letters go along
        Picture(shown, dir, "octave-higher", 900, 260);
    }

    private void Recording(string? dir)
    {
        TakeSession takes = new();
        using Shown shown = new(dir is not null, new KeyboardPanel(Host(() => null, takes)));
        shown.Letters((_, letter) => letter);
        takes.Toggle();
        Assert.Equal("Waiting for your first note", shown.Panel.StateText);
        Picture(shown, dir, "waiting", 900, 260);
        takes.Hear(Key(Stopwatch.GetTimestamp(), LiveMidiKind.NoteOn, 60, null));
        WpfThread.PumpUntil(
            () =>
            {
                takes.Pump();
                return shown.Panel.StateText.StartsWith("Recording", StringComparison.Ordinal);
            },
            0,
            what: "the recording");
        shown.Panel.MidiLight(60, true);
        foreach ((double wide, double high) in new[] { (900.0, 260.0), (560, 200) }) Picture(shown, dir, "recording", wide, high);
        Sweep(shown, dir, "recording");
        takes.Stop();
    }

    // a take of the first song while the second one is shown: the instrument comes along, one knob has no place there
    private void Review(string? dir, StudioSession session, string folder)
    {
        SongDocument first = Open(session, folder, First, FirstSong), second = Open(session, folder, Second, SecondSong);
        try
        {
            SongDocument now = first;
            TakeSession takes = new() { ShownSong = () => now };
            using Shown shown = new(dir is not null, new KeyboardPanel(Host(() => now, takes)));
            shown.Letters((_, letter) => letter);
            long end = Stopwatch.GetTimestamp(), beat = Stopwatch.Frequency / 2;
            LiveSound sound = new(first.Parsed!.Blocks.Single(b => b.Name == Strings), null, Strings);
            for (int i = 0; i < 16; i++)
            {
                long at = end - ((17 - i) * beat);
                takes.Hear(Key(at, LiveMidiKind.NoteOn, 55 + i, Strings) with { Sound = sound });
                takes.Hear(Key(at + (beat / 2), LiveMidiKind.NoteOff, 55 + i, Strings));
            }

            Assert.True(shown.Panel.KeepPlayed());
            KnobLane Turned(string block) => new(block, "gain", [new KnobPoint(0, -9, 0), new KnobPoint(4, -3, 0)]);
            Take take = takes.Pending! with { Knobs = [Turned(Strings), Turned(Bass)] };
            takes.Discard();
            takes.Keep(take, [], first);   // in no clip yet: it waits in Takes
            now = second;
            Assert.True(shown.Panel.ReopenTake());
            shown.Panel.ShowTarget();
            Assert.Contains($"Not kept: gain of {Bass}", shown.Panel.KeepLines.Does, StringComparison.Ordinal);
            Assert.Contains(Second, shown.Panel.KeepText, StringComparison.Ordinal);
            Assert.StartsWith("Played on " + Strings, shown.Panel.PlayedOnText, StringComparison.Ordinal);
            foreach ((double wide, double high) in new[] { (900.0, 320.0), (900, 240), (560, 300), (560, 200) }) Picture(shown, dir, "review-other-song", wide, high);
            Sweep(shown, dir, "review-other-song");
            shown.Panel.DiscardReviewed();
        }
        finally
        {
            first.Close();
            second.Close();
        }
    }

    // the menu of the instrument with nothing chosen, then the list of General MIDI sounds with the family of the sound of now
    private void Sounds(string? dir, StudioSession session, string folder)
    {
        SongDocument song = Open(session, folder, First, FirstSong);
        try
        {
            using Shown shown = new(dir is not null, new KeyboardPanel(Host(() => song, new TakeSession())) { OwnProgram = 48 });
            shown.Letters((_, letter) => letter);
            shown.Size(900, 260);
            Seen<Flyout>(shown.Panel).First(f => f.ToolTip is "What the keys play").IsChecked = true;
            WpfThread.PumpUntil(() => shown.Panel.Instruments.IsVisible, 0, what: "the menu of the instrument");
            Assert.Equal(("Own sound…", true), shown.Panel.Instruments.Rows[^1]);
            Choices(Root(shown.Panel.Instruments), dir, "instrument-menu");
            Button own = ((Panel)shown.Panel.Instruments.Content).Children.OfType<Button>().Last();
            own.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WpfThread.PumpUntil(() => shown.Panel.SoundRows.Count == 128, 0, 20_000, "the list of sounds");
            ContextMenu menu = (ContextMenu)((MenuItem)shown.Panel.SoundRows[0].Parent).Parent;
            WpfThread.PumpUntil(() => menu.IsVisible, 0, 20_000, "the list of sounds on the screen");
            Choices(Root(menu), dir, "sounds");
            shown.Panel.OwnProgram = 49;   // a button of a Launchkey
            MenuItem marked = shown.Panel.SoundRows[49];
            WpfThread.PumpUntil(() => marked.IsVisible, 0, 20_000, "the family of the sound");
            Assert.True(marked.IsChecked);
            Choices(Root(marked), dir, "sounds-family");
            menu.IsOpen = false;
        }
        finally
        {
            song.Close();
        }
    }

    // every size of a dock at the bottom of the window: only measured, with a picture of what is wrong
    private void Sweep(Shown shown, string? dir, string state)
    {
        foreach (double wide in new[] { 360.0, 480, 560, 640, 760, 900, 1200 })
        {
            for (double high = 180; high <= 320; high += 20)
            {
                shown.Size(wide, high);
                List<string> wrong = [.. CutText.Of(shown.Panel)];
                if (shown.Panel.IsReviewing && !shown.Panel.PlanIsInView) wrong.Add("what Keep does is not on the screen");
                if (wrong.Count == 0) continue;
                faults.AddRange(wrong.Select(w => $"{state}, {theme}, {wide:0} x {high:0}: {w}"));
                Save(shown.Frame, dir, $"wrong-{state}-{wide:0}x{high:0}", 1);
            }
        }
    }

    private void Picture(Shown shown, string? dir, string state, double wide, double high)
    {
        shown.Size(wide, high);
        faults.AddRange(CutText.Of(shown.Panel).Select(w => $"{state}, {theme}, {wide:0} x {high:0}: {w}"));
        foreach (double scale in new[] { 1.0, 1.25, 1.5 }) Save(shown.Frame, dir, $"{state}-{wide:0}x{high:0}", scale);
    }

    private void Choices(FrameworkElement root, string? dir, string state)
    {
        root.UpdateLayout();
        faults.AddRange(CutText.Of(root).Select(w => $"{state}, {theme}: {w}"));
        foreach (double scale in new[] { 1.0, 1.25, 1.5 }) Save(root, dir, state, scale);
    }

    private void Save(FrameworkElement what, string? dir, string name, double scale)
    {
        if (dir is null) return;
        RenderTargetBitmap picture = new(
            (int)Math.Ceiling(what.ActualWidth * scale), (int)Math.Ceiling(what.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        picture.Render(what);
        PngBitmapEncoder png = new();
        png.Frames.Add(BitmapFrame.Create(picture));
        using FileStream file = File.Create(Path.Combine(dir, $"keyboard-{name}-{theme}-{scale * 100:0}.png"));
        png.Save(file);
    }

    private static KeyboardHost Host(Func<SongDocument?> song, TakeSession takes) => new(song)
    {
        Takes = takes,
        Router = _ => { },
        LettersPlay = () => true,
        LiveSound = () => (Strings, string.Empty),
        MidiIn = on => on,
        MidiIsOn = () => true,
        WhyNot = (_, _) => null,
    };

    private static RoutedMidi Key(long at, LiveMidiKind kind, int pitch, string? block) => new(new LiveMidiMessage("Agjpqy ÉÅ keys", kind, 1, pitch, 100, at), LiveTarget.Melody, block);

    private static SongDocument Open(StudioSession session, string folder, string name, string text)
    {
        SongDocument doc = new(session, Path.Combine(folder, name), text.ReplaceLineEndings("\n"));
        WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000, "the parse of " + name);
        Assert.DoesNotContain(doc.Parsed!.Diagnostics, d => d.Severity == Severity.Error);
        return doc;
    }

    // the Belgian and French places: two rows, with the letters and signs that are printed there
    private static char Azerty(int scan, char letter) => letter switch
    {
        'Q' => 'A',
        'W' => 'Z',
        'A' => 'Q',
        'Z' => 'W',
        'M' => ',',
        '2' => 'É',
        '3' => '"',
        '5' => '(',
        '6' => '§',
        '7' => 'È',
        '9' => 'Ç',
        '0' => 'À',
        _ => letter,
    };

    private static FrameworkElement Root(DependencyObject at)
    {
        FrameworkElement top = (FrameworkElement)at;
        for (DependencyObject? up = at; up is not null; up = VisualTreeHelper.GetParent(up)) if (up is FrameworkElement one) top = one;
        return top;
    }

    private static IEnumerable<T> Seen<T>(DependencyObject at)
        where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(at, i);
            if (child is T found) yield return found;
            foreach (T deeper in Seen<T>(child)) yield return deeper;
        }
    }

    // the panel in a window beside the screen: a popup needs one
    private sealed class Shown : IDisposable
    {
        private readonly Window? window;

        public Shown(bool onScreen, KeyboardPanel panel)
        {
            Panel = panel;
            Frame = new Border { Child = panel };
            Frame.SetResourceReference(Border.BackgroundProperty, "Chrome");
            if (onScreen) window = new Window
            {
                Content = Frame,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                SizeToContent = SizeToContent.WidthAndHeight,
                Left = -4000,
                Top = -4000,
            };
            (Frame.Width, Frame.Height) = (900, 260);
            window?.Show();
            panel.Opened();
            Size(900, 260);
        }

        public KeyboardPanel Panel { get; }

        public Border Frame { get; }

        public KeysSurface Keys => Seen<KeysSurface>(Panel).Single();

        public void Letters(Func<int, char, char> letterAt) => Keys.Caps = KeyboardPanel.LettersOf(TypingLayout.TwoRows, Panel.First, Panel.Last, letterAt);

        public void Size(double wide, double high)
        {
            (Frame.Width, Frame.Height) = (wide, high);
            for (int i = 0; i < 3; i++)   // the panel answers its size: a row goes or comes, and then its height is another one
            {
                if (window is null)
                {
                    Frame.Measure(new Size(wide, high));
                    Frame.Arrange(new Rect(0, 0, wide, high));
                }

                Frame.UpdateLayout();
                Frame.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            }
        }

        public void Dispose()
        {
            Panel.Closed();
            Panel.Takes.StopPumping();
            window?.Close();
        }
    }
}
