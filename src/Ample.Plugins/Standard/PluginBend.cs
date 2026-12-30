using Ample.Audio.Engine;
using Ample.Audio.Streaming;

namespace Ample.Plugins.Standard;

/// <summary>
/// The pitch bend of the notes of a plugin instrument, live. Build renders the plugin and then moves the pitch of the whole take (<see cref="PitchBend.Apply"/>). The pump of
/// <see cref="PluginLiveInstrument"/> does it on what the plugin gave, before it lies in the ring: the same twin as the other instruments (<see cref="BentInstrument"/>) reads the raw
/// blocks from here, so from the start of the take on the samples are the bent take's of what the plugin played. All of it runs on the pump, never on the audio thread. The method
/// needs a frame of what comes after a sample, so the plugin runs that much farther ahead.
/// </summary>
internal sealed class PluginBend
{
    private const int RawFrames = 1 << 15;   // a frame of the method, the largest block and what a start inside the take reads before its place
    private const int Piece = 512;

    private readonly Line[] lines;
    private readonly byte[] notes;
    private readonly RenderRequest request;
    private readonly bool floats;
    private readonly int[] scratch = new int[2 * Piece];
    private long raw;   // the take frames the plugin gave so far

    private PluginBend(byte[] notes, RenderRequest request, bool floats)
    {
        (this.notes, this.request, this.floats) = (notes, request, floats);
        lines = new Line[1 + PluginProcess.MaxAux];
    }

    /// <summary>Gets how many frames after a sample the method reads.</summary>
    internal int Ahead => lines[0].Bent.Ahead;

    /// <summary>Gets the take frames that are done: bent and in the ring, or so far behind the clock that nobody hears them.</summary>
    internal long Done { get; private set; }

    /// <summary>The bend of a block, or null when nothing in its notes bends.</summary>
    /// <param name="request">The request of the block, with its notes.</param>
    /// <param name="floats">Whether the take of the block is a float take.</param>
    /// <returns>The bend.</returns>
    internal static PluginBend? Of(RenderRequest request, bool floats)
    {
        if (!request.Inputs.TryGetValue("notes", out byte[]? notes) || !PitchBend.Has(notes)) return null;
        PluginBend made = new(notes, request, floats);
        return made.LineOf(0) is null ? null : made;
    }

    /// <summary>Starts at a place of the take: 0 gives the samples of the build, elsewhere the phases start there (close, not the take).</summary>
    /// <param name="frame">The take frame.</param>
    /// <param name="keep">Whether the raw sound before the place is still what the plugin plays (the pump goes on where its ring ends).</param>
    internal void StartAt(long frame, bool keep)
    {
        raw = Done = frame;
        foreach (Line? line in lines)
        {
            if (line is null) continue;
            if (!keep) line.Raw.Clear();
            line.Bent.SkipTo(frame);
        }
    }

    /// <summary>Takes a frame the plugin gave.</summary>
    /// <param name="bus">0 for the main output, 1 and on for out2 and on.</param>
    /// <param name="frame">The take frame.</param>
    /// <param name="left">The left sample.</param>
    /// <param name="right">The right sample.</param>
    internal void Write(int bus, long frame, float left, float right)
    {
        LineOf(bus)?.Raw.Write(frame, Whole(left), Whole(right));
        if (bus == 0) raw = frame + 1;
    }

    /// <summary>Bends what can be bent now and lays it in the rings.</summary>
    /// <param name="heard">The place of the clock: what lies well before it is skipped.</param>
    /// <param name="length">The frames of the take.</param>
    /// <param name="rings">The rings (left and right in turns), the main one first; a ring that is not there is null.</param>
    internal void Move(long heard, long length, ReadOnlySpan<float[]?> rings)
    {
        long end = raw >= length ? length : Math.Min(length, raw - Ahead);
        Done = Math.Max(Done, end);
        // far behind the clock (a seek, a plugin that started late): nobody hears that part, so it is not worked out
        if (end < heard - (2L * Ahead)) return;
        long from = Math.Min(heard, end) - (2L * Ahead);
        for (int bus = 0; bus < rings.Length; bus++)
        {
            if (rings[bus] is not { } ring || LineOf(bus) is not { } line) continue;
            if (line.Bent.Position < from) line.Bent.SkipTo(from);
            int size = ring.Length / 2;
            while (line.Bent.Position < end)
            {
                long at = line.Bent.Position;
                int n = (int)Math.Min(Piece, end - at);
                line.Bent.Render(scratch, n, 2);
                for (int i = 0; i < n; i++)
                {
                    int to = (int)((at + i) % size) * 2;
                    ring[to] = scratch[i * 2] / (floats ? 32768f : 32767f);
                    ring[to + 1] = scratch[(i * 2) + 1] / (floats ? 32768f : 32767f);
                }
            }
        }
    }

    // the take that is bent holds 16 bits (as PluginLiveInstrument.Render gives it)
    private int Whole(float value) => floats ? FloatTake.Round(value) : (int)Math.Clamp(Math.Round(value * 32767), -32768, 32767);

    // a line per output, made when the plugin first has it
    private Line? LineOf(int bus)
    {
        if (lines[bus] is { } line) return line;
        RawTake take = new(checked(request.BarCount * request.SamplesPerBar));
        if (BentInstrument.Of(take, notes, request, () => null) is not BentInstrument bent) return null;
        if (bus > 0 && lines[0].Bent.Position is > 0 and long at) bent.SkipTo(at);
        return lines[bus] = new Line(take, bent);
    }

    private sealed record Line(RawTake Raw, BentInstrument Bent);

    // what the plugin gave, read by take frame
    private sealed class RawTake(long length) : ISeekableInstrument
    {
        private readonly int[] ring = new int[2 * RawFrames];

        public string BlockType => "plugin-instrument";

        public int Channels => 2;

        public long LengthFrames => length;

        public long Position { get; private set; }

        public void Clear() => Array.Clear(ring);

        public void Write(long frame, int left, int right)
        {
            int at = (int)(frame % RawFrames) * 2;
            (ring[at], ring[at + 1]) = (left, right);
        }

        public void Render(Span<int> interleaved, int frames, int channels)
        {
            for (int i = 0; i < frames; i++, Position++)
            {
                int at = (int)(Position % RawFrames) * 2;
                (interleaved[i * 2], interleaved[(i * 2) + 1]) = (ring[at], ring[at + 1]);
            }
        }

        public void Restart() => Position = 0;

        public bool SkipTo(long frame)
        {
            Position = frame;
            return true;
        }

        public bool NoteOn(int pitch, int velocity) => false;

        public void NoteOff(int pitch)
        {
        }

        public long[] SaveState() => [];

        public void RestoreState(long[] values)
        {
        }
    }
}
