using System.IO;
using Ample.Audio.Streaming;
using NAudio.Wave;

namespace Ample.Serendipity.Playback;

/// <summary>
/// Runs the code of a jump once, off the audio thread, before any chain plays: the first seek of a chain (its warm-up, the reset of every twin, the take's seek) is code that runs
/// for the first time, and the first run of code is JIT and first-use work that can take milliseconds. On the audio thread that would be a dropout once, at the first jump.
/// The warm-up makes a throwaway chain of one twin of every type, plays a few buffers, seeks (twice: a seek and the warm-up it starts) and plays a few buffers more; the
/// methods are compiled for the whole process, so the first real jump is as cheap as the next. The sound goes nowhere.
/// </summary>
public static class FuseWarmUp
{
    private const int Rate = 48000;
    private const int Frames = 480;
    private static int started;

    /// <summary>Gets how many twin types were in the last warm-up chain (0 before it ran).</summary>
    public static int TwinCount { get; private set; }

    /// <summary>Gets how long the last warm-up took.</summary>
    public static TimeSpan Took { get; private set; }

    /// <summary>Gets what went wrong in the last warm-up, or null when it ran well (the first jump is then only cold, which is no harm).</summary>
    public static string? Failure { get; private set; }

    /// <summary>Starts the warm-up on a thread of its own, once per process; the audio thread and the UI thread never wait for it.</summary>
    public static void StartInBackground()
    {
        if (Interlocked.Exchange(ref started, 1) != 0) return;
        StartupTrace.Mark("Fuse warm-up started");
        StartThread(Run);
    }

    /// <summary>Runs work as the warm-up on a thread of its own and guards it: whatever it throws stays on that thread (it only leaves the first jump cold).</summary>
    /// <param name="work">The warm-up (a test gives one that throws).</param>
    /// <returns>The thread, started.</returns>
    internal static Thread StartThread(Action work)
    {
        Thread thread = new(() => Guarded(work))
        {
            Name = "Fuse warm-up",
            IsBackground = true,
            // not below normal: on a busy machine with few cores a thread below normal waits seconds for the CPU, and the UI thread waited with it, for the start of
            // the thread and for every lock of the runtime it held while it compiled (5 to 6 s at the start, measured with the Studio on one CPU next to two busy threads)
            Priority = ThreadPriority.Normal,
        };
        thread.Start();
        return thread;
    }

    /// <summary>Runs the work and catches everything: an exception on a plain thread would end the whole Studio, and a warm-up that fails leaves nothing worse than a cold first jump.</summary>
    /// <param name="work">The warm-up.</param>
    /// <returns>True when it ran well.</returns>
#pragma warning disable CA1031 // a warm-up must never take the process down, whatever a twin throws; the failure is kept and written once to the errors log
    internal static bool Guarded(Action work)
    {
        try
        {
            work();
            Failure = null;
            return true;
        }
        catch (Exception ex)
        {
            Failure = ex.GetType().Name + ": " + ex.Message;
            try
            {
                string folder = Path.GetDirectoryName(StudioSettings.DefaultPath)!;
                Directory.CreateDirectory(folder);
                File.AppendAllText(Path.Combine(folder, "errors.log"), $"{DateTime.Now:s} Fuse warm-up failed (the first jump stays cold): {ex}{Environment.NewLine}");
            }
            catch (Exception log) when (log is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // the log is only a note
            }

            return false;
        }
    }
#pragma warning restore CA1031

    /// <summary>Runs the warm-up now, on the calling thread (a test does this to prove that it is enough).</summary>
    public static void Run()
    {
        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        using MemoryStream bytes = new();
        using (WaveFileWriter writer = new(bytes, new WaveFormat(Rate, 16, 2)))
        {
            short[] pcm = new short[Rate * 2 * 2];
            for (int f = 0; f < Rate * 2; f++) pcm[2 * f] = pcm[(2 * f) + 1] = (short)(8000 * Math.Sin(2 * Math.PI * 220 * f / Rate));
            writer.WriteSamples(pcm, 0, pcm.Length);
        }

        using TakeStream source = new(new WaveFileReader(new MemoryStream(bytes.ToArray())), Rate, 2, "warm-up");   // the writer closed its stream: read a copy
        source.SetLoop(0, source.LengthFrames);
        List<(string, IStreamingEffect, BlockMeter)> stages = [];
        foreach (string type in StreamingEffects.Types)
        {
            // every twin that can be made with the defaults of nothing (the rest are made from a song and are warmed by their first real use)
            if (StreamingEffects.Create(type, _ => string.Empty, Rate, 2) is { } twin) stages.Add((type, twin, new BlockMeter()));
        }

        FuseChainVoice voice = new(source, stages) { WarmUpFrames = Rate / 4 };
        float[] mix = new float[Frames * 2];
        void Play(int buffers)
        {
            for (int i = 0; i < buffers; i++)
            {
                source.Pump();
                Array.Clear(mix);
                voice.Render(mix, Frames);
            }
        }

        Play(20);
        for (int jump = 0; jump < 2; jump++)
        {
            for (int guard = 0; guard < 100 && source.Available < 4; guard++) Thread.Sleep(5);
            source.Seek((Rate / 2) + (jump * 1000));   // a place that is not the start: the chain resets its twins and warms up
            Play(40);
        }

        TwinCount = stages.Count;
        Took = clock.Elapsed;
    }
}
