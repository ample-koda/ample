using System.Globalization;

namespace Ample.Serendipity;

/// <summary>What the transport knows about the playback, for the display (owner pick, 2026-12-08).</summary>
/// <param name="Mode">The play mode.</param>
/// <param name="Starting">Whether it is starting or building before anything plays.</param>
/// <param name="Playing">Whether sound plays.</param>
/// <param name="Total">How many blocks the song has (0 when not known).</param>
/// <param name="Built">How many of them are built or live.</param>
/// <param name="Recording">Whether a MIDI recording is active.</param>
/// <param name="Behind">Whether a live branch missed its reader a moment ago (the PC is too slow for it: <see cref="BehindLight"/>).</param>
/// <param name="OnlyMeasures">Whether every block not built yet is a block that measures its input in Pulse (a normalize: it cannot play live, its take is
/// only measured): the digits show live, the count stays (owner, 2026-12-17).</param>
public readonly record struct LcdInfo(PlayMode Mode, bool Starting, bool Playing, int Total, int Built, bool Recording, bool Behind = false, bool OnlyMeasures = false);

/// <summary>What the display shows for it.</summary>
/// <param name="DigitsOpacity">The opacity of the time digits.</param>
/// <param name="DigitsAmber">Whether the digits are amber (it plays, but not every block is built).</param>
/// <param name="Pie">The fill (0..1) of the pie in the top-right corner, or null for no pie.</param>
/// <param name="Segments">Whether one segment per block shows under the time.</param>
/// <param name="LiveDot">Whether the green dot of Pulse shows left of the time.</param>
/// <param name="RecordDot">Whether the red dot of a MIDI recording shows in the bottom-right corner.</param>
/// <param name="Words">The state in words for the sub line (empty when nothing is to be said).</param>
/// <param name="DigitsRed">Whether the digits are red (a live branch is behind: the PC is too slow for the live tree; owner, 2026-12-17).</param>
public readonly record struct LcdVisual(double DigitsOpacity, bool DigitsAmber, double? Pie, bool Segments, bool LiveDot, bool RecordDot, string Words, bool DigitsRed = false)
{
    /// <summary>Gets the visual of a state with nothing to show.</summary>
    public static LcdVisual Plain { get; } = new(1, false, null, false, false, false, string.Empty);
}

/// <summary>Whether the live tree is behind: the misses of its rings grew in the last <see cref="Hold"/> (a stutter is short, so the red stays long enough to be seen).</summary>
public sealed class BehindLight
{
    /// <summary>How long the red stays after the last miss.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(2);

    private long seen = -1;
    private TimeSpan lastMiss = TimeSpan.MinValue;

    /// <summary>Takes the count of misses now and says whether the display is red.</summary>
    /// <param name="misses">The misses of the rings so far (<c>FuseWorkers.Misses</c>).</param>
    /// <param name="now">The time now (any clock that only goes forward).</param>
    /// <returns>True while a miss was seen less than <see cref="Hold"/> ago.</returns>
    public bool Update(long misses, TimeSpan now)
    {
        if (seen >= 0 && misses > seen) lastMiss = now;   // the first count is where it starts, not a miss: the counts of earlier playbacks are in it
        seen = misses;
        return lastMiss != TimeSpan.MinValue && now - lastMiss < Hold;
    }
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
        bool asLiveAsItGets = partial && info.Mode == PlayMode.Pulse && info.OnlyMeasures;   // no amber: the rest plays live, a normalize still measures
        return new LcdVisual(dim ? DimmedOpacity : 1, partial && !asLiveAsItGets, pie, segments, info.Playing && info.Mode == PlayMode.Pulse, info.Recording, words, info.Playing && info.Behind);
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

        if (info.Playing && info.Mode == PlayMode.Pulse && info.OnlyMeasures && info.Built < info.Total) parts.Add("Live; a normalize still measures its input");
        if (visual.DigitsRed) parts.Add("Behind: the PC is too slow for the live tree");
        if (info.Recording) parts.Add("MIDI recording");
        parts.Add(info.Mode.ToString());
        parts.Add(time);
        parts.Add("drag to seek, click switches the view");
        return string.Join(" · ", parts);
    }
}
