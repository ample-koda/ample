using System.Diagnostics;

namespace Ample.Audio.Live;

/// <summary>
/// A live sound whose voices are made for each note (a synth patch, a sample moved to its pitch, a sung line). Making one allocates and takes time, so a thread of
/// its own does it: a key leaves a message, the thread makes the voice and hands it with the note to the audio thread, which starts it on the frame of the key.
/// Notes keep their order, because one thread passes them on. Whatever the audio thread needs made or let go it asks of the same thread.
/// </summary>
public abstract class LivePreparedEngine : LiveEngine, IDisposable
{
    private const int Capacity = 1024;

    private readonly LiveMessages<Message> intake = new(Capacity);
    private readonly AutoResetEvent signal = new(false);
    private readonly long late;
    private Thread? worker;
    private int lost;
    private volatile bool ended;

    /// <summary>Initializes a new instance of the <see cref="LivePreparedEngine"/> class.</summary>
    /// <param name="rate">The rate of the output.</param>
    /// <param name="ticksPerSecond">The ticks of a second; 0 for the clock of the machine.</param>
    protected LivePreparedEngine(int rate, long ticksPerSecond)
        : base(rate, ticksPerSecond) => late = (ticksPerSecond > 0 ? ticksPerSecond : Stopwatch.Frequency) / 4;

    /// <summary>Gets a value indicating whether it was let go.</summary>
    protected bool Ended => ended;

    /// <inheritdoc/>
    public override bool Busy => base.Busy || intake.TryPeek(out _);

    /// <inheritdoc/>
    public override void NoteOn(int channel, int pitch, int velocity, long ticks) =>
        Ask(new Message(Work.On, Math.Clamp(channel, 1, 16), Math.Clamp(pitch, 0, 127), Math.Clamp(velocity, 1, 127), ticks, null));

    /// <inheritdoc/>
    public override void NoteOff(int channel, int pitch, long ticks) =>
        Ask(new Message(Work.Off, Math.Clamp(channel, 1, 16), Math.Clamp(pitch, 0, 127), 0, ticks, null));

    /// <inheritdoc/>
    public override void AllOff(long ticks)
    {
        RestMovements();
        Ask(new Message(Work.AllOff, 1, 0, 0, ticks, null));
    }

    /// <summary>Does what waits: the thread of the instrument calls it, and a test without that thread.</summary>
    /// <param name="ticks">The time now.</param>
    public void MakeNotes(long ticks)
    {
        if (Interlocked.Exchange(ref lost, 0) != 0)
        {
            for (int i = 0; i < Capacity && intake.TryPeek(out Message gone); i++)
            {
                intake.Skip();
                if (gone.What is Work.Drop) (gone.Item as IDisposable)?.Dispose();
            }

            Pass(LiveNote.AllOff, 1, 0, 0, ticks, null);   // a key that went up may have been lost: none hangs
        }

        while (intake.TryPeek(out Message m))
        {
            intake.Skip();
            Do(m, ticks);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (ended) return;
        ended = true;
        signal.Set();
        worker?.Join(TimeSpan.FromSeconds(2));
        if (worker is null || !worker.IsAlive) signal.Dispose();
        LetGoOfAll();
        GC.SuppressFinalize(this);
    }

    /// <summary>Starts the thread; the constructor of the class itself calls it last.</summary>
    protected void StartWorker()
    {
        worker = new Thread(Run) { IsBackground = true, Name = "AMPLE live notes", Priority = ThreadPriority.AboveNormal };
        worker.Start();
    }

    /// <summary>Makes the voice of a note (the thread of the instrument).</summary>
    /// <param name="pitch">The pitch.</param>
    /// <param name="velocity">The velocity.</param>
    /// <returns>What <see cref="LiveEngine.Item"/> gives when the note starts, or null.</returns>
    protected abstract object? Prepare(int pitch, int velocity);

    /// <summary>Does something the audio thread asked for (the thread of the instrument).</summary>
    /// <param name="item">What it is about.</param>
    protected virtual void Serve(object item)
    {
    }

    /// <summary>Does a piece of work ahead of time while nothing waits (the thread of the instrument).</summary>
    /// <returns>False when there is nothing left to do ahead.</returns>
    protected virtual bool Ahead() => false;

    /// <summary>Lets everything go at the end.</summary>
    protected virtual void LetGoOfAll()
    {
    }

    /// <summary>Asks the thread to do something with an item (the audio thread; no allocation).</summary>
    /// <param name="item">The item.</param>
    protected void AskFor(object item) => Ask(new Message(Work.Serve, 1, 0, 0, 0, item));

    /// <summary>Asks the thread to dispose of an item (the audio thread; no allocation).</summary>
    /// <param name="item">The item.</param>
    protected void Trash(object? item)
    {
        if (item is IDisposable) Ask(new Message(Work.Drop, 1, 0, 0, 0, item));
    }

    /// <inheritdoc/>
    protected override void Discard(object? item) => Trash(item);

    /// <summary>A stroke of a roll needs a voice of its own: it is made as for a key.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="pitch">The pitch.</param>
    /// <param name="velocity">The velocity.</param>
    /// <param name="ticks">The time of the stroke.</param>
    protected override void Strike(int channel, int pitch, int velocity, long ticks) => Ask(new Message(Work.Stroke, channel, pitch, velocity, ticks, null));

    private void Ask(in Message m)
    {
        if (ended) return;
        if (!intake.TryWrite(m)) Volatile.Write(ref lost, 1);
        if (worker is null) return;
        try
        {
            signal.Set();
        }
        catch (ObjectDisposedException)
        {
            // it ended meanwhile: nothing plays any more
        }
    }

    private void Run()
    {
        bool more = true;
        while (!ended)
        {
            if (!signal.WaitOne(more ? 0 : Timeout.Infinite) && more)
            {
                more = !ended && Safely(Ahead);
                continue;
            }

            if (ended) return;
            Safely(() =>
            {
                MakeNotes(Stopwatch.GetTimestamp());
                return true;
            });
        }
    }

    private bool Safely(Func<bool> work)
    {
        try
        {
            return work();
        }
#pragma warning disable CA1031 // a voice that cannot be made stays silent; the program and the other notes go on
        catch (Exception)
#pragma warning restore CA1031
        {
            Volatile.Write(ref lost, 1);
            return false;
        }
    }

    private void Do(in Message m, long ticks)
    {
        switch (m.What)
        {
            case Work.On:
            case Work.Stroke:
                object? made = Prepare(m.Pitch, m.Velocity);
                // a voice that took long to make still plays, at once: its key is told as pressed now
                long now = worker is null ? ticks : Stopwatch.GetTimestamp();
                long when = now - m.Ticks > late && ticks - m.Ticks <= late ? now : m.Ticks;
                Pass(m.What == Work.On ? LiveNote.On : LiveNote.Stroke, m.Channel, m.Pitch, m.Velocity, when, made);
                break;
            case Work.Off:
                Pass(LiveNote.Off, m.Channel, m.Pitch, 0, m.Ticks, null);
                break;
            case Work.AllOff:
                Pass(LiveNote.AllOff, 1, 0, 0, m.Ticks, null);
                break;
            case Work.Drop:
                (m.Item as IDisposable)?.Dispose();
                break;
            default:
                if (m.Item is { } item) Serve(item);
                break;
        }
    }

    private enum Work : byte
    {
        On,
        Off,
        AllOff,
        Stroke,
        Serve,
        Drop,
    }

    private readonly record struct Message(Work What, int Channel, int Pitch, int Velocity, long Ticks, object? Item);
}
