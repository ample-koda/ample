using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Ample.Serendipity.Playback;

/// <summary>Why a measurement with a cable gave no figure.</summary>
public enum LoopbackProblem
{
    /// <summary>It gave one.</summary>
    None,

    /// <summary>No click came back, or too few.</summary>
    NothingHeard,

    /// <summary>The input was over full scale.</summary>
    TooLoud,

    /// <summary>No output device could be opened.</summary>
    NoOutput,

    /// <summary>No input device could be opened.</summary>
    NoInput,

    /// <summary>Something else plays: its sound would be taken for clicks.</summary>
    SongPlays,

    /// <summary>The output was opened again between the first and the last click: the times belong to two ways.</summary>
    OutputChanged,
}

/// <summary>What the loopback test found.</summary>
/// <param name="RoundTripMs">The middle of the times from a click that is mixed to the same click coming in, or null when it was not heard.</param>
/// <param name="SpreadMs">The difference between the shortest and the longest of them.</param>
/// <param name="Heard">The clicks that came back.</param>
/// <param name="Played">The clicks that were played.</param>
/// <param name="Problem">Why there is no figure.</param>
public sealed record LoopbackResult(double? RoundTripMs, double SpreadMs, int Heard, int Played, LoopbackProblem Problem = LoopbackProblem.None)
{
    /// <summary>Gets the output it was measured on, while it was open.</summary>
    public LoopbackOutput Output { get; init; } = LoopbackOutput.Unknown;
}

/// <summary>The output as it was while the clicks sounded.</summary>
/// <param name="Open">The output, the same one from the first to the last click; null when nothing is known of it.</param>
/// <param name="LatencyMs">The output latency a take takes off.</param>
/// <param name="InputMs">The delay of the input as its driver reports it, or null when it reports nothing that can be used.</param>
/// <param name="InputName">The name of the input.</param>
public sealed record LoopbackOutput(OpenOutput? Open, double LatencyMs, double? InputMs = null, string InputName = "")
{
    /// <summary>Gets an output nothing is known of.</summary>
    public static LoopbackOutput Unknown { get; } = new(null, 0);
}

/// <summary>The last round trip that was measured, kept with the settings. The device is its id of Windows, never its name: a name can hold the name of a person.</summary>
public sealed class LoopbackNote
{
    /// <summary>The version of a note that says how the output was open.</summary>
    public const int Newest = 2;

    /// <summary>Gets or sets the version; a note of before has none (0) and is not compared.</summary>
    public int Version { get; set; }

    /// <summary>Gets or sets the round trip.</summary>
    public double RoundTripMs { get; set; }

    /// <summary>Gets or sets the difference between the shortest and the longest.</summary>
    public double SpreadMs { get; set; }

    /// <summary>Gets or sets the id of the device (empty: the default device).</summary>
    public string DeviceId { get; set; } = string.Empty;

    /// <summary>Gets or sets the mode of the settings (<see cref="LiveLatencyChoices"/>), for a Studio of before; <see cref="Share"/> is how the output was open.</summary>
    public string Mode { get; set; } = string.Empty;

    /// <summary>Gets or sets how the output was open.</summary>
    public OutputShare Share { get; set; }

    /// <summary>Gets or sets the buffer that was asked for (0: the shortest).</summary>
    public double AskedMs { get; set; }

    /// <summary>Gets or sets the buffer it was measured with.</summary>
    public double BufferMs { get; set; }

    /// <summary>Gets or sets the sound that waited in the device.</summary>
    public double QueueMs { get; set; }

    /// <summary>Gets or sets the rate of the output.</summary>
    public int Rate { get; set; }

    /// <summary>Gets or sets when.</summary>
    public DateTimeOffset At { get; set; }

    /// <summary>Gets a value indicating whether the values can be a measurement (a file may hold anything).</summary>
    public bool IsValid => RoundTripMs is > 0 and < 1000 && SpreadMs is >= 0 and < 1000 && BufferMs is >= 0 and < 1000
        && AskedMs is >= 0 and < 1000 && QueueMs is >= 0 and < 10_000 && Rate >= 0 && Enum.IsDefined(Share) && DeviceId is not null && Mode is not null;
}

/// <summary>A recording of clicks.</summary>
/// <param name="Samples">One channel.</param>
/// <param name="Rate">Its rate.</param>
/// <param name="Played">When each click was mixed, in seconds from the first sample.</param>
/// <param name="Problem">Why there is no recording.</param>
public sealed record LoopbackCapture(IReadOnlyList<float> Samples, int Rate, IReadOnlyList<double> Played, LoopbackProblem Problem = LoopbackProblem.None)
{
    /// <summary>Gets the output it was played on.</summary>
    public LoopbackOutput Output { get; init; } = LoopbackOutput.Unknown;
}

