using System.Runtime.InteropServices;
using Ample.Audio.Streaming;

namespace Ample.Audio.Live;

/// <summary>
/// The rest of a long hit: what comes after the part that is held in memory. It lies in a temporary file as the build makes it, at the rate of the output, and is read ahead by a thread of
/// the kit. Every kit that plays it and every hit that sounds has a hold on it; the file goes away with the last one (<see cref="LetGo"/>).
/// </summary>
public sealed class LiveKitTail
{
    private static readonly List<Shared> Known = [];

    private readonly FileStream file;
    private int failed;   // 1 when it was told that it cannot be read
    private int holds = 1;   // of whoever made it; at 0 it is gone for good
    private (short[] Left, short[] Right) first;   // the part in memory, for the next kit that plays it

    private LiveKitTail(FileStream file, int head, int frames) => (this.file, Head, Frames) = (file, head, frames);

    /// <summary>Gets a value indicating whether the file is gone.</summary>
    public bool IsGone => Volatile.Read(ref holds) == 0;

    /// <summary>Gets the first frame that is read from here.</summary>
    public int Head { get; }

    /// <summary>Gets the frames of the whole hit.</summary>
    public int Frames { get; }

    /// <summary>
    /// The rest of a sample that is in memory now (the set it is from may leave later). The same sample gets the file it has while somebody holds it, so a block whose level moves writes nothing.
    /// </summary>
    /// <param name="whole">The sample, left and right; the same array twice for a mono one. Nobody writes into it.</param>
    /// <param name="head">The frames that stay in memory.</param>
    /// <param name="frames">The frames of the hit at most.</param>
    /// <returns>The first part, and the rest with a hold for the caller, or null when nothing sounds after it.</returns>
    internal static ((short[] Left, short[] Right) Head, LiveKitTail? Tail) Of((short[] Left, short[] Right) whole, int head, int frames)
    {
        lock (Known)
        {
            Known.RemoveAll(k => !k.Tail.TryGetTarget(out LiveKitTail? there) || there.IsGone);
            foreach (Shared k in Known)
            {
                if (k.IsOf(whole) && k.Most == frames && k.Tail.TryGetTarget(out LiveKitTail? there) && there.Head == head && there.Hold()) return (there.first, there);
            }

            int at = 0;
            void Next(short[] into, int count)
            {
                for (int i = 0; i < count; i++, at++)
                {
                    (into[i * 2], into[(i * 2) + 1]) = (at < whole.Left.Length ? whole.Left[at] : (short)0, at < whole.Right.Length ? whole.Right[at] : (short)0);
                }
            }

            int length = Math.Min(frames, Math.Max(whole.Left.Length, whole.Right.Length));
            ((short[] Left, short[] Right) first, LiveKitTail? tail) = Write(head, length, ReferenceEquals(whole.Left, whole.Right), Next);
            if (tail is null) return (first, null);
            tail.first = first;
            Known.Add(new Shared(new(whole.Left), new(whole.Right), frames, new(tail)));
            return (first, tail);
        }
    }

    /// <summary>One more holds it (any thread, also the audio thread: it does not wait).</summary>
    /// <returns>False when it is gone already.</returns>
    internal bool Hold()
    {
        int now = Volatile.Read(ref holds);
        while (now > 0)
        {
            int before = Interlocked.CompareExchange(ref holds, now + 1, now);
            if (before == now) return true;
            now = before;
        }

        return false;
    }

    /// <summary>One holds it no more; the last one closes the file. Never on the audio thread.</summary>
    public void LetGo()
    {
        if (Interlocked.Decrement(ref holds) == 0) file.Dispose();
    }

