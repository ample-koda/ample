using System.Globalization;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Audio.Tracker;
using Ample.Language;
using Ample.Serendipity.Tracker;
using Ample.Tracker;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// The keys on a tracker block (plan M25): the instrument that its <c>instrument</c> names, in the endless quiet pattern that the tracker editor also plays its keys in, so
/// the music of the module is not in it. It has its own player, which belongs to the audio thread; the player renders and strikes notes without allocating.
/// </summary>
internal sealed class TrackerKeys : IStreamingInstrument
{
    private const int FirstKey = 57, Keys = 8;   // the virtual channels of keys: never one of the module
    private const int Piece = 512;

    private readonly TrackerPlayer player;
    private readonly byte instrument;
    private readonly int shift;
    private readonly double gain;
    private readonly float[] scratch = new float[Piece * 2];
    private readonly int[] pitches = new int[Keys];
    private readonly long[] struck = new long[Keys];
    private long strikes;

    private TrackerKeys(TrackerPlayer player, byte instrument, int shift, double gain)
    {
        this.player = player;
        this.instrument = instrument;
        this.shift = shift;
        this.gain = gain;
        Array.Fill(pitches, -1);
    }

    /// <inheritdoc/>
    public string BlockType => "tracker";

    /// <inheritdoc/>
    public int Channels => 2;

    /// <inheritdoc/>
    public long LengthFrames => player.LengthFrames;

    /// <inheritdoc/>
    public long Position => player.Position;

    /// <summary>Why the keys cannot play a tracker block, or null when they can or when it is another block. It starts nothing.</summary>
    /// <param name="block">The block.</param>
    /// <param name="projectRoot">The project, or null.</param>
    /// <returns>The reason.</returns>
    public static string? WhyNot(BlockNode block, string? projectRoot) => block.Type == "tracker" ? TrackerLive.TakeReason(block, projectRoot) : null;

    /// <summary>What makes the keys of a block, or null when it has no music that can be read, or plugins of this machine: those run for the song.</summary>
    /// <param name="block">The block.</param>
    /// <param name="projectRoot">The project.</param>
    /// <param name="rate">The rate.</param>
    /// <returns>The maker: every call gives a player of its own.</returns>
    public static Func<IStreamingInstrument?>? Of(BlockNode block, string projectRoot, int rate)
    {
        if (WhyNot(block, projectRoot) is not null) return null;
        if (TrackerFiles.TryLoad(BuildFiles.Of(projectRoot, null), block, TrackerLimits.Default, CancellationToken.None).Loaded is not { } loaded) return null;
        TrackerMusic music = new TrackerMusicMaker(projectRoot, rate).Keys(loaded, block, CancellationToken.None);
        music.Rack?.Dispose();   // no plugin of this machine is needed: the player has the effects of the module itself
        TrackerPlan plan = music.Plan;
        TrackerSettingsResult settings = TrackerSettings.Read(block, loaded, TrackerPreflight.ClockOf(block, rate), 0, TrackerLimits.Default, CancellationToken.None);
        byte instrument = (byte)Math.Clamp(settings.Instrument, 1, 255);
        double db = settings.Gain / 100.0;
        return () => new TrackerKeys(new TrackerPlayer(plan), instrument, ShiftOf(block), Math.Pow(10, db / 20));
    }

    /// <inheritdoc/>
    public void Render(Span<int> interleaved, int frames, int channels)
    {
        for (int done = 0; done < frames;)
        {
            int n = Math.Min(Piece, frames - done);
            player.Render(scratch, n);
            for (int f = 0; f < n; f++)
            {
                int at = (done + f) * channels;
                double left = scratch[2 * f] * gain * 32768, right = scratch[(2 * f) + 1] * gain * 32768;
                if (channels == 1)
                {
                    interleaved[at] = (int)Math.Round((left + right) / 2);
                    continue;
                }

                interleaved[at] = (int)Math.Round(left);
                interleaved[at + 1] = (int)Math.Round(right);
            }

            done += n;
        }
    }

    /// <inheritdoc/>
    public void Restart()
    {
        player.Restart();
        Array.Fill(pitches, -1);
    }

    /// <inheritdoc/>
    public bool NoteOn(int pitch, int velocity)
    {
        int at = Array.IndexOf(pitches, pitch);
        if (at < 0) at = Array.IndexOf(pitches, -1);
        if (at < 0)
        {
            at = 0;   // more keys than voices: the oldest one gives way
            for (int i = 1; i < Keys; i++) if (struck[i] < struck[at]) at = i;
        }

        pitches[at] = pitch;
        struck[at] = ++strikes;
        // the same note, instrument and volume as a note that is played along with the block (TrackerTiles.Keyed)
        byte note = (byte)Math.Clamp(pitch + shift + 1, 1, 120);
        int volume = Math.Clamp(((Math.Clamp(velocity, 1, 127) * 64) + 63) / 127, 1, 64);
        player.PlayNote(FirstKey + at, new TrackerCell(note, instrument, VolumeCommand.Volume, (ushort)volume, TrackerEffect.None, 0));
        return true;
    }

    /// <inheritdoc/>
    public void NoteOff(int pitch)
    {
        int at = Array.IndexOf(pitches, pitch);
        if (at < 0) return;
        pitches[at] = -1;
        player.StopNote(FirstKey + at);
    }

    // the pitch of the block in whole semitones; a part of one is not heard on the keys
    private static int ShiftOf(BlockNode block)
    {
        string text = UnitValues.Bare(UnitValues.Normalize(TrackerFiles.Value(block, "pitch"), "st"), "st").Trim();
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double semitones) ? (int)Math.Round(Math.Clamp(semitones, -24, 24)) : 0;
    }
}