/// <summary>Plays clicks and records what comes in (a test has one without a device).</summary>
public interface ILoopbackMachine
{
    /// <summary>Gets or sets the id of the input that is recorded; empty for the default recording device of Windows.</summary>
    string InputId { get; set; }

    /// <summary>Gets the inputs there are, the default one first; called off the window's thread.</summary>
    /// <returns>The id and the name of each.</returns>
    IReadOnlyList<(string Id, string Name)> Inputs();

    /// <summary>Plays clicks at one level.</summary>
    /// <param name="levelDb">The level of the click, in dB under full scale.</param>
    /// <param name="clicks">How many.</param>
    /// <param name="played">Told how many were played.</param>
    /// <param name="cancellationToken">Stops the clicks at once.</param>
    /// <returns>The recording.</returns>
    Task<LoopbackCapture> PlayAsync(double levelDb, int clicks, IProgress<int>? played, CancellationToken cancellationToken);
}

/// <summary>How far a measurement is.</summary>
/// <param name="LevelDb">The level of the clicks.</param>
/// <param name="Clicks">The measured clicks that were played, or 0 while the level still rises.</param>
public readonly record struct LoopbackProgress(double LevelDb, int Clicks);

/// <summary>
/// The measurement of the round trip with a cable from an output to an input (plan M25, LK4): single clicks that get louder until one comes back, then ten at that
/// level. The person starts it. What it works out from the recording (<see cref="Onsets"/>, <see cref="Compare"/>) is plain arithmetic.
/// </summary>
public static class LoopbackTest
{
    /// <summary>The clicks that are measured.</summary>
    public const int Clicks = 10;

    /// <summary>The time between two clicks, in seconds; the first one comes after as much silence.</summary>
    public const double Every = 0.5;

    /// <summary>The level of the first click, in dB under full scale.</summary>
    public const double QuietestDb = -40;

    /// <summary>The level no click goes over, in dB under full scale.</summary>
    public const double LoudestDb = -12;

    private const double StepDb = 4;
    private const double Longest = 0.4;   // a click that takes longer than this is the next one, or noise
    private const double Quiet = 0.02;   // under this peak nothing came in
    private const double Full = 0.98;
    private const double OverNoise = 4;   // a click is this many times the loudest sound before it

    /// <summary>Gets the levels that are tried, from quiet to loud.</summary>
    public static IReadOnlyList<double> Levels { get; } = [.. Enumerable.Range(0, (int)((LoudestDb - QuietestDb) / StepDb) + 1).Select(i => QuietestDb + (i * StepDb))];

    /// <summary>The height of a click: never over <see cref="LoudestDb"/>, whatever is asked.</summary>
    /// <param name="levelDb">The level that is asked.</param>
    /// <returns>The height, 1 for full scale.</returns>
    public static float HeightOf(double levelDb) => (float)Math.Pow(10, Math.Min(double.IsFinite(levelDb) ? levelDb : QuietestDb, LoudestDb) / 20);

