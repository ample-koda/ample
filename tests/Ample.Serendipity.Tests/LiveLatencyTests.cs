using System.Diagnostics;
using System.IO;
using Ample.Audio.Live;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>M25 LK4: when the output takes bigger buffers, what it asks of the device, what the loopback test makes of a recording. One test opens the device, without sound.</summary>
public sealed class LiveLatencyTests
{
    private sealed class Clock : TimeProvider
    {
        private long ticks = 1;

        public override long TimestampFrequency => 1000;   // a tick is a millisecond

        public override long GetTimestamp() => ticks;

        public void Pass(int ms) => ticks += ms;
    }

    private static (LatencyGovernor Governor, Clock Clock) Started(string choice)
    {
        Clock clock = new();
        LatencyGovernor governor = new(clock);
        governor.Start(choice);
        clock.Pass(1000);
        return (governor, clock);
    }

    [Fact]
    public void Three_missed_buffers_in_five_seconds_are_one_step_back()
    {
        (LatencyGovernor governor, Clock clock) = Started(LiveLatencyChoices.Small);
        Assert.Equal(new LatencyStep(OutputShare.Shared, 0), governor.Current);
        Assert.False(governor.Observe(1));
        clock.Pass(2000);
        Assert.False(governor.Observe(2));
        clock.Pass(3000);
        Assert.True(governor.Observe(3));   // 5000 ms after the first: just inside
        Assert.Equal(new LatencyStep(OutputShare.Shared, 5), governor.Current);
        Assert.Equal(1, governor.StepsBack);
    }

    [Fact]
    public void Misses_that_lie_further_apart_change_nothing()
    {
        (LatencyGovernor governor, Clock clock) = Started(LiveLatencyChoices.Small);
        for (int missed = 1; missed <= 20; missed++)
        {
            Assert.False(governor.Observe(missed));
            clock.Pass(2501);   // two in any five seconds
        }

        Assert.Equal(0, governor.StepsBack);
    }

    [Fact]
    public void The_first_second_of_an_output_does_not_count()
    {
        Clock clock = new();
        LatencyGovernor governor = new(clock);
        governor.Start(LiveLatencyChoices.Small);
        clock.Pass(999);
        Assert.False(governor.Observe(50));
        clock.Pass(1);
        Assert.False(governor.Observe(50));   // the same fifty, seen before
        Assert.True(governor.Observe(53));
    }

    [Fact]
    public void It_ends_at_the_normal_output_and_starts_at_the_top_again_with_a_new_session()
    {
        (LatencyGovernor governor, Clock clock) = Started(LiveLatencyChoices.Exclusive);
        List<LatencyStep> steps = [governor.Current];
        for (int i = 0; i < 10; i++)
        {
            if (governor.Observe(3)) steps.Add(governor.Current);
            governor.Opened();
            clock.Pass(1000);
        }

        LatencyStep[] expected =
        [
            new(OutputShare.Exclusive, 3), new(OutputShare.Exclusive, 5), new(OutputShare.Exclusive, 10),
            new(OutputShare.Shared, 10), new(OutputShare.Safe, 0),
        ];
        Assert.Equal(expected, steps);
        Assert.False(governor.StepBack());
        governor.Start(LiveLatencyChoices.Exclusive);
        Assert.Equal(expected[0], governor.Current);
        Assert.Equal(0, governor.StepsBack);
    }

    [Theory]
    [InlineData("small", "small")]
    [InlineData("exclusive", "exclusive")]
    [InlineData("safe", "safe")]
    [InlineData("asio", "small")]
    [InlineData(null, "small")]
    public void A_choice_from_a_file_is_a_known_one(string? given, string expected)
    {
        Assert.Equal(expected, LiveLatencyChoices.Known(given));
        Assert.Equal(OutputShare.Safe, LatencyGovernor.LadderOf(given)[^1].Share);
    }

    // an engine at 48 kHz that takes 128 to 480 frames in steps of 32: 5 ms is 240 frames, 8 steps; 4 ms is 192; 1 ms would be 48
    [Theory]
    [InlineData(0, 128)]
    [InlineData(1, 128)]
    [InlineData(4, 192)]
    [InlineData(5, 256)]
    [InlineData(10, 480)]
    [InlineData(20, 480)]
    public void The_period_is_one_the_engine_takes(double ms, int expected) =>
        Assert.Equal(expected, LowLatencyOutput.PeriodFor(ms, 48000, 32, 128, 480, 480));

