using System.IO;
using NAudio.Wave;

namespace Ample.Stairway.Performance;

/// <summary>
/// Records the master output of the Studio to a WAV file (PF14, the capture of a whole DJ set): the audio thread only copies the samples it just mixed into a ring (no allocation, no lock, no file
/// call there), a writer thread of its own drains the ring to the file. When the writer falls behind, samples are dropped and counted, never the audio waited for.
/// </summary>
public sealed class MasterRecorder : IDisposable
{
    private readonly float[] ring;
    private readonly WaveFileWriter writer;
    private readonly Thread thread;
    private readonly int channels;
    private long head;   // samples written by the audio thread
    private long tail;   // samples written to the file
    private long dropped;
    private volatile bool stopping;

    private MasterRecorder(WaveFileWriter writer, int rate, int channels, int seconds)
    {
        this.writer = writer;
        this.channels = channels;
        ring = new float[Math.Max(4096, rate * channels * seconds)];
        thread = new Thread(Drain) { IsBackground = true, Name = "AMPLE master recorder" };
        thread.Start();
    }

    /// <summary>Gets the frames written to the file so far.</summary>
    public long Frames => Interlocked.Read(ref tail) / Math.Max(1, channels);

    /// <summary>Gets the frames the output has handed over so far (the writer may still be behind).</summary>
    public long Mixed => Volatile.Read(ref head) / Math.Max(1, channels);

    /// <summary>Gets the samples that were dropped because the writer fell behind (0 on a healthy disk).</summary>
    public long Dropped => Interlocked.Read(ref dropped);

    /// <summary>Starts a recording of the master as 32-bit float.</summary>
    /// <param name="fullPath">The file (the caller resolved it inside the project).</param>
    /// <param name="rate">The rate of the output.</param>
    /// <param name="channelCount">The channels of the output.</param>
    /// <returns>The recorder, or null when the file cannot be made.</returns>
    public static MasterRecorder? Start(string fullPath, int rate, int channelCount)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            WaveFileWriter writer = new(fullPath, WaveFormat.CreateIeeeFloatWaveFormat(rate, channelCount));
            return new MasterRecorder(writer, rate, channelCount, 8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Copies the samples the output just mixed (the audio thread: no allocation).</summary>
    /// <param name="samples">The interleaved samples.</param>
    public void Write(ReadOnlySpan<float> samples)
    {
        long h = Volatile.Read(ref head), t = Volatile.Read(ref tail);
        if (h - t + samples.Length > ring.Length)
        {
            Interlocked.Add(ref dropped, samples.Length);
            return;
        }

        for (int i = 0; i < samples.Length; i++) ring[(h + i) % ring.Length] = samples[i];
        Volatile.Write(ref head, h + samples.Length);
    }

    /// <summary>Ends the recording: the writer drains what is left, the file is closed.</summary>
    /// <returns>The frames in the file and the samples that were dropped.</returns>
    public (long Frames, long Dropped) Stop()
    {
        stopping = true;
        thread.Join(5000);
        writer.Dispose();
        return (Frames, Dropped);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (!stopping) Stop();
    }

    private void Drain()
    {
        float[] chunk = new float[8192];
        while (true)
        {
            long h = Volatile.Read(ref head), t = Volatile.Read(ref tail);
            long available = h - t;
            if (available <= 0)
            {
                if (stopping) return;
                Thread.Sleep(10);
                continue;
            }

            int n = (int)Math.Min(available, chunk.Length);
            n -= n % Math.Max(1, channels);
            if (n <= 0)
            {
                if (stopping) return;
                Thread.Sleep(2);
                continue;
            }

            for (int i = 0; i < n; i++) chunk[i] = ring[(t + i) % ring.Length];
            try
            {
                writer.WriteSamples(chunk, 0, n);
            }
            catch (IOException)
            {
                Interlocked.Add(ref dropped, n);   // a full disk: what could not be written is counted
            }

            Volatile.Write(ref tail, t + n);
        }
    }
}