    /// <summary>Measures.</summary>
    /// <param name="machine">Plays and records.</param>
    /// <param name="progress">Told each step.</param>
    /// <param name="cancellationToken">Stops it, and the clicks, at once.</param>
    /// <returns>The result.</returns>
    public static async Task<LoopbackResult> RunAsync(ILoopbackMachine machine, IProgress<LoopbackProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(machine);
        foreach (double level in Levels)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new LoopbackProgress(level, 0));
            LoopbackCapture one = await machine.PlayAsync(level, 1, null, cancellationToken).ConfigureAwait(false);
            if (one.Problem != LoopbackProblem.None) return None(one.Problem);
            if (TooLoud(one)) return None(LoopbackProblem.TooLoud);
            if (!CameBack(one)) continue;
            LoopbackCapture all = await machine.PlayAsync(
                level, Clicks, progress is null ? null : new Counted(progress, level), cancellationToken).ConfigureAwait(false);
            if (all.Problem != LoopbackProblem.None) return None(all.Problem);
            return TooLoud(all) ? None(LoopbackProblem.TooLoud) : Compare(all.Played, Onsets(all.Samples, all.Rate, Every / 2)) with { Output = all.Output };
        }

        return None(LoopbackProblem.NothingHeard);
    }

    /// <summary>Whether a click came back: louder than what was there before it.</summary>
    /// <param name="capture">A recording with one click.</param>
    /// <returns>True when it did.</returns>
    public static bool CameBack(LoopbackCapture capture)
    {
        ArgumentNullException.ThrowIfNull(capture);
        if (capture.Played.Count == 0 || capture.Rate <= 0) return false;
        double noise = 0, click = 0;
        for (int i = 0; i < capture.Samples.Count; i++)
        {
            double at = (i / (double)capture.Rate) - capture.Played[0], height = Math.Abs(capture.Samples[i]);
            if (at < 0) noise = Math.Max(noise, height);
            else if (at <= Longest) click = Math.Max(click, height);
        }

        return click >= Quiet && click >= noise * OverNoise;
    }

    private static bool TooLoud(LoopbackCapture capture) => capture.Samples.Any(s => Math.Abs(s) >= Full);

    /// <summary>The starts of the clicks in a recording: where it first passes a third of its peak after a quiet time.</summary>
    /// <param name="samples">One channel.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="gap">The least time between two starts, in seconds.</param>
    /// <returns>The times in seconds from the first sample.</returns>
    public static IReadOnlyList<double> Onsets(IReadOnlyList<float> samples, int rate, double gap)
    {
        ArgumentNullException.ThrowIfNull(samples);
        List<double> found = [];
        double peak = 0;
        foreach (float s in samples) peak = Math.Max(peak, Math.Abs(s));
        if (rate <= 0 || peak < Quiet) return found;
        double line = peak / 3;
        long next = 0, skip = (long)(gap * rate);
        for (int i = 0; i < samples.Count; i++)
        {
            if (i < next || Math.Abs(samples[i]) < line) continue;
            found.Add(i / (double)rate);
            next = i + skip;
        }

        return found;
    }

    /// <summary>Puts each click that was played next to the first start after it.</summary>
    /// <param name="played">The times the clicks were mixed, in seconds.</param>
    /// <param name="heard">The times they came in, on the same clock.</param>
    /// <returns>The result; no figure when fewer than half came back.</returns>
    public static LoopbackResult Compare(IReadOnlyList<double> played, IReadOnlyList<double> heard)
    {
        ArgumentNullException.ThrowIfNull(played);
        ArgumentNullException.ThrowIfNull(heard);
        List<double> times = [];
        foreach (double p in played)
        {
            double after = heard.Where(h => h >= p && h - p <= Longest).DefaultIfEmpty(double.NaN).First();
            if (!double.IsNaN(after)) times.Add((after - p) * 1000);
        }

        if (times.Count == 0 || times.Count * 2 < played.Count)
        {
            return new LoopbackResult(null, 0, times.Count, played.Count, LoopbackProblem.NothingHeard);
        }

        times.Sort();
        int half = times.Count / 2;
        double middle = times.Count % 2 == 1 ? times[half] : (times[half - 1] + times[half]) / 2;
        return new LoopbackResult(middle, times[^1] - times[0], times.Count, played.Count);
    }

    private static LoopbackResult None(LoopbackProblem problem) => new(null, 0, 0, 0, problem);

    private sealed class Counted(IProgress<LoopbackProgress> progress, double level) : IProgress<int>
    {
        public void Report(int value) => progress.Report(new LoopbackProgress(level, value));
    }
}

/// <summary>The clicks on the output of the Studio, as live playing uses it, recorded from an input of Windows.</summary>
/// <param name="output">The output.</param>
public sealed class LoopbackMachine(StudioAudioOutput output) : ILoopbackMachine
{
    /// <inheritdoc/>
    public string InputId { get; set; } = string.Empty;