    [Fact]
    public void An_engine_without_units_gets_its_normal_period_and_two_periods_wait()
    {
        Assert.Equal(480, LowLatencyOutput.PeriodFor(3, 48000, 0, 0, 0, 480));
        Assert.Equal(256, LowLatencyOutput.QueueFor(128, 1056));
        Assert.Equal(200, LowLatencyOutput.QueueFor(128, 200));
    }

    [Theory]
    [InlineData(DeviceSampleFormat.Int16, new byte[] { 0xFF, 0x7F, 0x01, 0x80, 0x00, 0x40 })]
    [InlineData(DeviceSampleFormat.Int24, new byte[] { 0xFF, 0xFF, 0x7F, 0x01, 0x00, 0x80, 0x00, 0x00, 0x40 })]
    [InlineData(DeviceSampleFormat.Int24In32, new byte[] { 0, 0xFF, 0xFF, 0x7F, 0, 0x01, 0x00, 0x80, 0, 0x00, 0x00, 0x40 })]
    [InlineData(DeviceSampleFormat.Int32, new byte[] { 0xFF, 0xFF, 0xFF, 0x7F, 0x01, 0, 0, 0x80, 0, 0, 0, 0x40 })]
    [InlineData(DeviceSampleFormat.Float32, new byte[] { 0, 0, 0, 0x40, 0, 0, 0x80, 0xBF, 0, 0, 0, 0x3F })]
    public void Samples_are_written_in_the_format_of_the_device(DeviceSampleFormat format, byte[] expected)
    {
        byte[] made = new byte[expected.Length];
        DeviceSamples.Write([2f, -1f, 0.5f], format, made);   // over full scale is held at it, except as float: the mix holds that
        Assert.Equal(expected, made);
    }

    [Fact]
    public void A_format_is_described_as_windows_wants_it()
    {
        byte[] made = DeviceSamples.Describe(DeviceSampleFormat.Int24In32, 48000, 2);
        Assert.Equal(40, made.Length);
        Assert.Equal(0xFFFE, BitConverter.ToUInt16(made, 0));
        Assert.Equal(2, BitConverter.ToUInt16(made, 2));
        Assert.Equal(48000, BitConverter.ToInt32(made, 4));
        Assert.Equal(384000, BitConverter.ToInt32(made, 8));   // 48000 frames of 8 bytes
        Assert.Equal(8, BitConverter.ToUInt16(made, 12));
        Assert.Equal(32, BitConverter.ToUInt16(made, 14));
        Assert.Equal(22, BitConverter.ToUInt16(made, 16));
        Assert.Equal(24, BitConverter.ToUInt16(made, 18));
        Assert.Equal(3u, BitConverter.ToUInt32(made, 20));
        Assert.Equal(new Guid("00000001-0000-0010-8000-00aa00389b71"), new Guid(made.AsSpan(24, 16)));
    }

    [Fact]
    public void A_click_is_found_where_it_starts_and_its_ringing_is_not_another()
    {
        float[] sound = new float[10000];
        for (int i = 0; i < 300; i++) sound[1000 + i] = 0.6f;
        for (int i = 0; i < 300; i++) sound[1400 + i] = 0.4f;   // an echo within the gap
        for (int i = 0; i < 300; i++) sound[6000 + i] = -0.5f;
        for (int i = 0; i < 300; i++) sound[8500 + i] = 0.1f;   // under a third of the peak
        Assert.Equal([1.0, 6.0], LoopbackTest.Onsets(sound, 1000, 2));
        Assert.Empty(LoopbackTest.Onsets(new float[1000], 1000, 2));
    }

    [Fact]
    public void The_round_trip_is_the_middle_of_the_clicks_that_came_back()
    {
        LoopbackResult found = LoopbackTest.Compare([0, 0.5, 1.0, 1.5], [0.010, 0.512, 1.020, 1.95]);   // the last one took 450 ms: that is no answer
        Assert.Equal(12, found.RoundTripMs!.Value, 6);
        Assert.Equal(10, found.SpreadMs, 6);
        Assert.Equal((3, 4), (found.Heard, found.Played));
    }

