using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ample.Serendipity.MidiLive;
#if EXPERIMENTAL
using Ample.Serendipity.Performance;
#endif
#if EXPERIMENTAL
using Ample.Serendipity.Playback;
#endif
using static Ample.Serendipity.Tests.PortsFakes;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Pictures of the windows of M25 in both themes at 100, 125 and 150 % (only when AMPLE_SHOTS_DIR is set). The ports are invented; one has "Agjpqy ÉÅ" in its name, to
/// see that no letter is cut. No window is shown.
/// </summary>
public sealed class MidiShotTests
{
    private const string Probe = "Agjpqy ÉÅ Stage Piano";

#if EXPERIMENTAL
    [ShotFact]
    public void The_windows_of_live_MIDI_are_drawn_in_both_themes() => WpfThread.Run(() =>
    {
        string dir = Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR")!;   // ShotFact skips the test when it is not set
        Directory.CreateDirectory(dir);
        try
        {
            foreach (string theme in new[] { StudioTheme.Dark, StudioTheme.Neon })
            {
                using InTheme colours = new(theme);
                Devices(dir, theme, "devices-empty", 0, 900);
                Devices(dir, theme, "devices-off", 1, 900, on: false);
                Devices(dir, theme, "devices", 4, 900);
                Devices(dir, theme, "devices-narrow", 4, 480);
                Devices(dir, theme, "devices-busy", 4, 900, "Borrowed Pads");
                Devices(dir, theme, "devices-gone", 4, 900, "Old Agjpqy ÉÅ");
                Pads(dir, theme);
                Monitor(dir, theme);
                foreach (PathPart part in Enum.GetValues<PathPart>()) AudioSetup(dir, theme, part, 604);
                AudioSetup(dir, theme, PathPart.Buffer, 464);
                AudioSetup(dir, theme, PathPart.Buffer, 464, plays: true);
                AudioSetup(dir, theme, PathPart.RoundTrip, 604, plays: true);
                Controllers(dir, theme);
                Keyboard(dir, theme);
                Perform(dir, theme);
            }
        }
        finally
        {
            KnobLearn.Use(null);
        }
    });
#endif

#if EXPERIMENTAL
    // the chosen output is gone: a step with a warning beside the open one
    private static void AudioSetup(string dir, string theme, PathPart part, double width, bool plays = false)
    {
        using StudioAudioOutput output = StudioAudioOutput.ForTests();
        StudioSettings settings = new();
        settings.Playback.OutputDeviceId = "gone";
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());   // the list comes back to this thread
        if (plays)
        {
            AudioMix mix = new(48000, 2);
            output.AttachForTests(mix);
            mix.Add(new Still());
            output.BeginLive();
            settings.Playback.LastLoopback = new LoopbackNote { RoundTripMs = 114.24, Mode = "small", DeviceId = "a", BufferMs = 3 };
        }

        AudioSetupWindow window = new(new AudioSetupHost(settings, () => { }, output) { Devices = () => [("a", Probe)], Rate = () => 48000, Master = () => "a" });
        Task listed = window.ListDevicesAsync();
        WpfThread.PumpUntil(() => listed.IsCompleted, leastMs: 0);
        listed.GetAwaiter().GetResult();
        window.ShowStep(part);
        Save(window, dir, theme, $"audio-setup-{part}-{width}{(plays ? "-plays" : string.Empty)}".ToLowerInvariant(), width, null);
        if (plays) output.EndLive();
    }

    private sealed class Still : IAudioVoice
    {
        public string Name => "still";

        public bool Render(Span<float> interleaved, int frames) => true;
    }
