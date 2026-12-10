using System.Globalization;

namespace Ample.Serendipity;

/// <summary>What the transport knows about the playback, for the display (owner pick, 2026-12-08).</summary>
/// <param name="Mode">The play mode.</param>
/// <param name="Starting">Whether it is starting or building before anything plays.</param>
/// <param name="Playing">Whether sound plays.</param>
/// <param name="Total">How many blocks the song has (0 when not known).</param>
/// <param name="Built">How many of them are built or live.</param>
/// <param name="Recording">Whether a MIDI recording is active.</param>
public readonly record struct LcdInfo(PlayMode Mode, bool Starting, bool Playing, int Total, int Built, bool Recording);

/// <summary>What the display shows for it.</summary>
/// <param name="DigitsOpacity">The opacity of the time digits.</param>
/// <param name="DigitsAmber">Whether the digits are amber (it plays, but not every block is built).</param>
/// <param name="Pie">The fill (0..1) of the pie in the top-right corner, or null for no pie.</param>
/// <param name="Segments">Whether one segment per block shows under the time.</param>
/// <param name="LiveDot">Whether the green dot of Pulse shows left of the time.</param>
/// <param name="RecordDot">Whether the red dot of a MIDI recording shows in the bottom-right corner.</param>
/// <param name="Words">The state in words for the sub line (empty when nothing is to be said).</param>
public readonly record struct LcdVisual(double DigitsOpacity, bool DigitsAmber, double? Pie, bool Segments, bool LiveDot, bool RecordDot, string Words)
{
    /// <summary>Gets the visual of a state with nothing to show.</summary>
    public static LcdVisual Plain { get; } = new(1, false, null, false, false, false, string.Empty);
}

/// <summary>The rules that turn the state of the playback into what the display shows.</summary>
public static class LcdStateRules
{
    /// <summary>A build of this many blocks or fewer is a small edit (a pie in the corner); more is a real build (a segment per block).</summary>
    public const int SmallBuildMaxBlocks = 3;

    /// <summary>The opacity of the digits while starting or building before anything plays.</summary>
    public const double DimmedOpacity = 0.45;

    /// <summary>Maps a state to what shows.</summary>
    /// <param name="info">The state.</param>
    /// <returns>The visual.</returns>
    public static LcdVisual Map(LcdInfo info)
    {
        int total = Math.Max(0, info.Total), built = Math.Clamp(info.Built, 0, total);
        bool building = total > 0 && built < total && (info.Starting || info.Playing);
        bool partial = info.Playing && building;
        bool dim = info.Starting && !info.Playing;
        double? pie = building && total <= SmallBuildMaxBlocks ? (double)built / total : null;
        bool segments = building && total > SmallBuildMaxBlocks;
        string words = string.Empty;
        if (building) words = string.Create(CultureInfo.InvariantCulture, $"{(info.Playing ? "Plays" : "Builds")} {built}/{total}");
        else if (info.Starting) words = "Starting";
        else if (info.Playing && info.Mode == PlayMode.Pulse) words = "Live";
        return new LcdVisual(dim ? DimmedOpacity : 1, partial, pie, segments, info.Playing && info.Mode == PlayMode.Pulse, info.Recording, words);
    }

    /// <summary>The line of the hint panel for the display: what the state is, the mode, the time and what a mouse does.</summary>
    /// <param name="info">The state.</param>
    /// <param name="visual">What shows.</param>
    /// <param name="time">The time shown.</param>
    /// <returns>One line.</returns>
    public static string Hint(LcdInfo info, LcdVisual visual, string time)
    {
        List<string> parts = [];
        if (visual.Pie is not null || visual.Segments)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"Builds {Math.Clamp(info.Built, 0, info.Total)} of {info.Total} blocks{(info.Playing ? "; plays what is ready" : string.Empty)}"));
        }

        if (info.Recording) parts.Add("MIDI recording");
        parts.Add(info.Mode.ToString());
        parts.Add(time);
        parts.Add("drag to seek, click switches the view");
        return string.Join(" · ", parts);
    }
}