    [Fact]
    public void Too_few_clicks_give_no_figure()
    {
        LoopbackResult found = LoopbackTest.Compare([0, 0.5, 1.0], [0.010]);
        Assert.Null(found.RoundTripMs);
        Assert.Equal((LoopbackProblem.NothingHeard, 1, 3), (found.Problem, found.Heard, found.Played));
    }

    // a queue of 6 ms: 7 ms between two fills is a dropout, 5 ms is not; the 40 ms of plain playback would hide it
    [Fact]
    public void Dropouts_are_measured_against_the_small_queue_also_after_a_play_resets_the_meter()
    {
        AudioLoad load = new() { QueueMs = 6 };
        load.Reset(40);
        long ms = Stopwatch.Frequency / 1000, at = 1000 * ms;
        load.Record(at, at, 128, 48000);
        load.Record(at + (5 * ms), at + (5 * ms), 128, 48000);
        Assert.Equal(0, load.Dropouts);
        load.Record(at + (12 * ms), at + (12 * ms), 128, 48000);
        Assert.Equal(1, load.Dropouts);
        load.QueueMs = 0;
        load.Reset(40);
        load.Record(at, at, 128, 48000);
        load.Record(at + (30 * ms), at + (30 * ms), 128, 48000);
        Assert.Equal(0, load.Dropouts);
    }

    [Theory]
    [InlineData("small", 0, new[] { 0.0, 5, 10 })]
    [InlineData("small", 5, new[] { 5.0, 10 })]
    [InlineData("exclusive", 5, new[] { 5.0, 10, 10 })]
    [InlineData("exclusive", 10, new[] { 10.0, 10 })]
    [InlineData("safe", 10, new double[0])]
    public void The_chosen_buffer_is_the_smallest_that_is_asked_for(string mode, int smallest, double[] asked)
    {
        IReadOnlyList<LatencyStep> steps = LatencyGovernor.LadderOf(mode, smallest);
        Assert.Equal(asked, steps.SkipLast(1).Select(s => s.PeriodMs));
        Assert.Equal(OutputShare.Safe, steps[^1].Share);   // the way out is always there
    }

    [Fact]
    public void A_step_back_for_dropouts_is_told_apart_from_a_device_that_refuses()
    {
        (LatencyGovernor governor, Clock clock) = Started(LiveLatencyChoices.Small);
        governor.StepBack();   // the device refused the smallest buffer
        Assert.False(governor.AfterDropouts);
        clock.Pass(2000);
        Assert.True(governor.Observe(LatencyGovernor.Most));
        Assert.True(governor.AfterDropouts);
        governor.Start(LiveLatencyChoices.Small);   // back to small buffers
        Assert.Equal((false, 0), (governor.AfterDropouts, governor.StepsBack));
    }

    [Fact]
    public void Plain_playback_keeps_its_forty_milliseconds()
    {
        using StudioAudioOutput output = StudioAudioOutput.ForTests();
        Assert.Equal(40, output.OutputLatency.TotalMilliseconds);
        Assert.Equal(new OutputLatencyReport(OutputShare.Safe, 40, 40, 40, 0, 0, 0), output.Latency);
    }

