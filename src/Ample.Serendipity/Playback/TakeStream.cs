using System.IO;
using Ample.Audio.Streaming;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Ample.Serendipity.Playback;

/// <summary>
/// A take (or any seekable sound) read ahead into a ring of chunks by the feeder thread (<see cref="TakeFeeder"/>), so the audio thread never reads the disk or decodes.
/// Frames are counted at the output's rate (after resampling). The ring holds about half a second; a seek or a change of the loop is a request the feeder carries
/// out, and chunks read before it are dropped by their generation. A loop region wraps here, in the stream, on the exact frame. One writer (the feeder), one reader
/// (the audio thread).
/// </summary>
public sealed class TakeStream : IDisposable
{
    /// <summary>Frames per chunk of the ring.</summary>
    public const int ChunkFrames = 512;

    private const int ChunkCount = 48;

    private readonly WaveStream source;
    private readonly float[][] data = new float[ChunkCount][];
    private readonly long[] starts = new long[ChunkCount];
    private readonly int[] lengths = new int[ChunkCount];
    private readonly long[] generations = new long[ChunkCount];
    private readonly object feed = new();
    private ISampleProvider? pipeline;
    private float[] scratch = [];
    private long written;
    private long read;
    private int offset;   // frames used of the chunk at 'read' (the audio thread)
    private long wantedGeneration;
    private long seekTo;
    private long feederGeneration = -1;
    private long writeFrame;
    private long played;
    private long loopStart;
    private long loopEnd;   // 0: no loop
    private int ended;
    private int retired;
    private long underruns;
    private int closed;
    private int fedByBranch;

    /// <summary>Initializes a new instance of the <see cref="TakeStream"/> class; the stream owns <paramref name="sound"/> from now on.</summary>
    /// <param name="sound">The seekable sound.</param>
    /// <param name="sampleRate">The rate of the output.</param>
    /// <param name="channels">The channels of the output.</param>
    /// <param name="name">A name for diagnostics.</param>
    public TakeStream(WaveStream sound, int sampleRate, int channels, string name = "take")
    {
        source = sound ?? throw new ArgumentNullException(nameof(sound));
        SampleRate = Math.Max(8000, sampleRate);
        Channels = Math.Clamp(channels, 1, 8);
        Name = name;
        for (int i = 0; i < ChunkCount; i++) data[i] = new float[ChunkFrames * Channels];
        LengthFrames = (long)Math.Round(sound.TotalTime.TotalSeconds * SampleRate);
        TakeFeeder.Shared.Register(this);
    }

    /// <summary>Gets the name.</summary>
    public string Name { get; }

    /// <summary>Gets the rate of the frames.</summary>
    public int SampleRate { get; }

    /// <summary>Gets the channels of the frames.</summary>
    public int Channels { get; }

    /// <summary>Gets whether the take is a float take (ample 2, <see cref="Ample.Audio.Engine.FloatTake"/>): its samples are the build's floats, not 16-bit steps.</summary>
    public bool IsFloat => source.WaveFormat.Encoding == WaveFormatEncoding.IeeeFloat && source.WaveFormat.SampleRate == SampleRate;

    /// <summary>Gets the length in frames at <see cref="SampleRate"/>.</summary>
    public long LengthFrames { get; }

    /// <summary>Gets the frame that plays next (as the audio thread last read it), or the frame asked for while a seek is on its way.</summary>
    public long PlayedFrame => SeekPending ? Interlocked.Read(ref seekTo) : Interlocked.Read(ref played);

    /// <summary>Gets whether a seek has not been read ahead yet.</summary>
    public bool SeekPending => Interlocked.Read(ref feederGeneration) != Interlocked.Read(ref wantedGeneration);

    /// <summary>Gets whether the sound has played to its end (no loop).</summary>
    public bool Ended => Volatile.Read(ref ended) == 1 && Available == 0;

    /// <summary>Gets how many buffers found the ring empty while the sound had not ended.</summary>
    public long Underruns => Interlocked.Read(ref underruns);

    /// <summary>Gets how many chunks are read ahead.</summary>
    public int Available => (int)(Volatile.Read(ref written) - Volatile.Read(ref read));

    /// <summary>
    /// Gets whether at least one chunk of the current generation is read ahead (the audio thread: it drops the chunks of an older seek first, so the feeder has room
    /// to read the new ones).
    /// </summary>
    /// <returns>True when the next frame can be read.</returns>
    public bool ReadyNow()
    {
        DropStale();
        return Available > 0 && !SeekPending;
    }

