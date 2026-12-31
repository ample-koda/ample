using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Ample.Serendipity.Controls;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>M25, UX part 6: the Audio Setup window and the guided measurement, without a device.</summary>
public sealed class AudioSetupTests
{
    private const int Rate = 1000;

    /// <summary>A cable: every click comes back after 20 ms, once it is loud enough. It keeps what it was asked.</summary>
    private sealed class Cable(double heardFromDb, float height = 0.5f, float noise = 0) : ILoopbackMachine
    {
        public List<(double Level, int Clicks)> Asked { get; } = [];

        public LoopbackProblem Problem { get; init; }

        public Func<CancellationToken, Task>? Before { get; init; }

        public double? InputMs { get; init; } = 3;

        public string InputId { get; set; } = string.Empty;

        public IReadOnlyList<(string Id, string Name)> Inputs() => Found;

        public IReadOnlyList<(string Id, string Name)> Found { get; init; } = [("line", "Line In (Interface)"), ("cam", "Webcam")];

        public async Task<LoopbackCapture> PlayAsync(double levelDb, int clicks, IProgress<int>? played, CancellationToken cancellationToken)
        {
            Asked.Add((levelDb, clicks));
            if (Before is not null) await Before(cancellationToken);
            if (Problem != LoopbackProblem.None) return new LoopbackCapture([], 0, [], Problem);
            float[] sound = new float[Rate * (clicks + 2)];
            Array.Fill(sound, noise);
            double[] times = [.. Enumerable.Range(1, clicks).Select(i => i * LoopbackTest.Every)];
            foreach (double t in times)
            {
                if (levelDb >= heardFromDb) sound[(int)((t + 0.020) * Rate)] = height;
            }

            played?.Report(clicks);
            OpenOutput open = new OpenOutput(1, "device", Rate, true, false, false, new(OutputShare.Shared, 0, 3, 6, 0, 0, 0));
            return new LoopbackCapture(sound, Rate, times) { Output = new LoopbackOutput(open, 6, InputMs) };
        }
    }

    [Fact]
    public async Task The_clicks_start_quiet_and_stop_rising_when_one_is_heard()
    {
        Cable cable = new(-32);
        LoopbackResult found = await LoopbackTest.RunAsync(cable);
        Assert.Equal([(-40, 1), (-36, 1), (-32, 1), (-32, 10)], cable.Asked);
        Assert.Equal(20, found.RoundTripMs!.Value, 3);
        Assert.Equal("device", found.Output.Open!.DeviceId);
    }

    [Fact]
    public async Task No_click_is_louder_than_the_ceiling()
    {
        Cable open = new(0);
        LoopbackResult found = await LoopbackTest.RunAsync(open);
        Assert.Equal(LoopbackProblem.NothingHeard, found.Problem);
        Assert.Equal(-12, open.Asked.Max(a => a.Level));
        Assert.Equal(0.2512, LoopbackTest.HeightOf(-12), 4);
        Assert.Equal(LoopbackTest.HeightOf(-12), LoopbackTest.HeightOf(0));   // whatever asks
        float[] buffer = new float[2 * 48000 * 2];
        new LoopbackMachine.ClickVoice(48000, 2, 1, LoopbackTest.HeightOf(6)).Render(buffer, 48000 * 2);
        Assert.Equal(0.2512, buffer.Max(), 4);
        Assert.All(buffer.Take(48000), s => Assert.Equal(0f, s));   // half a second of silence first, to hear the noise
    }

    [Fact]
    public async Task Noise_is_no_click_and_an_input_over_full_scale_is_refused()
    {
        Assert.Equal(LoopbackProblem.NothingHeard, (await LoopbackTest.RunAsync(new Cable(-40, height: 0.3f, noise: 0.1f))).Problem);   // 3 times the noise
        Cable loud = new(-40, height: 1f);
        Assert.Equal(LoopbackProblem.TooLoud, (await LoopbackTest.RunAsync(loud)).Problem);
        Assert.Single(loud.Asked);
    }

