using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>
/// The one background thread that makes the saved states of the miauw twins (<see cref="MiauwStream"/>): it plays each take once on a replica of the cat and keeps the complete
/// state every <see cref="MiauwStream.CheckpointEvery"/> frames. It is bounded on purpose: at most <see cref="MaxPending"/> jobs wait (a newer job pushes the oldest out, which
/// leaves that twin with an approximate seek), jobs are taken newest first, and a job whose twin nobody holds any more, or that was disposed, ends at once, also half way.
/// </summary>
internal static class MiauwCheckpointWorker
{
    /// <summary>The most jobs that wait; more push the oldest out.</summary>
    internal const int MaxPending = 4;

    private const int Chunk = 512;

    private static readonly object Gate = new();
    private static readonly List<Job> Pending = [];
    private static Thread? thread;

    /// <summary>One take to replay.</summary>
    internal sealed record Job(WeakReference<MiauwStream.Box> Target, Miauw Cat, int[] At, bool[] On, int[] Note, int[] Velocity, int Length);

    /// <summary>Gets how many jobs wait (for the tests).</summary>
    internal static int Waiting
    {
        get
        {
            lock (Gate) return Pending.Count;
        }
    }

    /// <summary>Puts a job in the queue and starts the thread when it is not there.</summary>
    /// <param name="job">The job.</param>
    internal static void Enqueue(Job job)
    {
        lock (Gate)
        {
            Pending.Add(job);
            if (Pending.Count > MaxPending) Pending.RemoveAt(0);
            if (thread is null)
            {
                thread = new Thread(Run) { IsBackground = true, Name = "miauw saved states" };
                thread.Start();
            }

            Monitor.Pulse(Gate);
        }
    }

    private static void Run()
    {
        while (true)
        {
            Job job;
            lock (Gate)
            {
                while (Pending.Count == 0) Monitor.Wait(Gate);
                job = Pending[^1];
                Pending.RemoveAt(Pending.Count - 1);
            }

            try
            {
                Make(job);
            }
            catch (Exception ex) when (ex is InvalidOperationException or IndexOutOfRangeException or ArgumentException or OutOfMemoryException)
            {
                // the saved states stay unmade: the twin's seek stays approximate (ExactSeek is false)
            }
#pragma warning disable CA1031 // this is the whole work of a thread: an exception that leaves it ends the program
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LiveFault.Tell("A jump in a miauw may sound a little different", ex);   // the job left the list before it was made: it is not tried again
            }
        }
    }

    private static void Make(Job job)
    {
        Miauw replica = job.Cat.Replica();
        double[] l = new double[Chunk], r = new double[Chunk];
        MiauwStream.Checkpoint[] made = new MiauwStream.Checkpoint[(job.Length / MiauwStream.CheckpointEvery) + 1];
        int index = 0;
        for (int k = 0; k < made.Length; k++)
        {
            if (!job.Target.TryGetTarget(out MiauwStream.Box? box) || box.Stopped) return;   // nobody wants it any more
            Miauw.State state = new();
            if (!replica.Save(state)) return;   // too many held notes or a rate the state does not cover: the seek stays approximate
            made[k] = new MiauwStream.Checkpoint(index, state);
            long from = (long)k * MiauwStream.CheckpointEvery, end = Math.Min(job.Length, from + MiauwStream.CheckpointEvery);
            for (long at0 = from; at0 < end; at0 += Chunk) Advance(replica, job.At, job.On, job.Note, job.Velocity, ref index, at0, Math.Min(end, at0 + Chunk), l, r);
        }

        if (job.Target.TryGetTarget(out MiauwStream.Box? done) && !done.Stopped) done.Made = made;
    }

    /// <summary>
    /// The events due at each frame, then the cat up to the next event or the end, as <c>MiauwRenderer</c> plays it; the output of frame i goes to <c>l[i - from]</c>
    /// (from: the first frame of this call). One function for the twin that plays and for the thread that saves states.
    /// </summary>
    internal static void Advance(Miauw c, int[] at, bool[] on, int[] note, int[] velocity, ref int index, long from, long end, double[] l, double[] r)
    {
        long first = from;
        while (from < end)
        {
            while (index < at.Length && at[index] <= from)
            {
                c.At(at[index]);
                if (on[index]) c.NoteOn(note[index], velocity[index]);
                else c.NoteOff(note[index]);
                index++;
            }

            long stop = index < at.Length ? Math.Min(end, at[index]) : end;
            c.Render(l, r, (int)from, (int)stop, (int)first);
            from = stop;
        }
    }
}