    // whether some pieces of the place asked for last are there, or all there is to it; the older ones are dropped (the reader, so never beside the audio thread)
    internal bool IsReadAhead(int pieces)
    {
        bool any = ReadyNow();
        return IsRetired || (!SeekPending && Volatile.Read(ref ended) == 1) || (any && Available >= pieces);
    }

    internal bool IsRetired => Volatile.Read(ref retired) == 1;

    /// <summary>Gets whether the sound is closed (the feeder closed a retired stream): its source is no longer read.</summary>
    public bool IsClosed => Volatile.Read(ref closed) == 1;

    /// <summary>Gets the first frame of the loop region (0 when there is none).</summary>
    public long LoopStart => Interlocked.Read(ref loopStart);

    /// <summary>Gets the frame after the loop region (0 when there is none).</summary>
    public long LoopEnd => Interlocked.Read(ref loopEnd);

    /// <summary>Asks to play from a frame (any thread). Chunks read before are dropped.</summary>
    /// <param name="frame">The frame.</param>
    public void Seek(long frame)
    {
        Interlocked.Exchange(ref seekTo, Math.Clamp(frame, 0, Math.Max(0, LengthFrames)));
        Interlocked.Exchange(ref played, Math.Clamp(frame, 0, Math.Max(0, LengthFrames)));   // the place shows the seek until its frames are read
        Interlocked.Increment(ref wantedGeneration);
        Volatile.Write(ref ended, 0);
        TakeFeeder.Shared.Wake();
    }

    /// <summary>
    /// Sets the loop region in frames (end 0 or less: no loop). When the frames read ahead already pass the new end,
    /// or the sound was read to its end without a loop, the stream reads again from where it plays.
    /// </summary>
    /// <param name="start">The first frame of the loop.</param>
    /// <param name="end">The frame after the loop.</param>
    public void SetLoop(long start, long end)
    {
        long s = Math.Max(0, start), e = end > s ? Math.Min(end, LengthFrames) : 0;
        if (Interlocked.Read(ref loopStart) == s && Interlocked.Read(ref loopEnd) == e) return;
        Interlocked.Exchange(ref loopStart, s);
        Interlocked.Exchange(ref loopEnd, e);
        long at = PlayedFrame;
        if (e > 0 && (at >= e || at < s)) Seek(s);
        // the feeder may have read the whole sound before the loop was set (a take shorter than the ring, #2548):
        // it ended, so it reads again
        else if (e > 0 && (Interlocked.Read(ref writeFrame) > e || Volatile.Read(ref ended) == 1)) Seek(at);
        else if (e == 0) Volatile.Write(ref ended, 0);
        TakeFeeder.Shared.Wake();
    }

    /// <summary>Gets the number of frames that can be read now without passing a chunk boundary (the audio thread): a jump (a loop, a seek) only happens between them.</summary>
    /// <returns>The frames; 0 when the ring is empty.</returns>
    public int Contiguous()
    {
        DropStale();
        if (Volatile.Read(ref read) >= Volatile.Read(ref written)) return 0;
        int i = (int)(Volatile.Read(ref read) % ChunkCount);
        return lengths[i] - offset;
    }

    /// <summary>Gets the frame the next <see cref="Read"/> starts at (the audio thread).</summary>
    /// <returns>The frame, or -1 when nothing is read ahead.</returns>
    public long NextFrame()
    {
        DropStale();
        if (Volatile.Read(ref read) >= Volatile.Read(ref written)) return -1;
        return starts[(int)(Volatile.Read(ref read) % ChunkCount)] + offset;
    }

