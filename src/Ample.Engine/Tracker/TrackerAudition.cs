using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Tracker;

namespace Ample.Engine.Tracker;

/// <summary>
/// A short sound of a tracker as a WAV: one note of an instrument, or one pattern once. It is for a client that cannot play itself (the assistant, a page without a worklet).
/// Plugins do not run here: their slots are silent.
/// </summary>
public static class TrackerAudition
{
    /// <summary>The longest sound, in seconds.</summary>
    public const int MostSeconds = 60;

    private const int Rate = 44_100;

    /// <summary>One note.</summary>
    /// <param name="target">The tracker.</param>
    /// <param name="instrument">The instrument, or the sample of a module without instruments, from 1.</param>
    /// <param name="note">The note as a cell writes it, such as <c>C-5</c>.</param>
    /// <param name="seconds">How long the key is down, 0.1 to 10.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The WAV.</returns>
    /// <exception cref="AmpleException">There is no such instrument or note, or the length is wrong.</exception>
    public static byte[] Note(TrackerTarget target, int instrument, string note, double seconds, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(target);
        TrackerModule module = target.Module;
        int most = Math.Min(255, module.Instruments.Length > 0 ? module.Instruments.Length : module.Samples.Length);
        if (instrument < 1 || instrument > most) throw new AmpleException("AMP5458", FormattableString.Invariant($"There is no instrument {instrument}: there are {most}."));
        int key = CellCodec.NoteOf(note);
        if (key is < TrackerNote.Min or > TrackerNote.Max) throw new AmpleException("AMP5458", $"\"{note}\" is not a note from C-0 to B-9.");
        if (!(seconds is >= 0.1 and <= 10)) throw new AmpleException("AMP5458", "The length is a number of seconds from 0.1 to 10.");

        // at tempo 125 and speed 5 a row is a tenth of a second
        int down = (int)Math.Round(seconds * 10), channels = Math.Max(1, module.Channels.Length);
        TrackerCell[] cells = new TrackerCell[(down + 1) * channels];
        cells[0] = new TrackerCell((byte)key, (byte)instrument, VolumeCommand.None, 0, TrackerEffect.None, 0);
        cells[down * channels] = new TrackerCell(TrackerNote.Off, 0, VolumeCommand.None, 0, TrackerEffect.None, 0);
        TrackerPattern alone = new(down + 1, channels, [.. cells]);
        module = module with { Patterns = [alone], Sequences = [new TrackerSequence("", [0], 0, 1_250_000, 5)] };
        return Render(target, module, tailSeconds: 3, token);
    }

    /// <summary>One pattern, once.</summary>
    /// <param name="target">The tracker.</param>
    /// <param name="pattern">The pattern.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The WAV.</returns>
    /// <exception cref="AmpleException">There is no such pattern.</exception>
    public static byte[] Pattern(TrackerTarget target, int pattern, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(target);
        TrackerModule module = target.Module;
        if (pattern < 0 || pattern >= module.Patterns.Length) throw new AmpleException("AMP5458", FormattableString.Invariant($"There is no pattern {pattern}."));
        TrackerSequence? first = module.Sequences.Length > 0 ? module.Sequences[0] : null;
        TrackerSequence alone = new("", [(ushort)pattern], 0, first?.Tempo ?? 1_250_000, first?.Speed ?? 6);
        return Render(target, module with { Sequences = [alone] }, tailSeconds: 2, token);
    }

    /// <summary>One sample of a module as a WAV of its own, with its loops.</summary>
    /// <param name="module">The module.</param>
    /// <param name="number">The sample, from 1.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The WAV.</returns>
    /// <exception cref="AmpleException">There is no such sample, or it has no sound.</exception>
    public static byte[] Sample(TrackerModule module, int number, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(module);
        if (number < 1 || number > module.Samples.Length) throw new AmpleException("AMP5458", FormattableString.Invariant($"There is no sample {number}."));
        TrackerSample sample = module.Samples[number - 1];
        if (sample.Opl is not null) throw new AmpleException("AMP5458", FormattableString.Invariant($"Sample {number} is an FM sound: it has no recording."));
        if (sample.Frames == 0) throw new AmpleException("AMP5458", FormattableString.Invariant($"Sample {number} is empty."));
        if (44L + sample.Data.Length * 2L > MostBytes) throw new AmpleException("AMP5814", FormattableString.Invariant($"Sample {number} is larger than 32 MiB."));

        // the writer of the text makes the WAV, so there is one way a sample becomes a file: a module that holds nothing else
        TrackerModule one = module with
        {
            Samples = [sample],
            Instruments = [],
            Plugins = [],
            Patterns = [new TrackerPattern(1, 1, [default])],
            Channels = [.. module.Channels.Take(1)],
            Sequences = [new TrackerSequence("", [0], 0, 1_250_000, 6)],
        };
        return TrackerImport.ToText(one, "s", token).Files[0].Bytes;
    }

    /// <summary>The largest sample that is handed out.</summary>
    public const long MostBytes = 32L << 20;

    private static byte[] Render(TrackerTarget target, TrackerModule module, int tailSeconds, CancellationToken token)
    {
        TrackerSettingsResult settings = TrackerSettings.Read(target.Block, target.Loaded, TrackerAudio.ClockOf(target.Block, Rate), 0, TrackerLimits.Default, token);
        settings.ThrowIfWrong();
        TrackerPlayOptions options = settings.Options with
        {
            Sequence = 0,
            StartOrder = 0,
            StartRow = 0,
            EndOrder = -1,
            EndRow = 0,
            Repeats = 0,
            Tail = TrackerTail.Ring,
            TailSeconds = tailSeconds,
            LaneOfChannel = [],
            LaneOfInstrument = [],
            Notes = [],
            MutedChannels = [],
            SoloChannels = [],
            SilentInstruments = [],
            PlayPatterns = true,
            MaxFrames = (long)MostSeconds * Rate,
        };
        TrackerPlayer player = new(TrackerPlayer.Prepare(module, options, TrackerLimits.Default, token));
        int frames = (int)Math.Min(player.LengthFrames, (long)MostSeconds * Rate);
        float[] both = new float[8192];
        short[] left = new short[frames], right = new short[frames];
        for (int at = 0; at < frames;)
        {
            token.ThrowIfCancellationRequested();
            int now = Math.Min(both.Length / 2, frames - at);
            player.Render(both.AsSpan(0, now * 2), now);
            for (int i = 0; i < now; i++)
            {
                left[at + i] = Step(both[i * 2]);
                right[at + i] = Step(both[i * 2 + 1]);
            }

            at += now;
        }

        return StereoWav.Encode(new StereoBuffer(left, right), Rate);
    }

    private static short Step(float value) => (short)Math.Clamp(Math.Round(value * 32768.0, MidpointRounding.AwayFromZero), short.MinValue, short.MaxValue);
}