    /// <inheritdoc/>
    public IReadOnlyList<(string Id, string Name)> Inputs()
    {
        try
        {
            using MMDeviceEnumerator devices = new();
            string first = string.Empty;
            if (devices.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Console))
            {
                using MMDevice given = devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
                first = given.ID;
            }

            return [.. devices.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).Select(d => (d.ID, d.FriendlyName)).OrderByDescending(d => d.ID == first)];
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            return [];
        }
    }

    // what the driver says a sound needs from the input to the program; a stream of the same shape is asked, as the one that records does not show it
    private static double? DelayOf(MMDevice input)
    {
        try
        {
            using AudioClient ask = input.AudioClient;
            ask.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.None, 100_000, 0, ask.MixFormat, Guid.Empty);
            double ms = ask.StreamLatency / 10_000.0;
            return ms is > 0 and < 500 ? ms : null;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <inheritdoc/>
    public async Task<LoopbackCapture> PlayAsync(double levelDb, int clicks, IProgress<int>? played, CancellationToken cancellationToken)
    {
        if (output.PlaysOther) return Failed(LoopbackProblem.SongPlays);
        bool wasLive = output.IsLive;
        if (output.BeginLive() is not { } format) return Failed(LoopbackProblem.NoOutput);
        Recording recording = new();
        try
        {
            using MMDeviceEnumerator devices = new();
            using MMDevice input = InputId.Length > 0 ? devices.GetDevice(InputId) : devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
            (double? inputMs, string inputName) = (DelayOf(input), input.FriendlyName);
            using WasapiCapture capture = new(input, true, 10);
            capture.DataAvailable += (_, e) => recording.Take(capture.WaveFormat, e.Buffer.AsSpan(0, e.BytesRecorded), Stopwatch.GetTimestamp());
            LoopbackOutput on = LoopbackOutput.Unknown;
            OpenOutput? before = output.Now;
            ClickVoice voice = new(format.Rate, format.Channels, clicks, LoopbackTest.HeightOf(levelDb));
            capture.StartRecording();
            try
            {
                if (!output.Add(voice)) return Failed(LoopbackProblem.NoOutput);
                long start = Stopwatch.GetTimestamp();
                TimeSpan length = TimeSpan.FromSeconds(((clicks + 1) * LoopbackTest.Every) + 0.5);
                while (Stopwatch.GetElapsedTime(start) < length)
                {
                    await Task.Delay(50, cancellationToken).ConfigureAwait(false);
                    played?.Report(voice.Times.Count);
                }

                OpenOutput? after = output.Now;
                if (before is null || after?.Opening != before.Opening) return Failed(LoopbackProblem.OutputChanged);
                on = new LoopbackOutput(after, output.OutputLatency.TotalMilliseconds, inputMs, inputName);
            }
            finally
            {
                output.Remove(voice);   // also on a cancel: the clicks are out of the next buffer
                capture.StopRecording();
            }

            if (output.PlaysOther) return Failed(LoopbackProblem.SongPlays);   // it started meanwhile
            (float[] samples, int rate, long origin) = recording.Whole();
            double second = Stopwatch.Frequency;
            return new LoopbackCapture(samples, rate, [.. voice.Times.Select(t => (t - origin) / second)]) { Output = on };
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or NAudio.MmException)
        {
            return Failed(LoopbackProblem.NoInput);
        }
        finally
        {
            if (!wasLive) output.EndLive();
        }
    }

    private static LoopbackCapture Failed(LoopbackProblem problem) => new([], 0, [], problem);

    /// <summary>The recording, with the time of its first sample.</summary>
    private sealed class Recording
    {
        private readonly object gate = new();
        private readonly List<float> samples = [];
        private int rate = 48000;
        private long origin = long.MaxValue;

        public void Take(WaveFormat format, ReadOnlySpan<byte> data, long now)
        {
            float[] all = AudioRecorder.Samples(format, data);
            int channels = Math.Max(1, format.Channels);
            lock (gate)
            {
                rate = format.SampleRate;
                for (int i = 0; i + channels <= all.Length; i += channels)
                {
                    float loudest = 0;
                    for (int c = 0; c < channels; c++)
                    {
                        if (Math.Abs(all[i + c]) > Math.Abs(loudest)) loudest = all[i + c];
                    }

                    samples.Add(loudest);
                }

                // a buffer comes in at its end or later: the earliest origin any buffer gives is the nearest to the true one
                origin = Math.Min(origin, now - (long)(samples.Count * (double)Stopwatch.Frequency / rate));
            }
        }

        public (float[] Samples, int Rate, long Origin) Whole()
        {
            lock (gate) return ([.. samples], rate, origin);
        }
    }

    /// <summary>Short clicks at even times, the first after one of them; it keeps when each was mixed.</summary>
    internal sealed class ClickVoice(int rate, int channels, int clicks, float height) : IAudioVoice
    {
        private readonly long[] times = new long[clicks];
        private long frame;
        private int count;

        public string Name => "latency test";

        public IReadOnlyList<long> Times => times[..Volatile.Read(ref count)];

        public bool Render(Span<float> interleaved, int frames)
        {
            long now = Stopwatch.GetTimestamp(), every = (long)(LoopbackTest.Every * rate), length = rate / 1000;
            for (int i = 0; i < frames; i++, frame++)
            {
                long click = (frame / every) - 1, inside = frame % every;
                if (click < 0 || click >= clicks || inside >= length) continue;
                if (inside == 0)
                {
                    times[click] = now + (long)(i * (double)Stopwatch.Frequency / rate);   // its place in the buffer is heard so much later
                    Volatile.Write(ref count, (int)click + 1);
                }

                float v = inside * 4 / Math.Max(1, length) % 2 == 0 ? height : -height;
                for (int c = 0; c < Math.Min(2, channels); c++) interleaved[(i * channels) + c] += v;
            }

            return true;
        }
    }
}