    [Fact]
    public void Only_the_shared_output_makes_the_low_latency_output()
    {
        string source = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity");
        string[] makers = [.. Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains("new LowLatencyOutput(", StringComparison.Ordinal))
            .Select(Path.GetFileName)!];
        Assert.Equal(["StudioAudioOutput.cs"], makers);   // the file OneAudioOutputTests allows to open a device
    }

    private sealed class Silence(WaveFormat format) : IWaveProvider, IDisposable
    {
        public CountdownEvent Read3 { get; } = new(3);

        public WaveFormat WaveFormat => format;

        public int Read(byte[] buffer, int offset, int count)
        {
            Array.Clear(buffer, offset, count);
            if (!Read3.IsSet) Read3.Signal();
            return count;
        }

        public void Dispose() => Read3.Dispose();
    }

    [AudioDeviceFact]
    public void Small_buffers_open_while_the_devices_are_listed()
    {
        using MMDeviceEnumerator devices = new();   // of NAudio, as the list of Audio Setup
        using MMDevice device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        using AudioClient probe = device.AudioClient;
        using LowLatencyOutput output = new(device.ID, new LatencyStep(OutputShare.Shared, 0));
        output.Init(new SilenceProvider(WaveFormat.CreateIeeeFloatWaveFormat(probe.MixFormat.SampleRate, probe.MixFormat.Channels)));
        Assert.True(output.PeriodMs > 0);
        output.Stop();
        Assert.NotEmpty(devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active));   // the list still works
    }

    // in Wine every GetDevice gives the same object: the output let go of the one the Studio still held, and the keys stayed silent
    [AudioDeviceTheory]
    [InlineData(LiveLatencyChoices.Small)]
    [InlineData(LiveLatencyChoices.Exclusive)]
    [InlineData(LiveLatencyChoices.Safe)]
    public void Live_playing_opens_in_every_mode_also_where_the_device_refuses_small_buffers(string mode)
    {
        using StudioAudioOutput output = StudioAudioOutput.ForTests();
        output.SilentDevice = true;
        output.LiveLatency = mode;
        Assert.NotNull(output.BeginLive());
        Assert.True(output.IsOpen);
        output.EndLive();
        Assert.NotNull(output.BeginLive());   // and again
    }

    [AudioDeviceFact]
    public void The_device_of_another_owner_lives_on_after_the_low_latency_output()
    {
        using MMDevice held = AudioDevices.Open(null);
        using AudioClient probe = held.AudioClient;
        WaveFormat format = WaveFormat.CreateIeeeFloatWaveFormat(probe.MixFormat.SampleRate, probe.MixFormat.Channels);
        using (LowLatencyOutput output = new(held.ID, new LatencyStep(OutputShare.Shared, 10)))
        {
            _ = Record.Exception(() => output.Init(new SilenceProvider(format)));   // a refused step lets go of the device too
        }

        Assert.NotEmpty(held.ID);
        using AudioClient next = held.AudioClient;
    }

    // holds the rule on a machine without a sound device, and on Windows, where nothing may be seen of a break
    [Fact]
    public void A_device_that_is_let_go_for_good_is_an_object_of_our_own()
    {
        string source = File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity", "Playback", "LowLatencyOutput.cs"));
        Assert.Contains("int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out nint device);", source, StringComparison.Ordinal);
        Assert.Contains("IMMDevice device = Own<IMMDevice>(found);", source, StringComparison.Ordinal);
    }

    [ExclusiveDeviceFact]
    public void After_exclusive_mode_the_device_is_free_at_once()
    {
        using MMDeviceEnumerator devices = new();
        using MMDevice device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        using LowLatencyOutput output = new(device.ID, new LatencyStep(OutputShare.Exclusive, 0));
        using AudioClient probe = device.AudioClient;
        using Silence silence = new(WaveFormat.CreateIeeeFloatWaveFormat(probe.MixFormat.SampleRate, probe.MixFormat.Channels));
        output.Init(silence);
        output.Play();
        Assert.True(silence.Read3.Wait(TimeSpan.FromSeconds(10)));   // it plays
        output.Stop();
        using AudioClient next = device.AudioClient;
        next.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.None, 400_000, 0, next.MixFormat, Guid.Empty);   // it throws "in use" while the device is held
    }

    [Fact]
    public void The_settings_hold_the_live_choices_to_known_ones()
    {
        PlaybackSettings settings = new() { LiveLatency = "asio", KeysPressure = "7", PadsPressure = "nonsense", LiveEffects = "wet", LiveBufferMs = 7 };
        settings.Normalize();
        Assert.Equal((LiveLatencyChoices.Small, "Sound", "Volume"), (settings.LiveLatency, settings.KeysPressure, settings.PadsPressure));
        Assert.Equal(LiveEffectChoices.Fast, settings.LiveEffects);
        Assert.Equal(0, settings.LiveBufferMs);
        StudioSettings studio = new();
        SettingItem effects = SettingsCatalog.Items.Single(i => i.Title == "Effects while playing");
        effects.Set(studio, "all");
        Assert.Equal(("all", 3), (studio.Playback.LiveEffects, effects.Choices!().Count));
        SettingItem pads = SettingsCatalog.Items.Single(i => i.Title == "Pad pressure"), buffers = SettingsCatalog.Items.Single(i => i.Title == "Live buffers");
        pads.Set(studio, "Roll");
        buffers.Set(studio, "exclusive");
        Assert.Equal((LivePressure.Roll, "exclusive"), (PlaybackSettings.PressureOf(studio.Playback.PadsPressure, LivePressure.Volume), studio.Playback.LiveLatency));
        Assert.Equal(5, pads.Choices!().Count);
        Assert.Equal(3, buffers.Choices!().Count);
    }
}