    /// <summary>Copies the next frames into a buffer, multiplied by a gain, and adds them (the audio thread).</summary>
    /// <param name="into">The buffer (frames times <see cref="Channels"/>) to add into.</param>
    /// <param name="frames">How many frames are wanted.</param>
    /// <param name="gainFrom">The gain of the first frame.</param>
    /// <param name="gainTo">The gain after the last frame (a ramp between them).</param>
    /// <returns>The frames that were there; the rest stays as it was.</returns>
    public int ReadAdd(Span<float> into, int frames, float gainFrom = 1f, float gainTo = 1f)
    {
        int done = 0;
        while (done < frames)
        {
            int run = Math.Min(Contiguous(), frames - done);
            if (run <= 0) break;
            int i = (int)(Volatile.Read(ref read) % ChunkCount);
            float[] chunk = data[i];
            int c = Channels;
            if (gainFrom == 1f && gainTo == 1f)
            {
                LineSum.Add(into.Slice(done * c, run * c), chunk.AsSpan(offset * c, run * c));   // the usual case: every input of a big mixer
            }
            else
            {
                for (int f = 0; f < run; f++)
                {
                    float g = frames <= 1 ? gainFrom : gainFrom + ((gainTo - gainFrom) * (done + f) / frames);
                    int src = (offset + f) * c, dst = (done + f) * c;
                    for (int ch = 0; ch < c; ch++) into[dst + ch] += chunk[src + ch] * g;
                }
            }

            offset += run;
            done += run;
            Interlocked.Exchange(ref played, starts[i] + offset);
            if (offset >= lengths[i])
            {
                offset = 0;
                Volatile.Write(ref read, Volatile.Read(ref read) + 1);
            }
        }

        if (done < frames && Volatile.Read(ref ended) == 0) Interlocked.Increment(ref underruns);
        TakeFeeder.Shared.Wake();
        return done;
    }

    /// <summary>Skips frames as if they were played (the audio thread).</summary>
    /// <param name="frames">How many.</param>
    /// <returns>The frames skipped.</returns>
    public int Skip(int frames)
    {
        int done = 0;
        while (done < frames)
        {
            int run = Math.Min(Contiguous(), frames - done);
            if (run <= 0) break;
            int i = (int)(Volatile.Read(ref read) % ChunkCount);
            offset += run;
            done += run;
            Interlocked.Exchange(ref played, starts[i] + offset);
            if (offset >= lengths[i])
            {
                offset = 0;
                Volatile.Write(ref read, Volatile.Read(ref read) + 1);
            }
        }

        return done;
    }

    /// <summary>Reads ahead until the ring is full or the sound ends (the feeder thread; tests call it directly).</summary>
    /// <returns>True when something was read.</returns>
    public bool Pump()
    {
        lock (feed) return PumpHeld();
    }

    /// <summary>
    /// Reads ahead as <see cref="Pump"/> does, but only when nobody else is reading ahead for this stream now (Z104: the worker of a branch feeds its own
    /// takes; it never waits for the feeder).
    /// </summary>
    /// <returns>True when something was read.</returns>
    public bool TryPump()
    {
        if (!Monitor.TryEnter(feed)) return false;
        try
        {
            return PumpHeld();
        }
        finally
        {
            Monitor.Exit(feed);
        }
    }

    /// <summary>
    /// Gets or sets whether the worker of a branch reads ahead for this stream (Z104): the feeder then leaves it alone (it still closes it when it is
    /// retired), so one thread does not read ahead for every take of a big tree.
    /// </summary>
    public bool FedByBranch
    {
        get => Volatile.Read(ref fedByBranch) == 1;
        set => Volatile.Write(ref fedByBranch, value ? 1 : 0);
    }

    /// <summary>Reads the take ahead on the calling thread when no frame is there (never the audio thread: it reads the file, and waits for a feeder that reads now).</summary>
    /// <returns>Whether frames are there; false at the end of the take, and for one that cannot be read any more.</returns>
    public bool FillNow()
    {
        if (Contiguous() > 0) return true;
        if (IsRetired) return false;
        try
        {
            Pump();
        }
#pragma warning disable CA1031 // as the feeder does: a take that cannot be read is silent, and what plays beside it goes on
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Fail(ex);
            return false;
        }

