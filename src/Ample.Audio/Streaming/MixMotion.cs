using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Streaming;

/// <summary>
/// What moves in a mixer or bus while it is summed live: the level and the pan of an input (gain2, pan2), the gain of a bus and the fader of the whole mix. Every number is that of the build for the
/// same sample of the song (<c>Renderers.Mixer</c>, <c>Fader</c>, <see cref="ChannelCurves"/>), also in a song with later tempos. One reader, in order; nothing is asked of memory while it plays.
/// </summary>
public sealed class MixMotion
{
    private readonly ChannelCurves? channels;
    private readonly LiveCurve? gain;
    private readonly Fader? fader;

    private MixMotion(ChannelCurves? channels, LiveCurve? gain, Fader? fader)
    {
        this.channels = channels;
        this.gain = gain;
        this.fader = fader;
    }

    /// <summary>Gets a value indicating whether the gain of the bus follows a curve.</summary>
    public bool GainMoves => gain is not null;

    /// <summary>Gets a value indicating whether the fader follows a curve.</summary>
    public bool FaderMoves => fader is not null;

    /// <summary>Whether a value reads a control of which there are no points here (<see cref="SteeredValues"/>): its expression, or the name of points that nobody gave.</summary>
    /// <param name="text">The value without quotes.</param>
    /// <returns>True when it does.</returns>
    internal static bool IsUnread(string text) => ControlBinding.Is(text) ? ControlBinding.Points(text).Count == 0 : ControlExpression.LooksLike(text);

    /// <summary>Reads what moves in a block.</summary>
    /// <param name="type">mixer or bus.</param>
    /// <param name="value">Gives a parameter of the block, or null or an empty text when it is not written.</param>
    /// <param name="timing">Where the take of the block sits in the song.</param>
    /// <param name="why">Why a live sum cannot follow it (a control without its points, a fade on a fader, a text the build refuses), or null.</param>
    /// <param name="inputs">The highest input to look at (<see cref="MixChannels.Top(BlockNode)"/> of the block); every input a mixer can have by default.</param>
    /// <returns>What moves, or null when nothing does or it cannot be followed.</returns>
    public static MixMotion? Of(string type, Func<string, string?> value, StreamTiming timing, out string? why, int inputs = MixChannels.Most)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(timing);
        why = null;
        string Text(string name) => value(name)?.Trim().Trim('"').Trim() ?? string.Empty;
        string faderText = Text("fader"), gainText = type == "bus" ? Text("gain") : string.Empty;
        if (new[] { ("fader", faderText), ("gain", gainText) }.Concat(MixChannels.Names(type, inputs).Select(n => (n, Text(n)))).FirstOrDefault(p => IsUnread(p.Item2)) is { Item1: { } steered })
        {
            why = $"a control moves its {steered}";
            return null;
        }

        try
        {
            int bar = timing.Clocked(string.Empty).Bar;
            ChannelCurves? channels = ChannelCurves.Of(name => value(name) is { } text ? timing.Clocked(text).Text : null, bar, timing.SongRate, null, inputs);
            LiveCurve? gain = ChannelCurves.IsCurve(gainText) ? LiveCurve.Of(gainText, timing, FixedAudio.GainFromCentiDb, fades: true, scale: 100) : null;
            if (gain is null && ChannelCurves.IsCurve(gainText))
            {
                why = $"its gain '{gainText}' cannot be read";
                return null;
            }

            Fader? fader = ChannelCurves.IsCurve(faderText) ? Fader.Of(timing.Clocked(faderText).Text, Text("fader-curve"), bar, timing.SongRate) : null;
            return channels is null && gain is null && fader is null ? null : new MixMotion(channels, gain, fader);
        }
        catch (AmpleException e)
        {
            why = e.Message;   // the build says the same
            return null;
        }
    }

    /// <summary>Whether the level of an input follows a curve.</summary>
    /// <param name="input">The input, 1 for audio1.</param>
    /// <returns>True when it does.</returns>
    public bool LevelMoves(int input) => channels?.LevelMoves(input) == true;

    /// <summary>Whether the pan of an input follows a curve.</summary>
    /// <param name="input">The input, 1 for audio1.</param>
    /// <returns>True when it does.</returns>
    public bool PanMoves(int input) => channels?.PanMoves(input) == true;

    /// <summary>The Q15 gain of an input whose level moves.</summary>
    /// <param name="input">The input, 1 for audio1.</param>
    /// <param name="sample">The sample of the song.</param>
    /// <returns>The gain.</returns>
    public int Level(int input, long sample) => channels!.Gain(input, sample, 0);

    /// <summary>The Q15 scale of the left side of an input whose pan moves.</summary>
    /// <param name="input">The input, 1 for audio1.</param>
    /// <param name="sample">The sample of the song.</param>
    /// <returns>The scale.</returns>
    public int Left(int input, long sample) => channels!.Left(input, sample, 32768);

    /// <summary>The Q15 scale of the right side of an input whose pan moves.</summary>
    /// <param name="input">The input, 1 for audio1.</param>
    /// <param name="sample">The sample of the song.</param>
    /// <returns>The scale.</returns>
    public int Right(int input, long sample) => channels!.Right(input, sample, 32768);

    /// <summary>The Q15 gain of the whole mix: that of the bus times the fader, as the build multiplies them.</summary>
    /// <param name="sample">The sample of the song.</param>
    /// <param name="stillGain">The gain of the bus when it does not move here (32768 for a mixer), or null to follow the curve.</param>
    /// <param name="stillFader">The fader when it does not move here, or null to follow the curve.</param>
    /// <returns>The gain.</returns>
    public int Whole(long sample, int? stillGain, int? stillFader) => (int)((long)(stillGain ?? gain!.At(sample)) * (stillFader ?? fader!.At(sample)) / 32768);
}

/// <summary>The level curves of a send while it is summed live (level1 to level4): the numbers of the build for the same sample of the song.</summary>
public sealed class SendMotion
{
    private readonly ChannelCurves levels;

    private SendMotion(ChannelCurves levels) => this.levels = levels;

    /// <summary>Reads what moves in a send.</summary>
    /// <param name="value">Gives a parameter of the block, or null or an empty text when it is not written.</param>
    /// <param name="timing">Where the take of the block sits in the song.</param>
    /// <param name="why">Why a live sum cannot follow it, or null.</param>
    /// <returns>What moves, or null when nothing does or it cannot be followed.</returns>
    public static SendMotion? Of(Func<string, string?> value, StreamTiming timing, out string? why)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(timing);
        why = null;
        if (MixChannels.Names("send").FirstOrDefault(n => MixMotion.IsUnread(value(n)?.Trim().Trim('"').Trim() ?? string.Empty)) is { } steered)
        {
            why = $"a control moves its {steered}";
            return null;
        }

        try
        {
            return ChannelCurves.OfSend(name => value(name) is { } text ? timing.Clocked(text).Text : null, timing.Clocked(string.Empty).Bar,
                timing.SongRate) is { } made ? new SendMotion(made) : null;
        }
        catch (AmpleException e)
        {
            why = e.Message;
            return null;
        }
    }

    /// <summary>Whether the level of an input follows a curve.</summary>
    /// <param name="input">The input, 1 for audio1.</param>
    /// <returns>True when it does.</returns>
    public bool Moves(int input) => levels.LevelMoves(input);

    /// <summary>The Q15 level of an input at a sample of the song.</summary>
    /// <param name="input">The input, 1 for audio1.</param>
    /// <param name="sample">The sample of the song.</param>
    /// <returns>The level.</returns>
    public int Level(int input, long sample) => levels.Gain(input, sample, 0);
}