#endif

    private static Backend Machine(int ports)
    {
        Backend machine = new();
        if (ports >= 1) machine.In.Add(Probe);
        if (ports >= 4) machine.In.AddRange(["Launchkey Mini MK4 37", "MIDIIN2 (Launchkey Mini MK4 37)", "Borrowed Pads"]);
        machine.Busy.Add("Borrowed Pads");
        if (ports >= 1) machine.Out.Add(Probe);
        if (ports >= 4) machine.Out.AddRange(["Launchkey Mini MK4 37", "MIDIOUT2 (Launchkey Mini MK4 37)"]);
        return machine;
    }

    private static void Devices(string dir, string theme, string name, int count, double width, string? chosen = null, bool on = true)
    {
        MidiSettings settings = new() { On = on, ClockInPort = count >= 4 ? "Launchkey Mini MK4 37" : string.Empty, FollowClock = count >= 4 };
        if (count >= 4) settings.PortOf("Old Agjpqy ÉÅ");
        Dictionary<string, MidiOutSetting>? sent = count == 0 ? null : [];
        if (count >= 4) sent!["bassline"] = new MidiOutSetting { Port = Probe, Channel = 3 };
        using MidiPorts ports = new(Machine(count), watched: false);
        using IDisposable? open = on ? ports.Open() : null;
        MidiDevicesPanel panel = new(new MidiDevicesHost
        {
            Ports = ports,
            Settings = settings,
            Changed = () => { },
            Clips = () => ["lead", "chords"],
            Outputs = () => sent,
            WhySilent = _ => new ClipProblem("\"bassline\" is not sent: its notes have an error. Unknown operator transpoze (line 14).", 14, true),
            Clock = () => count >= 4 ? "Clock: Launchkey Mini MK4 37, 118.0 BPM" : "120.0 BPM",
            Profile = () => count >= 4 ? "Connected" : "Not connected",
        });
        panel.Opened();
        if (chosen is not null) panel.Choose(chosen);
        SavePanel(panel, dir, theme, name, width, 280);
        panel.Closed();
    }

    private static void Pads(string dir, string theme)
    {
        using MidiPorts ports = new(Machine(4), watched: false);
        ports.Refresh();
        foreach ((string name, Ample.Language.BlockNode? kit) in new[] { ("pads", Song("drums beat {\n}\n").Blocks[0]), ("pads-general-midi", null) })
        {
            MidiSettings settings = new();
            settings.GivePad("kit", 40, 49);
            PadMappingPanel panel = new(new PadMappingHost { Ports = ports, Settings = settings, Changed = () => { }, Kit = () => (kit, "kit") });
            panel.Hit(38, 96);
            panel.Pads.Hit(panel.Pads.Layout.PadOf(38), 96);
            SavePanel(panel, dir, theme, name, 760, 260);
        }
    }

    private static void Monitor(string dir, string theme)
    {
        Backend machine = Machine(4);
        using MidiPorts ports = new(machine, watched: false);
        MidiMonitorPanel panel = new(ports, null);
        SavePanel(panel, dir, theme, "monitor-empty", 900, 200);
        panel.Opened();
        Backend.Input keys = machine.Live(Probe), launchkey = machine.Live("Launchkey Mini MK4 37");
        keys.Send(0x90, 60, 100);
        keys.Send(0x80, 60, 40);
        launchkey.Send(0x99, 36, 127);
        launchkey.Send(0xA9, 36, 80);
        launchkey.Send(0xE0, 0, 80);
        ports.Send(Probe, [0x92, 60, 100]);
        keys.SysEx([0xF0, .. Enumerable.Range(0, 90).Select(i => (byte)i), 0xF7]);
        panel.ShowNew();
        SavePanel(panel, dir, theme, "monitor", 900, 280);
        panel.Pause(true);
        SavePanel(panel, dir, theme, "monitor-narrow-paused", 480, 220);
        panel.Closed();
    }

    private static void Controllers(string dir, string theme)
    {
        KnobLearn.Use(null);
        Draw(new Border { Child = new MappingsPanel(new MappingsHost()), Background = (Brush)Application.Current.Resources["Chrome"] }, dir, theme, "mappings-empty", 480, 180);
        Knob cutoff = new("Cutoff", 430, 20, 2000, "Hz", 0, log: true), resonance = new("Resonance", 35, 0, 100, "%", 0);
        KnobLearn.Attach(cutoff, new LearnTarget("bassline", "cutoff"));   // the units come from the block
        KnobLearn.Attach(resonance, new LearnTarget("Agjpqy lead", "resonance"));
        KnobLearn.Use("""
            {"1:21": {"block": "bassline", "name": "cutoff"}, "16:85": {"block": "Agjpqy lead", "name": "resonance", "encoding": "relative64"},
            "16:117": {"command": "record"}}
            """);
        MappingsPanel panel = new(new MappingsHost());
        Draw(new Border { Child = panel, Background = (Brush)Application.Current.Resources["Chrome"] }, dir, theme, "mappings-narrow", 480, 180);
        panel = new(new MappingsHost());
        panel.Choose(new LearnTarget("bassline", "cutoff"));
        Draw(new Border { Child = panel, Background = (Brush)Application.Current.Resources["Chrome"] }, dir, theme, "mappings", 900, 280);
        GC.KeepAlive(cutoff);
        GC.KeepAlive(resonance);
    }

    private static void Keyboard(string dir, string theme)
    {
        KeyboardPanel window = new(new KeyboardHost(() => null) { LiveSound = () => ("bassline", string.Empty), MidiIn = on => on });
        Draw(new Border { Child = window, Background = (Brush)Application.Current.Resources["Chrome"] }, dir, theme, "keyboard-small", 560, 180);
        window = new(new KeyboardHost(() => null) { LiveSound = () => ("bassline", string.Empty), MidiIn = on => on });
        long now = Stopwatch.GetTimestamp(), beat = Stopwatch.Frequency / 2;
        for (int i = 0; i < 8; i++)
        {
            long at = now - ((9 - i) * beat);
            window.Takes.Hear(new RoutedMidi(new LiveMidiMessage(Probe, LiveMidiKind.NoteOn, 1, 60 + (i * 2), 100, at), LiveTarget.Melody, null));
            window.Takes.Hear(new RoutedMidi(new LiveMidiMessage(Probe, LiveMidiKind.NoteOff, 1, 60 + (i * 2), 0, at + (beat / 2)), LiveTarget.Melody, null));
        }

        Assert.True(window.KeepPlayed());
        window.ShowTarget();
        Draw(new Border { Child = window, Background = (Brush)Application.Current.Resources["Chrome"] }, dir, theme, "keyboard-take", 900, 280);
        KeepLines(dir, theme);
        InstrumentList list = new();
        list.Show(
            [new("lead", "synth"), new("Agjpqy ÉÅ bassline", "plugin-instrument"), new("bells", "tracker", "Its plugins run for the song."),
                .. Enumerable.Range(1, 12).Select(i => new KeysInstrument("part " + i, "gm"))],
            "Agjpqy ÉÅ bassline",
            "Acoustic Grand Piano");
        Draw(new Border { Child = list, Background = (Brush)Application.Current.Resources["Chrome"] }, dir, theme, "keyboard-instruments", 320, 260);
        list = new();
        list.Show([], null, "Acoustic Grand Piano");
        Draw(new Border { Child = list, Background = (Brush)Application.Current.Resources["Chrome"] }, dir, theme, "keyboard-instruments-empty", 320, 70);
        window.Closed();
    }

    // the line of the review: what Keep writes, and what will sound different
    private static void KeepLines(string dir, string theme)
    {
        const string text = "composition \"k\" { ample 4 tempo 120 master-seed 1 }\n\nmidi-clip line {\n  notes 1:0:1:50:90\n  sustain on\n}\n\n"
            + "synth Agjpqy {\n  wave sine\n  from line.notes -> notes\n}\n\nsequencer groove {\n}\n\nmixer mix {\n  from Agjpqy.audio -> audio1\n}\n\nmaster master {\n  from mix.audio -> audio\n}\n";
        string folder = Directory.CreateTempSubdirectory("ample-keep-shot-").FullName;
        using (StudioSession session = Task.Run(() => StudioSession.OpenAsync(Path.Combine(folder, "p"), StudioSession.FindAmpleRoot())).GetAwaiter().GetResult())
        {
            SongDocument doc = new(session, Path.Combine(folder, "p", "keep.amplet"), text);
            WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
            (string, string?, bool)[] cases = [("own", null, false), ("block", "Agjpqy", false), ("differs", "groove", false), ("clip-only", null, true)];
            foreach ((string name, string? block, bool clipOnly) in cases)
            {
                KeyboardPanel window = new(new KeyboardHost(() => doc) { LiveSound = () => (block ?? "Acoustic Grand Piano", string.Empty), MidiIn = on => on });
                window.Takes.Settings.Connect = clipOnly ? TakeSettings.ConnectOff : TakeSettings.ConnectAuto;
                long now = Stopwatch.GetTimestamp(), beat = Stopwatch.Frequency / 2;
                window.Takes.Hear(new RoutedMidi(new LiveMidiMessage(Probe, LiveMidiKind.NoteOn, 1, 60, 100, now - (4 * beat)), LiveTarget.Melody, block));
                window.Takes.Hear(new RoutedMidi(new LiveMidiMessage(Probe, LiveMidiKind.NoteOff, 1, 60, 0, now - (3 * beat)), LiveTarget.Melody, block));
                Assert.True(window.KeepPlayed());
                Draw(new Border { Child = window, Background = (Brush)Application.Current.Resources["Chrome"] }, dir, theme, "keyboard-keep-" + name, 900, 300);
                window.DiscardReviewed();
                window.Closed();
            }

            doc.Close();
        }

        TestFolders.DeleteWhenFree(folder);
    }

