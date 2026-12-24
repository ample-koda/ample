using System.Numerics;
using System.Runtime.InteropServices;

namespace Ample.Audio.Engine;

internal static partial class SampledInstruments
{
    /// <summary>
    /// Adds the voices of a SoundFont take up, on more threads when it may. A voice is worked out a run at a time into arrays of its thread, and the run is then added to
    /// the sums under a lock of that place of the take. The sums are of whole numbers, so the order in which runs are added changes nothing: the take has the same bytes on
    /// any number of threads.
    /// </summary>
    /// <param name="plan">The plan.</param>
    /// <param name="length">The frames of the take.</param>
    /// <param name="stereo">Whether the take has two sides.</param>
    /// <param name="scratch">Gives a sum of zeros (a send is only made when a note sends).</param>
    internal sealed class Sf2Adder(Sf2Plan plan, int length, bool stereo, Func<long[]> scratch)
    {
        private const int Run = ToneHit.StopEvery;
        private readonly object sends = new();   // the making of the send sums
        private readonly object[] places = [.. Enumerable.Range(0, (length / Run) + 1).Select(_ => new object())];

        /// <summary>Gets the left side, or the only one.</summary>
        public required long[] Left { get; init; }

        /// <summary>Gets the right side, or null.</summary>
        public required long[]? Right { get; init; }

        /// <summary>Gets the level reference, or null without <c>level auto</c>.</summary>
        public required long[]? ReferenceLeft { get; init; }

        /// <summary>Gets its right side, or null.</summary>
        public required long[]? ReferenceRight { get; init; }

        /// <summary>Gets the reverb send; null when no note sends.</summary>
        public long[]? SendLeft { get; private set; }

        /// <summary>Gets its right side.</summary>
        public long[]? SendRight { get; private set; }

        /// <summary>Gets the chorus send; null when no note sends.</summary>
        public long[]? ChorusLeft { get; private set; }

        /// <summary>Gets its right side.</summary>
        public long[]? ChorusRight { get; private set; }

        /// <summary>Adds every note.</summary>
        /// <param name="threads">The threads it may use.</param>
        /// <param name="stop">Stops it: before a note and after every run.</param>
        public void AddAll(int threads, CancellationToken stop)
        {
            int count = plan.Notes.Count;
            if (threads <= 1 || count < 2)
            {
                Sides own = new();
                for (int i = 0; i < count; i++) Add(i, own, stop);
                return;
            }

            try
            {
                Parallel.For(
                    0, count, new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = stop }, () => new Sides(),
                    (i, _, own) =>
                    {
                        Add(i, own, stop);
                        return own;
                    },
                    _ => { });
            }
            catch (AggregateException many) when (many.InnerExceptions.Count > 0)
            {
                // as on one thread: the failure itself
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(many.InnerExceptions[0]);
            }
        }

        private void Add(int index, Sides own, CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            Sf2Voice voice = new(plan, plan.Notes[index], length);
            Sf2Frame f = default;
            for (bool sounds = true; sounds;)
            {
                stop.ThrowIfCancellationRequested();
                int place = Math.Max(0, voice.Start + voice.Frame) / Run, from = place * Run, first = Run, last = -1;
                long reverb = 0, chorus = 0;
                own.Clear();
                while (voice.Start + voice.Frame < from + Run)
                {
                    if (!voice.Next(ref f))
                    {
                        sounds = false;
                        break;
                    }

                    if (!f.Heard) continue;
                    int at = voice.Start + voice.Frame - 1 - from;
                    first = Math.Min(first, at);
                    last = at;
                    own.Left[at] = f.Left;
                    own.Right[at] = f.Right;
                    own.ReferenceLeft[at] = f.ReferenceLeft;
                    own.ReferenceRight[at] = f.ReferenceRight;
                    own.SendLeft[at] = f.SendLeft;
                    own.SendRight[at] = f.SendRight;
                    own.ChorusLeft[at] = f.ChorusLeft;
                    own.ChorusRight[at] = f.ChorusRight;
                    reverb |= f.SendLeft | f.SendRight;
                    chorus |= f.ChorusLeft | f.ChorusRight;
                }

                if (last < 0) continue;
                (long[]? sl, long[]? sr, long[]? cl, long[]? cr) = SendsFor(reverb != 0, chorus != 0);
                int n = last - first + 1;
                lock (places[place])
                {
                    void Sum(long[]? into, long[] made)
                    {
                        if (into is not null) AddUp(into.AsSpan(from + first, n), made.AsSpan(first, n));
                    }

                    Sum(Left, own.Left);
                    Sum(Right, own.Right);
                    Sum(ReferenceLeft, own.ReferenceLeft);
                    Sum(ReferenceRight, own.ReferenceRight);
                    Sum(sl, own.SendLeft);
                    Sum(sr, own.SendRight);
                    Sum(cl, own.ChorusLeft);
                    Sum(cr, own.ChorusRight);
                }
            }
        }

        // the send sums a run adds to; they are made at the first run that sends
        private (long[]? SendLeft, long[]? SendRight, long[]? ChorusLeft, long[]? ChorusRight) SendsFor(bool reverb, bool chorus)
        {
            if (!reverb && !chorus) return default;
            lock (sends)
            {
                if (reverb)
                {
                    SendLeft ??= scratch();
                    if (stereo) SendRight ??= scratch();
                }

                if (chorus)
                {
                    ChorusLeft ??= scratch();
                    if (stereo) ChorusRight ??= scratch();
                }

                return (reverb ? SendLeft : null, reverb ? SendRight : null, chorus ? ChorusLeft : null, chorus ? ChorusRight : null);
            }
        }

        private static void AddUp(Span<long> into, ReadOnlySpan<long> made)
        {
            Span<Vector<long>> wide = MemoryMarshal.Cast<long, Vector<long>>(into);
            ReadOnlySpan<Vector<long>> more = MemoryMarshal.Cast<long, Vector<long>>(made);
            for (int i = 0; i < wide.Length; i++) wide[i] += more[i];
            for (int i = wide.Length * Vector<long>.Count; i < into.Length; i++) into[i] += made[i];
        }

        // a run of one voice, one array per sum
        private sealed class Sides
        {
            public long[] Left { get; } = new long[Run];

            public long[] Right { get; } = new long[Run];

            public long[] ReferenceLeft { get; } = new long[Run];

            public long[] ReferenceRight { get; } = new long[Run];

            public long[] SendLeft { get; } = new long[Run];

            public long[] SendRight { get; } = new long[Run];

            public long[] ChorusLeft { get; } = new long[Run];

            public long[] ChorusRight { get; } = new long[Run];

            // a frame that is not heard adds nothing
            public void Clear()
            {
                foreach (long[] side in new[] { Left, Right, ReferenceLeft, ReferenceRight, SendLeft, SendRight, ChorusLeft, ChorusRight }) Array.Clear(side);
            }
        }
    }
}