    [Fact]
    public async Task Nothing_sounds_before_the_person_measures_and_each_step_says_what_to_do()
    {
        Cable cable = new(-40);
        LoopbackGuide guide = new(cable);
        LoopbackResult? told = null;
        guide.Measured += r => told = r;
        await guide.OpenAsync();
        Assert.Equal(("Step 1 of 4: cable", "Line In (Interface)"), (guide.Head, guide.InputName));
        guide.UseInput("cam");
        Assert.Equal(("Webcam", "cam"), (guide.InputName, cable.InputId));
        await guide.NextAsync();
        Assert.Contains("headphones", guide.Text, StringComparison.Ordinal);
        Assert.Contains("-40 to -12 dB", LoopbackGuide.LevelsText, StringComparison.Ordinal);
        Assert.Empty(cable.Asked);
        await guide.NextAsync();
        Assert.Equal((GuideStep.Result, 10), (guide.Step, guide.Played));
        Assert.Equal(11, guide.Correction);   // 20 without the 3 of the input is 17; a take takes off 6 already
        Assert.Same(guide.Result, told);
    }

    [Fact]
    public async Task Stop_ends_the_clicks_and_keeps_no_result()
    {
        TaskCompletionSource playing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool ended = false;
        Cable cable = new(-40)
        {
            Before = async token =>
            {
                playing.SetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, token);
                }
                finally
                {
                    ended = true;
                }
            },
        };
        LoopbackGuide guide = new(cable);
        await guide.OpenAsync();
        await guide.NextAsync();
        Task measuring = guide.NextAsync();
        await playing.Task;
        guide.Stop();
        await measuring;
        Assert.True(ended);
        Assert.Equal((GuideStep.Closed, 1), (guide.Step, cable.Asked.Count));
        Assert.Null(guide.Result);
    }

    [Theory]
    [InlineData(LoopbackProblem.NothingHeard, "No click came back on Line In (Interface). Check the cable and the input, then measure again.")]
    [InlineData(LoopbackProblem.TooLoud, "The input is too loud. Turn it down and measure again.")]
    [InlineData(LoopbackProblem.SongPlays, "The Studio plays something. Stop it, then measure again.")]
    [InlineData(LoopbackProblem.OutputChanged, "The output changed during the measurement. Measure again.")]
    public async Task A_failure_says_what_to_do_and_can_be_tried_again(LoopbackProblem problem, string text)
    {
        LoopbackGuide guide = new(new Cable(-40) { Problem = problem });
        await guide.OpenAsync();
        await guide.NextAsync();
        await guide.NextAsync();
        Assert.Equal((GuideStep.Failed, text), (guide.Step, guide.Text));
        await guide.NextAsync();
        Assert.Equal(GuideStep.Speakers, guide.Step);   // the volume is looked at again first
    }

    // a key does not go through the input: 30 without 12 is an output latency of 18, and a take takes off 12 already
    [Theory]
    [InlineData(30, 12, 12, 6)]
    [InlineData(20, 12, 12, 0)]
    [InlineData(double.NaN, 12, 12, 0)]
    public void The_correction_is_the_output_latency_the_take_does_not_take_off_yet(double trip, double input, double output, double expected) =>
        Assert.Equal(expected, LoopbackGuide.CorrectionOf(trip, input, output));

    private static string Said(double trip, double spread, double? input) =>
        LoopbackGuide.ResultText(new LoopbackResult(trip, spread, 10, 10) { Output = new LoopbackOutput(null, 12, input) });

    [Fact]
    public void The_result_says_what_is_measured_and_what_the_driver_only_tells()
    {
        Assert.Equal("Round trip 30.0 ms (measured). Input 12.0 ms (estimated, from the driver), so the output latency is 18.0 ms (estimated).", Said(30, 0.2, 12));
        Assert.EndsWith("the output latency is 8.0 ms (estimated). A take already takes off 12.0 ms: no correction is needed.", Said(20, 0.2, 12), StringComparison.Ordinal);
        Assert.EndsWith("between 12.0 and 30.0 ms: the driver does not tell how much of it is the input.", Said(30, 0.2, null), StringComparison.Ordinal);
        Assert.Contains("The clicks differ by 3.2 ms", Said(30, 3.2, 12), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_the_delay_of_the_input_no_number_is_offered()
    {
        LoopbackGuide guide = new(new Cable(-40) { InputMs = null });
        await guide.OpenAsync();
        await guide.NextAsync();
        await guide.NextAsync();
        Assert.Equal((GuideStep.Result, null), (guide.Step, guide.Correction));
    }

    [Fact]
    public async Task Without_an_input_the_guide_does_not_go_on()
    {
        LoopbackGuide guide = new(new Cable(-40) { Found = [] });
        await guide.OpenAsync();
        await guide.NextAsync();
        Assert.Equal((GuideStep.Cable, "No input. Connect one, then open this again."), (guide.Step, guide.Text));
    }

    [Fact]
    public void The_fallback_says_why_and_how_big()
    {
        OutputLatencyReport report = new(OutputShare.Shared, 10, 10, 20, 0, 0, 0);
        Assert.Null(AudioSetupWindow.FallbackText(report));
        Assert.Equal("Uses small buffers of 10 ms after dropouts.", AudioSetupWindow.FallbackText(report with { StepsBack = 2, AfterDropouts = true }));
        Assert.Equal(
            "The device refused what was asked. Uses normal buffers of 40 ms. Choose a bigger buffer or another mode.",
            AudioSetupWindow.FallbackText(report with { Share = OutputShare.Safe, PeriodMs = 40, StepsBack = 4 }));
    }

    private static void With(Action<AudioSetupWindow, StudioSettings, StudioAudioOutput, Func<int>> check, ILoopbackMachine? machine = null, string device = "a") => WpfThread.Run(() =>
    {
        using StudioAudioOutput output = StudioAudioOutput.ForTests();
        StudioSettings settings = new();
        settings.Playback.OutputDeviceId = device;
        int applied = 0;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());   // as in the Studio; WpfThread puts the old one back
        AudioSetupWindow window = new(new AudioSetupHost(settings, () => applied++, output)
        {
            Loopback = machine ?? new Cable(-40),
            Devices = () => [("a", "Speakers Agjpqy ÉÅ"), ("b", "Interface")],
            Rate = () => 44100,
            Master = () => "a",
        });
        Wait(window.ListDevicesAsync());
        check(window, settings, output, () => applied);
        window.Close();
    });

    private static void Wait(Task work)
    {
        WpfThread.PumpUntil(() => work.IsCompleted, leastMs: 0);
        work.GetAwaiter().GetResult();
    }

    private static bool IsShown(DependencyObject? at)
    {
        for (; at is not null; at = LogicalTreeHelper.GetParent(at))
        {
            if (at is not Window && at is UIElement { Visibility: not Visibility.Visible }) return false;
        }

        return true;
    }

    private static IEnumerable<T> All<T>(DependencyObject under)
        where T : DependencyObject
    {
        foreach (object child in LogicalTreeHelper.GetChildren(under))
        {
            if (child is T found) yield return found;
            if (child is not DependencyObject node) continue;
            foreach (T below in All<T>(node)) yield return below;
        }
    }

    private static T Named<T>(DependencyObject under, string name)
        where T : FrameworkElement => All<T>(under).Single(e => AutomationProperties.GetName(e) == name);

    private static void Press(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    [Fact]
    public void The_window_and_the_settings_rows_are_the_same_values() => With((window, settings, _, applied) =>
    {
        Named<RadioButton>(window, "Mode: Exclusive").IsChecked = true;
        Named<RadioButton>(window, "Buffer: 5 ms").IsChecked = true;
        Named<RadioButton>(window, "Effects while playing: All effects").IsChecked = true;
        Assert.Equal(("exclusive", 5, "all", 3), (settings.Playback.LiveLatency, settings.Playback.LiveBufferMs, settings.Playback.LiveEffects, applied()));
        Named<RadioButton>(window, "Plugin delay: Short").IsChecked = true;
        Assert.Equal(("short", 4), (settings.Playback.PluginDelay, applied()));
        SettingsCatalog.Items.Single(i => i.Title == "Live buffers").Set(settings, "safe");   // the settings window changed it
        window.Refresh();
        Assert.True(Named<RadioButton>(window, "Mode: Normal").IsChecked);
        Assert.False(IsShown(Named<RadioButton>(window, "Buffer: 5 ms")));   // normal mode has one size
        Assert.True(IsShown(All<TextBlock>(window).Single(t => t.Text == "Normal mode has buffers of 40 ms")));
        Assert.Equal(4, applied());   // showing a value is no change
    });

    private static (string, int, string, string) Choices(StudioSettings s) => (s.Playback.LiveLatency, s.Playback.LiveBufferMs, s.Playback.LiveEffects, s.Playback.PluginDelay);

    private static readonly string[] PresetNames = ["Fastest", "Recommended", "Safe"], StepNames = ["Effects", "Buffer", "Output", "Round trip"];

    private static RadioButton PresetOf(AudioSetupWindow window, string name) => Named<RadioButton>(window, "Settings in one go: " + name);

    [Theory]
    [InlineData("Fastest", "exclusive", "off", "short")]
    [InlineData("Recommended", "small", "fast", "normal")]
    [InlineData("Safe", "safe", "all", "normal")]
    public void A_preset_sets_all_four_and_can_be_undone(string name, string mode, string effects, string delay) => With((window, settings, _, _) =>
    {
        (settings.Playback.LiveLatency, settings.Playback.LiveBufferMs, settings.Playback.LiveEffects, settings.Playback.PluginDelay) = ("small", 10, "off", "short");
        window.Refresh();
        Assert.All(PresetNames, p => Assert.False(PresetOf(window, p).IsChecked));   // own settings are no preset
        PresetOf(window, name).IsChecked = true;
        Assert.Equal((mode, 0, effects, delay), Choices(settings));
        Assert.Equal("a", settings.Playback.OutputDeviceId);
        Assert.True(PresetOf(window, name).IsChecked);
        Press(Named<Button>(window, "Undo"));
        Assert.Equal(("small", 10, "off", "short"), Choices(settings));
        Assert.False(PresetOf(window, name).IsChecked);
    });

    // the arrow keys go through the presets one by one, and each of them is chosen on the way
    [Fact]
    public void Undo_after_two_presets_goes_back_to_the_own_settings_and_a_choice_by_hand_ends_it() => With((window, settings, _, _) =>
    {
        (settings.Playback.LiveLatency, settings.Playback.LiveBufferMs) = ("exclusive", 10);
        window.Refresh();
        PresetOf(window, "Fastest").IsChecked = true;
        PresetOf(window, "Safe").IsChecked = true;
        Press(Named<Button>(window, "Undo"));
        Assert.Equal(("exclusive", 10, "fast", "normal"), Choices(settings));
        PresetOf(window, "Safe").IsChecked = true;
        Named<RadioButton>(window, "Mode: Exclusive").IsChecked = true;
        Assert.Equal(string.Empty, window.Says.Done);
    });

    private static RadioButton StepOf(AudioSetupWindow window, string step) =>
        All<RadioButton>(window).Single(b => AutomationProperties.GetName(b).StartsWith(step + ": ", StringComparison.Ordinal) && b.Parent is SignalPath);

    private static void Open(AudioSetupWindow window, string step) => StepOf(window, step).IsChecked = true;

    [Fact]
    public void A_step_opens_its_own_settings_and_only_those() => With((window, _, _, _) =>
    {
        (string Step, Func<FrameworkElement> Control)[] all =
        [
            ("Effects", () => Named<RadioButton>(window, "Plugin delay: Short")), ("Buffer", () => Named<RadioButton>(window, "Mode: Exclusive")),
            ("Output", () => Named<ComboBox>(window, "Output")), ("Round trip", () => Named<StateButton>(window, "Measure with a cable…")),
        ];
        Assert.True(IsShown(all[1].Control()));   // where the dropouts are
        foreach ((string step, _) in all)
        {
            Open(window, step);
            Assert.Equal([step], all.Where(a => IsShown(a.Control())).Select(a => a.Step));
        }
    });

    // the message is in the details of its step, which can be closed: the step itself says that something is wrong
    [Fact]
    public void A_step_with_a_problem_says_it_while_another_one_is_open() => With(
        (window, _, _, _) =>
        {
            Assert.Equal(PathPart.Buffer, window.Path.Chosen);
            PathState output = window.Path[PathPart.Output];
            Assert.Equal(("Not connected", true, window.Says.Device), (output.Note, output.Warns, output.Tip));
            Assert.False(window.Path[PathPart.Buffer].Warns);
        },
        device: "gone");

    [Fact]
    public void The_steps_and_the_total_show_what_is_known() => With((window, settings, output, _) =>
    {
        Assert.Equal("From key to sound", window.Total);
        AudioMix mix = new(48000, 2);
        output.AttachForTests(mix);
        mix.Add(new Song());
        Assert.NotNull(output.BeginLive());
        settings.Playback.LastLoopback = new LoopbackNote { RoundTripMs = 14.24, Mode = "small", DeviceId = "elsewhere", BufferMs = 3 };
        window.Refresh();
        Assert.Equal("From key to sound: over 40 ms", window.Total);   // the device did not tell its part
        Assert.Contains(All<TextBlock>(window), t => t.Text == "Estimated, without the output. The way from the keyboard to the PC is not in it.");
        Assert.Equal(("40 ms", "set", "Waits"), (window.Path[PathPart.Buffer].Value, window.Path[PathPart.Buffer].How, window.Path[PathPart.Buffer].Note));
        Assert.Equal(("-", "not measured"), (window.Path[PathPart.Output].Value, window.Path[PathPart.Output].How));
        Assert.Equal(("14.2 ms", "Not compared"), (window.Path[PathPart.RoundTrip].Value, window.Path[PathPart.RoundTrip].Note));   // a note of before 0.4
        // how each number is known stands in its step; a step without a number shows no word
        string[] Shown(string step) => [.. All<TextBlock>(StepOf(window, step))
            .Where(t => t.Visibility == Visibility.Visible).Select(t => t.Text)];
        Assert.Equal(["Buffer", "40 ms", "set", "Waits"], Shown("Buffer"));
        Assert.Equal(["Output", "-", "Chosen"], Shown("Output"));
        Assert.Equal(["Round trip", "14.2 ms", "measured", "Not compared"], Shown("Round trip"));
        output.EndLive();
    });

    // without an open live output the buffer of now is not known: that was shown as the same settings (found in a review under Wine, 2026-12-30)
    [Fact]
    public void A_measurement_is_not_called_of_these_settings_while_the_output_of_now_is_not_known() => With((window, settings, output, _) =>
    {
        settings.Playback.LastLoopback = new LoopbackNote { Version = LoopbackNote.Newest, RoundTripMs = 14.24, Mode = "small", DeviceId = "elsewhere", BufferMs = 3 };
        window.Refresh();
        Assert.Equal(("14.2 ms", "Not compared"), (window.Path[PathPart.RoundTrip].Value, window.Path[PathPart.RoundTrip].Note));
        Assert.Contains(All<TextBlock>(window), t => t.Text.StartsWith("Last: 14.2 ms", StringComparison.Ordinal)
            && t.Text.EndsWith(", not compared: the live output is not open", StringComparison.Ordinal));
        AudioMix mix = new(48000, 2);
        output.AttachForTests(mix);
        mix.Add(new Song());
        Assert.NotNull(output.BeginLive());
        // A song plays, so the output keeps its buffers until it stops: the mode of the settings is not the one the open output runs in.
        // Mode and device fit, and the buffer that is open is not the one to compare with (review of #3657)
        Assert.True(output.BuffersWait);
        settings.Playback.LastLoopback = Fitting(settings, output);
        window.Refresh();
        Assert.Equal("Not compared", window.Path[PathPart.RoundTrip].Note);
        Assert.Contains(All<TextBlock>(window), t => t.Text.EndsWith(", not compared: the buffers of the settings wait until the song stops", StringComparison.Ordinal));
        output.EndLive();
    });

    [Fact]
    public void A_measurement_with_the_mode_device_and_buffer_of_the_open_output_is_of_these_settings() => With((window, settings, output, _) =>
    {
        // the plain buffers are what a song plays with: nothing waits, so the open output is the one of the settings
        settings.Playback.LiveLatency = LiveLatencyChoices.Safe;
        output.UseLiveBuffers(LiveLatencyChoices.Safe, 0);
        AudioMix mix = new(48000, 2);
        output.AttachForTests(mix);
        mix.Add(new Song());
        Assert.NotNull(output.BeginLive());
        Assert.False(output.BuffersWait);
        settings.Playback.LastLoopback = Fitting(settings, output);
        window.Refresh();
        Assert.Equal("Same settings", window.Path[PathPart.RoundTrip].Note);
        Assert.Contains("\"round_trip_ms\"", window.MetricsLine(), StringComparison.Ordinal);
        Assert.DoesNotContain(All<TextBlock>(window), t => t.Text.Contains("not compared", StringComparison.Ordinal) || t.Text.Contains("another", StringComparison.Ordinal));
        // the step, the line and the metrics say the same of a measurement with another buffer
        settings.Playback.LastLoopback.QueueMs += 3;
        window.Refresh();
        Assert.Equal("Other settings", window.Path[PathPart.RoundTrip].Note);
        Assert.Contains(All<TextBlock>(window), t => t.Text.EndsWith(", with another buffer", StringComparison.Ordinal));
        Assert.DoesNotContain("round_trip_ms", window.MetricsLine(), StringComparison.Ordinal);
        output.EndLive();
    });

    private static LoopbackNote Fitting(StudioSettings settings, StudioAudioOutput output) => NoteOf(output.Now!, settings.Playback.LiveLatency);

    private static LoopbackNote NoteOf(OpenOutput open, string mode = "small") => new()
    {
        Version = LoopbackNote.Newest,
        RoundTripMs = 14.24,
        Mode = mode,
        DeviceId = open.DeviceId,
        Share = open.Latency.Share,
        AskedMs = open.Latency.AskedMs,
        BufferMs = open.Latency.PeriodMs,
        QueueMs = open.Latency.QueueMs,
        Rate = open.Rate,
    };

    [Fact]
    public void A_measurement_is_compared_with_everything_that_changes_the_way()
    {
        OpenOutput open = new(1, "a", 48000, true, false, false, new(OutputShare.Shared, 0, 3, 6, 0, 0, 0));
        LoopbackNote note = NoteOf(open);
        (string, string) Of(OpenOutput? now) => LoopbackComparison.Of(note, now) is var c ? (c.Label, c.Suffix) : default;
        OutputLatencyReport way = open.Latency;
        Assert.Equal(("Same settings", ""), Of(open));
        Assert.Equal(("Same settings", ""), Of(open with { Opening = 9, Latency = way with { Missed = 4, MeasuredMs = 7, StepsBack = 1, PeriodMs = 3.004 } }));
        Assert.Equal(("Other settings", ", with another output"), Of(open with { DeviceId = "b" }));
        Assert.Equal(("Other settings", ", with another mode"), Of(open with { Latency = way with { Share = OutputShare.Exclusive } }));   // after a step back too
        Assert.Equal(("Other settings", ", with another buffer"), Of(open with { Latency = way with { AskedMs = 5 } }));
        Assert.Equal(("Other settings", ", with another buffer"), Of(open with { Latency = way with { PeriodMs = 5 } }));
        Assert.Equal(("Other settings", ", with another buffer"), Of(open with { Latency = way with { QueueMs = 9 } }));
        Assert.Equal(("Other settings", ", with another output, sample rate"), Of(open with { DeviceId = "b", Rate = 44100 }));
        Assert.Equal(("Not compared", ", not compared: the live output is not open"), Of(null));
        Assert.Equal(("Not compared", ", not compared: the live output is not open"), Of(open with { Live = false }));
        Assert.Equal(("Not compared", ", not compared: the chosen output waits until the song stops"), Of(open with { DeviceWaits = true }));
        Assert.Equal(("Not compared", ", not compared: the buffers of the settings wait until the song stops"), Of(open with { BuffersWait = true }));
        note.Version = 0;
        Assert.Equal(("Not compared", ", not compared: measured with another version"), Of(open));
    }

    [Fact]
    public void A_note_of_before_is_read_and_a_new_one_keeps_how_the_output_was_open()
    {
        LoopbackNote old = System.Text.Json.JsonSerializer.Deserialize<LoopbackNote>("""{"RoundTripMs":21.4,"SpreadMs":0.3,"DeviceId":"a","Mode":"small","BufferMs":3}""")!;
        Assert.Equal((true, 0), (old.IsValid, old.Version));
        OpenOutput open = new(1, "a", 48000, true, false, false, new(OutputShare.Exclusive, 3, 3, 6, 0, 0, 0));
        LoopbackNote back = System.Text.Json.JsonSerializer.Deserialize<LoopbackNote>(System.Text.Json.JsonSerializer.Serialize(NoteOf(open)))!;
        Assert.Equal(LoopbackMatch.Same, LoopbackComparison.Of(back, open).Match);
        back.QueueMs = double.NaN;
        Assert.False(back.IsValid);
    }

    [Fact]
    public void Another_step_stops_the_clicks_and_the_guide_opens_its_own() => With(
        (window, _, _, _) =>
        {
            Wait(window.Guide.OpenAsync());
            Assert.Equal(PathPart.RoundTrip, window.Path.Chosen);
            Open(window, "Buffer");
            Assert.Equal(GuideStep.Cable, window.Guide.Step);   // nothing sounds yet: the guide waits
            Open(window, "Round trip");
            Wait(window.Guide.NextAsync());
            Task measuring = window.Guide.NextAsync();
            Assert.Equal(GuideStep.Measuring, window.Guide.Step);
            Open(window, "Effects");
            Wait(measuring);
            Assert.Equal((GuideStep.Closed, PathPart.Effects), (window.Guide.Step, window.Path.Chosen));
        },
        new Cable(-40) { Before = token => Task.Delay(Timeout.Infinite, token) });

    [Theory]
    [InlineData("Round trip", false)]   // Esc closes the guide, the window stays
    [InlineData("Buffer", true)]        // the guide is out of sight: Esc is for the window
    public void Esc_closes_what_is_in_view(string step, bool closes) => With((window, _, _, _) =>
    {
        bool closed = false;
        window.Closed += (_, _) => closed = true;
        (window.Left, window.Top, window.ShowActivated, window.ShowInTaskbar) = (-9000, 0, false, false);
        window.Show();
        Wait(window.Guide.OpenAsync());
        Open(window, step);
        window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Assert.Equal((closes, GuideStep.Closed), (closed, window.Guide.Step));
    });

    [Fact]
    public void Nothing_is_shown_as_a_number_before_something_is_played() => With((window, _, _, _) =>
    {
        Assert.All(window.Figures, f => Assert.Equal("-", f.Value));
        Assert.Equal("- (counted while you play live)", window.Dropouts);
        Assert.Null(window.MetricsLine());
        Assert.True(IsShown(All<TextBlock>(window).Single(t => t.Text == "Play a key to see the numbers.")));
    });

    [Fact]
    public void A_device_that_is_gone_is_said_and_its_choice_stays() => With(
        (window, settings, _, _) =>
        {
            Assert.Equal("The chosen output is not connected. The default device of Windows plays until it is back.", window.Says.Device);
            Assert.Equal("Chosen device (not connected)", Named<ComboBox>(window, "Output").SelectedItem);
            Assert.Equal("gone", settings.Playback.OutputDeviceId);
        },
        device: "gone");

    [Fact]
    public void No_box_is_empty_before_the_devices_are_listed_and_without_one() => WpfThread.Run(() =>
    {
        using StudioAudioOutput output = StudioAudioOutput.ForTests();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        AudioSetupWindow window = new(new AudioSetupHost(new StudioSettings(), () => { }, output)
        {
            Loopback = new Cable(-40),
            Devices = () => [],
            Rate = () => 44100,
            Master = () => string.Empty,
        });
        string? Shown(string name) => Named<ComboBox>(window, name).SelectedItem as string;
        Assert.Equal("Default device of Windows", Shown("Output"));
        if (Experimental.Perform) Assert.Equal("Off", Shown("Headphone cue"));   // the box is only in a Studio with Perform
        Wait(window.ListDevicesAsync());
        Assert.Equal("No audio output", Shown("Output"));
        if (Experimental.Perform) Assert.Equal("Off", Shown("Headphone cue"));
        Assert.Contains(All<TextBlock>(window), t => t.Text == "Of the device, known while it plays");
        window.Close();
    });

    private sealed class Song : IAudioVoice
    {
        public string Name => "song";

        public bool Render(Span<float> interleaved, int frames) => true;
    }

    [RepoFileFact("src/Ample.Serendipity/Performance/PerformanceWindow.cs")]   // the cue is of Perform
    public void The_headphone_cue_is_chosen_here_and_never_on_the_output_itself() => With((window, settings, _, _) =>
    {
        ComboBox cue = Named<ComboBox>(window, "Headphone cue");
        cue.SelectedIndex = 2;   // Off, a, b
        Assert.Equal("b", settings.Playback.CueDeviceId);
        cue.SelectedIndex = 1;   // the output
        Assert.Equal(("b", 2), (settings.Playback.CueDeviceId, cue.SelectedIndex));
        Assert.Contains(All<InlineMessage>(window), m => m.Text == "The headphone cue is on the output itself, so the audience would hear it. Choose another device.");
    });

    // three buffers were missed and the output opened again: the person still sees them
    [Fact]
    public void The_dropouts_are_counted_through_a_fallback() => With((window, _, output, _) =>
    {
        AudioMix mix = new(48000, 2);
        output.AttachForTests(mix);
        mix.Add(new Song());
        Assert.NotNull(output.BeginLive());
        output.MissedForTests(3);
        window.Refresh();
        Assert.StartsWith("3 since ", window.Dropouts, StringComparison.Ordinal);
        output.EndLive();
    });

    [Fact]
    public void Every_step_of_the_guide_has_a_button_with_the_focus() => With(
        (window, _, _, _) =>
        {
            window.ShowActivated = false;
            (window.Left, window.Top) = (-4000, -4000);
            window.Show();
            string At() => System.Windows.Input.FocusManager.GetFocusedElement(window) is Button b ? AutomationProperties.GetName(b) : string.Empty;
            Wait(window.Guide.OpenAsync());
            Assert.Equal("Next", At());
            Wait(window.Guide.NextAsync());
            Assert.Equal("Measure", At());
            Task measuring = window.Guide.NextAsync();
            Assert.Equal("Stop", At());
            window.Guide.Stop();
            Wait(measuring);
            Assert.Equal("Measure with a cable…", At());
        },
        new Cable(-40) { Before = token => Task.Delay(Timeout.Infinite, token) });

    // 0.5 s is 24000 frames; the first click is at frame 24000 of the second buffer of 16000: 8000 frames into it
    [Fact]
    public void The_time_of_a_click_is_that_of_its_place_in_the_buffer()
    {
        LoopbackMachine.ClickVoice voice = new(48000, 1, 1, 0.1f);
        float[] buffer = new float[16000];
        voice.Render(buffer, 16000);
        long before = System.Diagnostics.Stopwatch.GetTimestamp();
        voice.Render(buffer, 16000);
        long after = System.Diagnostics.Stopwatch.GetTimestamp(), into = System.Diagnostics.Stopwatch.Frequency * 8000 / 48000;
        Assert.InRange(voice.Times[0], before + into, after + into);
    }

    [Fact]
    public void Another_device_under_a_playing_song_waits_until_it_stops() => With((window, _, output, _) =>
    {
        AudioMix mix = new(48000, 2);
        output.AttachForTests(mix);
        mix.Add(new Song());
        window.Refresh();
        Assert.Equal(string.Empty, window.Says.Device);
        output.DeviceId = "b";
        window.Refresh();
        Assert.True(output.DeviceWaits);
        Assert.Equal("What plays now goes on where it started. The new output is used after it stops.", window.Says.Device);
    });

    [Fact]
    public void Small_buffers_under_a_playing_song_wait_until_it_stops() => With((window, _, output, _) =>
    {
        AudioMix mix = new(48000, 2);
        output.AttachForTests(mix);
        mix.Add(new Song());
        Assert.NotNull(output.BeginLive());   // no device is opened again: the song would have a gap
        window.Refresh();
        Assert.Equal("What plays now keeps its buffers. The buffers for live playing come when it stops.", window.Says.Mode);
        Assert.Equal(("Buffer", "40.0 ms", "set"), window.Figures[0]);
        output.EndLive();
    });

    [Fact]
    public void The_audio_thread_has_a_line_and_a_closed_output_has_nothing_to_say() => With((window, _, output, _) =>
    {
        Assert.Equal("-", window.AudioThread);
        output.AttachForTests(new AudioMix(48000, 2));   // a device of the test has no thread that was raised
        window.Refresh();
        Assert.Equal("-", window.AudioThread);
    });

    [Fact]
    public void The_guide_keeps_the_round_trip_and_sets_the_correction_with_a_way_back() => With((window, settings, _, _) =>
    {
        settings.Midi.Take.LatencyOffsetMs = 3;
        Wait(window.Guide.OpenAsync());
        Assert.Equal("Line In (Interface)", Named<ComboBox>(window, "Input").SelectedItem);
        Assert.Equal(["Next"], All<StateButton>(window).Where(b => b.IsPrimary && IsShown(b)).Select(b => b.Text));
        Press(Named<StateButton>(window, "Next"));
        Wait(window.Guide.NextAsync());
        Assert.Equal((20.0, "device", 3.0), (settings.Playback.LastLoopback!.RoundTripMs, settings.Playback.LastLoopback.DeviceId, settings.Playback.LastLoopback.BufferMs));
        LoopbackNote kept = settings.Playback.LastLoopback;
        Assert.Equal((LoopbackNote.Newest, OutputShare.Shared, 0.0, 6.0, Rate), (kept.Version, kept.Share, kept.AskedMs, kept.QueueMs, kept.Rate));
        Press(Named<StateButton>(window, "Set the latency correction to 11 ms"));
        Assert.Equal(11, settings.Midi.Take.LatencyOffsetMs);
        Assert.StartsWith("Latency correction set to 11 ms.", window.Says.Done, StringComparison.Ordinal);
        Press(Named<Button>(window, "Undo"));
        Assert.Equal(3, settings.Midi.Take.LatencyOffsetMs);
    });

    // what stands in the window is not cut at its smallest width: the text wraps, and no text has a height of its own
    [Fact]
    public void No_text_has_a_fixed_height_and_every_control_has_a_name() => With((window, _, _, _) =>
    {
        Assert.All(All<TextBlock>(window), t => Assert.True(double.IsNaN(t.Height)));
        Assert.All(All<Control>(window).Where(c => c is ButtonBase or Selector && IsShown(c)), c =>
            Assert.NotEqual(string.Empty, AutomationProperties.GetName(c)));
        Assert.DoesNotContain(All<StateButton>(window), b => b.IsPrimary && IsShown(b));   // the one main act is of the round trip
        FrameworkElement body = (FrameworkElement)((ScrollViewer)window.Content).Content;
        foreach (string step in StepNames)
        {
            Open(window, step);
            body.Measure(new Size(456, double.PositiveInfinity));
            Assert.InRange(body.DesiredSize.Width, 1, 456);
        }

        Assert.Single(All<StateButton>(window), b => b.IsPrimary && IsShown(b));
    });
}