    /// <summary>Writes a hit that is made piece by piece.</summary>
    /// <param name="head">The frames that stay in memory.</param>
    /// <param name="frames">The frames of the hit at most.</param>
    /// <param name="mono">Whether both sides are the same.</param>
    /// <param name="next">Gives the next frames, left and right one after the other; asked in their order.</param>
    /// <returns>The first part, and the rest or null when nothing sounds after it.</returns>
    internal static ((short[] Left, short[] Right) Head, LiveKitTail? Tail) Write(int head, int frames, bool mono, Action<short[], int> next)
    {
        const int block = 4096;
        short[] buffer = new short[block * 2], left = new short[head], right = mono ? left : new short[head];
        FileStream file = new(
            Path.Combine(Path.GetTempPath(), "ample-pad-" + Guid.NewGuid().ToString("N")), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16, FileOptions.DeleteOnClose);
        try
        {
            int last = -1;
            for (int at = 0; at < frames;)
            {
                int count = Math.Min(at < head ? head - at : frames - at, block);
                next(buffer, count);
                for (int i = 0; i < count; i++)
                {
                    if (buffer[i * 2] != 0 || buffer[(i * 2) + 1] != 0) last = at + i;
                    if (at < head) (left[at + i], right[at + i]) = (buffer[i * 2], buffer[(i * 2) + 1]);
                }

                if (at >= head) file.Write(MemoryMarshal.AsBytes(buffer.AsSpan(0, count * 2)));
                at += count;
            }

            file.Flush();
            if (last >= head) return ((left, right), new LiveKitTail(file, head, last + 1));
            file.Dispose();
            short[] kept = left[..(last + 1)];
            return ((kept, mono ? kept : right[..(last + 1)]), null);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>Reads frames of the hit; one thread at a time.</summary>
    /// <param name="at">The first frame, from <see cref="Head"/> on.</param>
    /// <param name="into">Where they go: left and right one after the other.</param>
    internal void Read(int at, Span<short> into)
    {
        Span<byte> bytes = MemoryMarshal.AsBytes(into);
        for (int done = 0; done < bytes.Length;)
        {
            int read = 0;
            try
            {
                read = RandomAccess.Read(file.SafeFileHandle, bytes[done..], ((long)(at - Head) * 4) + done);
            }
#pragma warning disable CA1031 // on the thread of the kit, which has nobody above it: an exception that leaves it ends the program
            catch (Exception ex)
#pragma warning restore CA1031
            {
                // a disk that fails gives silence for this piece; the next one is asked again. Told once for a file
                if (Interlocked.Exchange(ref failed, 1) == 0) LiveFault.Tell("A long hit is silent where its file cannot be read", ex);
            }

            if (read <= 0)
            {
                bytes[done..].Clear();
                return;
            }

            done += read;
        }
    }

    // the sample it was written from; neither the sample nor the file stays because of this list
    private sealed record Shared(WeakReference<short[]> Left, WeakReference<short[]> Right, int Most, WeakReference<LiveKitTail> Tail)
    {
        public bool IsOf((short[] Left, short[] Right) whole) =>
            Left.TryGetTarget(out short[]? left) && ReferenceEquals(left, whole.Left) && Right.TryGetTarget(out short[]? right) && ReferenceEquals(right, whole.Right);
    }
}

/// <summary>A long hit that sounds: a ring that the thread of the kit fills ahead of the audio thread. Neither waits for the other.</summary>
internal sealed class LiveKitStream
{
    /// <summary>The frames that are read ahead: more than a second.</summary>
    public const int Size = 1 << 16;

    // only the audio thread goes from Free over Taking to Taken and from Taken to Left; only the reading thread makes a place Free or Closed, and lets go of the file then
    private const int Free = 0, Taken = 1, Left = 2, Taking = 3, Closed = 4;
    private readonly short[] ring = new short[Size * 2];
    private LiveKitTail? tail;
    private int state;
    private int read;
    private int written;
    private int frames;

    /// <summary>Gets the frames of the hit (the audio thread).</summary>
    public int Frames => frames;

    /// <summary>Takes the place for a hit (the audio thread).</summary>
    /// <param name="of">The rest of the hit.</param>
    /// <returns>False while another hit has it, or when the file is gone.</returns>
    public bool Take(LiveKitTail of)
    {
        if (Interlocked.CompareExchange(ref state, Taking, Free) != Free) return false;
        if (!of.Hold())
        {
            Volatile.Write(ref state, Free);
            return false;
        }

        (tail, frames) = (of, of.Frames);
        read = written = of.Head;
        Volatile.Write(ref state, Taken);
        return true;
    }

    /// <summary>The hit is over (the audio thread); the place is free when the other thread has seen it.</summary>
    public void Leave() => Interlocked.CompareExchange(ref state, Left, Taken);

    /// <summary>Reads a frame (the audio thread).</summary>
    /// <param name="at">The frame; never one before <see cref="Passed"/>.</param>
    /// <param name="leftGain">The gain of the left side (Q15).</param>
    /// <param name="rightGain">The gain of the right side.</param>
    /// <returns>Both sides, or silence when it is not there yet.</returns>
    public (double Left, double Right) At(int at, int leftGain, int rightGain)
    {
        if (at >= Volatile.Read(ref written)) return (0, 0);
        int i = (at % Size) * 2;
        return (LiveKit.AtGain(ring[i], leftGain), LiveKit.AtGain(ring[i + 1], rightGain));
    }

    /// <summary>Everything before a frame may be overwritten (the audio thread).</summary>
    /// <param name="at">The frame.</param>
    public void Passed(int at)
    {
        if (at > read) Volatile.Write(ref read, at);
    }

    /// <summary>Reads ahead (the thread of the kit).</summary>
    public void Fill()
    {
        int now = Volatile.Read(ref state);
        if (now == Left)
        {
            try
            {
                LetGo();
            }
            finally
            {
                Volatile.Write(ref state, Free);   // also when the file does not close: the next hit needs the place
            }
        }

        if (now != Taken) return;
        int end = (int)Math.Min(tail!.Frames, (long)Volatile.Read(ref read) + Size);
        while (written < end)
        {
            int at = written % Size, count = Math.Min(end - written, Size - at);
            tail!.Read(written, ring.AsSpan(at * 2, count * 2));
            Volatile.Write(ref written, written + count);
        }
    }

    /// <summary>The kit is over (the thread of the kit): the file is let go of, and a hit that still sounds hears what was read and then silence.</summary>
    public void Close()
    {
        SpinWait wait = default;
        while (true)
        {
            int now = Volatile.Read(ref state);
            if (now == Closed) return;
            if (now != Taking && Interlocked.CompareExchange(ref state, Closed, now) == now)
            {
                if (now is Taken or Left) LetGo();
                return;
            }

            wait.SpinOnce();   // the audio thread is taking it: a few steps
        }
    }

    private void LetGo()
    {
        LiveKitTail? of = tail;
        tail = null;
        of?.LetGo();
    }
}