#if EXPERIMENTAL
    private static void Perform(string dir, string theme)
    {
        (MidiPorts was, Backend machine) = (LiveMidi.Ports, Machine(4));
        using MidiPorts ports = new(machine, watched: false);
        LiveMidi.Ports = ports;
        try
        {
            PerformanceHost host = new("song", [], PlayMode.Fuse, _ => (null, null), _ => null, (_, _) => { });
            PerformanceWindow window = new(PerformanceLayout.Empty, host);
            window.ListenToDevices();
            ControllerStrip strip = window.Strip;
            foreach ((string name, bool mapping) in new[] { ("perform-strip", false), ("perform-strip-map", true) })
            {
                window.SetMapping(mapping);
                (strip.Parent as Panel)?.Children.Remove(strip);
                Border panel = new() { Child = strip, Background = PerformancePalette.Back };
                TextElement.SetForeground(panel, PerformancePalette.Text);
                Draw(panel, dir, theme, name, 1200, null);
                panel.Child = null;
                strip.Fold(false);
                DockPanel back = new();
                back.Children.Add(strip);
            }

            window.Close();
        }
        finally
        {
            LiveMidi.Ports = was;
        }
    }
#endif

    private static void SavePanel(UserControl panel, string dir, string theme, string name, double width, double height)
    {
        Border host = new() { Child = panel };
        host.SetResourceReference(Border.BackgroundProperty, "Chrome");
        Draw(host, dir, theme, name, width, height);
        host.Child = null;
    }

    // the content of the window without the window, with what it would inherit from it
    private static void Save(Window window, string dir, string theme, string name, double width, double? height)
    {
        UIElement content = (UIElement)window.Content;
        window.Content = null;
        Border host = new() { Child = content };
        host.SetResourceReference(Border.BackgroundProperty, "Chrome");
        host.SetResourceReference(TextElement.ForegroundProperty, "Text");
        TextElement.SetFontFamily(host, window.FontFamily);
        TextElement.SetFontSize(host, window.FontSize);
        Draw(host, dir, theme, name, width, height);
        host.Child = null;
        window.Close();
    }

    private static void Draw(Border host, string dir, string theme, string name, double width, double? height)
    {
        foreach (double scale in new[] { 1.0, 1.25, 1.5 })
        {
            host.LayoutTransform = Transform.Identity;
            host.Width = width;
            host.Height = height ?? double.NaN;
            host.Measure(new Size(width, height ?? double.PositiveInfinity));
            host.Height = Math.Ceiling(height ?? host.DesiredSize.Height);   // a whole number: no half line at the bottom of the picture
            host.Measure(new Size(width, host.Height));
            host.Arrange(new Rect(host.DesiredSize));
            host.UpdateLayout();
            WpfThread.PumpUntil(() => true, 0);
            RenderTargetBitmap picture = new(
                (int)Math.Ceiling(host.ActualWidth * scale), (int)Math.Ceiling(host.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            picture.Render(host);
            PngBitmapEncoder png = new();
            png.Frames.Add(BitmapFrame.Create(picture));
            using FileStream file = File.Create(Path.Combine(dir, $"{name}-{theme}-{scale * 100:0}.png"));
            png.Save(file);
        }
    }
}