        return Contiguous() > 0;
    }

    private bool PumpHeld()
    {
        if (IsRetired) return false;
        bool any = false;
        long wanted = Interlocked.Read(ref wantedGeneration);
        if (wanted != Interlocked.Read(ref feederGeneration))
        {
            Position(Interlocked.Read(ref seekTo));
            Interlocked.Exchange(ref feederGeneration, wanted);
        }

        while (Volatile.Read(ref written) - Volatile.Read(ref read) < ChunkCount && Volatile.Read(ref ended) == 0)
        {
            if (Interlocked.Read(ref wantedGeneration) != wanted) break;   // a new seek: start again
            if (!FillChunk(wanted)) break;
            any = true;
        }

        return any;
    }

    /// <summary>Lets the feeder close this stream (any thread; the audio thread too, it allocates nothing).</summary>
    public void Retire()
    {
        Volatile.Write(ref retired, 1);
        TakeFeeder.Shared.Wake();
    }

    /// <summary>A sound that cannot be read any more: it is not read again, it is silent from here on, and that is told once. One that was let go of already says nothing.</summary>
    /// <param name="fault">What it threw.</param>
    internal void Fail(Exception fault)
    {
        if (Interlocked.Exchange(ref retired, 1) == 1) return;
        TakeFeeder.Shared.Wake();   // before it is told: the file is closed also when there is no memory for the words
        LiveFault.Tell("The take " + Name + " cannot be read and is silent", fault);
    }

    /// <summary>Closes the sound now (the feeder, or the owner after it took the stream out of every voice).</summary>
    public void Dispose()
    {
        Volatile.Write(ref retired, 1);
        lock (feed)
        {
            if (IsClosed) return;
            try
            {
                source.Dispose();
            }
            finally
            {
                Volatile.Write(ref closed, 1);   // also when it fails: it is not closed a second time, and nobody waits for it
            }
        }
    }

    private void DropStale()
    {
        long wanted = Interlocked.Read(ref wantedGeneration);
        while (Volatile.Read(ref read) < Volatile.Read(ref written) && generations[(int)(Volatile.Read(ref read) % ChunkCount)] != wanted)
        {
            offset = 0;
            Volatile.Write(ref read, Volatile.Read(ref read) + 1);
        }
    }

    private void Position(long frame)
    {
        long f = Math.Clamp(frame, 0, Math.Max(0, LengthFrames));
        // by whole frames of the source (a time would round down by a frame): the frame of the output rate in the rate of the source
        int rate = source.WaveFormat.SampleRate, align = Math.Max(1, source.WaveFormat.BlockAlign);
        long sourceFrame = rate == SampleRate ? f : (long)Math.Round(f * (double)rate / SampleRate);
        source.Position = Math.Min(source.Length, sourceFrame * align);
        pipeline = Pipeline(source.ToSampleProvider());
        Interlocked.Exchange(ref writeFrame, f);
    }

    private ISampleProvider Pipeline(ISampleProvider samples)
    {
        if (samples.WaveFormat.SampleRate != SampleRate) samples = new WdlResamplingSampleProvider(samples, SampleRate);
        return samples;
    }

    private bool FillChunk(long generation)
    {
        if (pipeline is null) Position(0);
        int i = (int)(Volatile.Read(ref written) % ChunkCount);
        long end = Interlocked.Read(ref loopEnd), start = Interlocked.Read(ref loopStart);
        long frame = Interlocked.Read(ref writeFrame);
        if (end > 0 && frame >= end)
        {
            Position(start);
            frame = start;
        }

        int want = ChunkFrames;
        if (end > 0) want = (int)Math.Min(want, end - frame);
        int inChannels = pipeline!.WaveFormat.Channels;
        if (scratch.Length < want * inChannels) scratch = new float[ChunkFrames * Math.Max(inChannels, 1)];
        int got = 0;
        while (got < want)
        {
            int n = pipeline.Read(scratch, got * inChannels, (want - got) * inChannels);
            if (n <= 0) break;
            got += n / inChannels;
        }

        if (got == 0)
        {
            if (end > 0)
            {
                Position(start);   // a loop past the real end of the sound: wrap there
                return Interlocked.Read(ref writeFrame) != frame || start != frame;
            }

            Volatile.Write(ref ended, 1);
            return false;
        }

        float[] chunk = data[i];
        int c = Channels;
        for (int f = 0; f < got; f++)
        {
            float l = scratch[f * inChannels], r = inChannels > 1 ? scratch[(f * inChannels) + 1] : l;
            chunk[f * c] = l;
            if (c > 1) chunk[(f * c) + 1] = r;
            for (int ch = 2; ch < c; ch++) chunk[(f * c) + ch] = 0f;
        }

        starts[i] = frame;
        lengths[i] = got;
        generations[i] = generation;
        Interlocked.Exchange(ref writeFrame, frame + got);
        Volatile.Write(ref written, Volatile.Read(ref written) + 1);
        return true;
    }
}

