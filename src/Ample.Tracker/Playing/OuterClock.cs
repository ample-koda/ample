using System.Collections.Immutable;

namespace Ample.Tracker.Playing;

/// <summary>
/// The tempo of the song around a module when it changes later. The engine counts its ticks at one tempo (<see cref="TickClock"/>), and this says at which frame each of them is
/// played, so a tick is longer where the song is slower and nothing is lost over a long song. With <see cref="TrackerTicks.OpenMpt"/> a tick is cut at that one tempo, before it
/// comes here: the module loses the same share everywhere, in a ramp too. Whole numbers only: C# and JavaScript give the same frames.
/// </summary>
internal sealed class OuterClock
{
    /// <summary>The longest stretch between two points, in frames: products stay below 2^53.</summary>
    internal const long Longest = 1L << 26;

    private readonly ImmutableArray<TrackerTempoPoint> points;

    internal OuterClock(ImmutableArray<TrackerTempoPoint> points) => this.points = points.IsDefault ? [] : points;

    /// <summary>Whether there is a map at all.</summary>
    internal bool Runs => points.Length > 0;

    /// <summary>The frames of the steady clock up to the next tick; part of the state only when there is a map.</summary>
    internal long Steady { get; set; }

    /// <summary>Whether points can be a map; no points are no map.</summary>
    internal static bool IsPossible(ImmutableArray<TrackerTempoPoint> points)
    {
        if (points.IsDefaultOrEmpty) return true;
        if (points.Length < 2 || points[0].Steady > 0) return false;
        for (int i = 1; i < points.Length; i++)
        {
            long steady = points[i].Steady - points[i - 1].Steady, frames = points[i].Frame - points[i - 1].Frame;
            if (steady < 1 || frames < 1 || steady > Longest || frames > Longest) return false;
        }

        return true;
    }

    /// <summary>The frames of a tick that has so many at one tempo and starts at a frame.</summary>
    internal int Next(int frames, long frame)
    {
        if (!Runs) return frames;
        Steady += frames;
        return (int)Math.Clamp(At(Steady) - frame, 1, 1L << 30);
    }

    /// <summary>How much faster than at the start the song is at a frame: 1 at the first tempo, 2 at twice that tempo. For a pitch that goes along with the tempo.</summary>
    internal double RatioAt(long frame)
    {
        if (!Runs) return 1;
        int low = 0, high = points.Length - 2;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (points[middle].Frame <= frame) low = middle;
            else high = middle - 1;
        }

        return (double)(points[low + 1].Steady - points[low].Steady) / (points[low + 1].Frame - points[low].Frame);
    }

    /// <summary>The frame where a frame of the steady clock is played.</summary>
    internal long At(long steady)
    {
        int low = 0, high = points.Length - 2;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (points[middle].Steady <= steady) low = middle;
            else high = middle - 1;
        }

        long wide = points[low + 1].Steady - points[low].Steady, frames = points[low + 1].Frame - points[low].Frame;
        long past = steady - points[low].Steady, whole = past / wide;
        return points[low].Frame + (whole * frames) + ((past - (whole * wide)) * frames / wide);
    }
}
