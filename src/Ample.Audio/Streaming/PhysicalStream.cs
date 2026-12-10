using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>
/// The streaming twin of the physical block (Pulse): the take's own player (<see cref="PhysicalPlayer"/>) frame by frame, so it gives the take's samples. The
/// STK voices carry their state from the first frame on (delay lines, filters, noise), so a jump into the take restores a saved state: the whole player,
/// walked field by field (<see cref="StreamingEffects.StateWalk"/>). Live notes play on the same voicer as the notes of the take.
/// </summary>
internal sealed class PhysicalStream : ISeekableInstrument
{
    private readonly Func<PhysicalPlayer> make;
    // the state of a new player: a restart puts it back instead of making the voices again
    private readonly long[] start;
    private readonly PhysicalPlayer player;

    private PhysicalStream(Func<PhysicalPlayer> make)
    {
        this.make = make;
        player = make();
        start = StreamingEffects.StateWalk.Save(player);
    }

    public string BlockType => PhysicalRenderer.Type;

    public int Channels => 2;

    public long LengthFrames => player.Length;

    public long Position => player.Position;

    /// <summary>The twin of a block, or null when the block is off (its take is silence).</summary>
    public static PhysicalStream? Of(RenderRequest request)
    {
        if (PhysicalRenderer.PlayerOf(request) is null) return null;
        return new PhysicalStream(() => PhysicalRenderer.PlayerOf(request)!);
    }

    public void Render(Span<int> interleaved, int frames, int channels)
    {
        player.TakeLive();
        for (int f = 0; f < frames; f++)
        {
            int v = player.NextSample();
            int i = f * channels;
            for (int ch = 0; ch < channels; ch++) interleaved[i + ch] = v;
        }
    }

    public void Restart() => StreamingEffects.StateWalk.Restore(player, start);

    public bool NoteOn(int pitch, int velocity)
    {
        player.LiveNoteOn(pitch, velocity);
        return true;
    }

    public void NoteOff(int pitch) => player.LiveNoteOff(pitch);

    // the voices ring with what they played before: the frame is reached with the state saved there
    public bool SkipTo(long frame)
    {
        Restart();
        player.MoveTo(frame);
        return false;
    }

    public long[] SaveState() => StreamingEffects.StateWalk.Save(player);

    public void RestoreState(long[] values) => StreamingEffects.StateWalk.Restore(player, values);

    /// <summary>Gets a new player for tests (the take played again from its start).</summary>
    internal PhysicalPlayer NewPlayer() => make();
}