/// <summary>The one thread that reads ahead for every <see cref="TakeStream"/> and closes the retired ones (never the audio thread).</summary>
public sealed class TakeFeeder
{
    private static readonly Lazy<TakeFeeder> SharedInstance = new(() => new TakeFeeder());
    private readonly object gate = new();
    private readonly AutoResetEvent wake = new(false);
    private TakeStream[] streams = [];
    private Thread? thread;
    private int asked;   // 1 when a pass was asked for that did not begin yet
    private long passes;
    private long busyTicks;
    private long worstPassTicks;
    private Type? passFault;   // the last fault of a pass that was told, by its kind (the feeder thread)

    /// <summary>Gets the feeder.</summary>
    public static TakeFeeder Shared => SharedInstance.Value;

    /// <summary>Gets how many streams are fed.</summary>
    public int Count => Volatile.Read(ref streams).Length;

    /// <summary>Gets how many passes over the streams the feeder made (Z104: a measurement).</summary>
    public long Passes => Interlocked.Read(ref passes);

    /// <summary>Gets the time the feeder spent reading ahead, in seconds (not its waits).</summary>
    public double BusySeconds => Interlocked.Read(ref busyTicks) / (double)System.Diagnostics.Stopwatch.Frequency;

    /// <summary>Gets the longest pass over the streams, in seconds.</summary>
    public double WorstPassSeconds => Interlocked.Read(ref worstPassTicks) / (double)System.Diagnostics.Stopwatch.Frequency;

    /// <summary>Starts the measurement again.</summary>
    public void ResetStats()
    {
        Interlocked.Exchange(ref passes, 0);
        Interlocked.Exchange(ref busyTicks, 0);
        Interlocked.Exchange(ref worstPassTicks, 0);
    }

    /// <summary>
    /// Wakes the feeder (any thread). It is asked once per pass: every input of a mixer calls this in every buffer, and with hundreds of them the calls to
    /// the system took most of the time of the audio thread.
    /// </summary>
    public void Wake()
    {
        if (Interlocked.Exchange(ref asked, 1) == 0) wake.Set();
    }

    internal void Register(TakeStream stream)
    {
        lock (gate)
        {
            Volatile.Write(ref streams, [.. Volatile.Read(ref streams), stream]);
            if (thread is null)
            {
                thread = new Thread(Run) { IsBackground = true, Name = "AMPLE take feeder", Priority = ThreadPriority.AboveNormal };
                thread.Start();
            }
        }

        Wake();
    }

    private void Run()
    {
        while (true)
        {
            wake.WaitOne(10);
            Interlocked.Exchange(ref asked, 0);   // before the streams are looked at: who asks from here on gets a pass of its own
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                Pass();
            }
#pragma warning disable CA1031 // this is the whole work of a thread: an exception that leaves it ends the program (no memory for the words or the list, too)
            catch (Exception ex)
#pragma warning restore CA1031
            {
                if (passFault != ex.GetType()) LiveFault.Tell("Reading the takes ahead failed and goes on", ex);
                passFault = ex.GetType();   // the same one is told once: the next pass is one wake or 10 ms away
            }

            long took = System.Diagnostics.Stopwatch.GetTimestamp() - began;
            Interlocked.Increment(ref passes);
            Interlocked.Add(ref busyTicks, took);
            if (took > Interlocked.Read(ref worstPassTicks)) Interlocked.Exchange(ref worstPassTicks, took);
        }
    }

    private void Pass()
    {
        bool closedAny = false;
        foreach (TakeStream s in Volatile.Read(ref streams))
        {
            if (s.IsRetired)
            {
                closedAny = true;
                try
                {
                    s.Dispose();
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException)
                {
                    // closed already
                }
#pragma warning disable CA1031 // one take that does not close: the others are read on
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    LiveFault.Tell("The take " + s.Name + " could not be closed", ex);   // it counts as closed: it leaves the list below
                }

                continue;
            }

            if (s.FedByBranch) continue;   // Z104: the worker of its branch reads ahead for it
            try
            {
                s.Pump();
            }
#pragma warning disable CA1031 // one take that cannot be read (a file that is gone, one that asks too much memory): the others are read on
            catch (Exception ex)
#pragma warning restore CA1031
            {
                s.Fail(ex);
            }
        }

        if (!closedAny) return;
        // only what is closed: a take that was let go of after its turn in this pass is closed in the next one
        lock (gate) Volatile.Write(ref streams, [.. Volatile.Read(ref streams).Where(s => !s.IsClosed)]);
    }
}
