using System.Collections.Immutable;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>Which end of a loop is dragged.</summary>
public enum TrackerLoopHandle
{
    /// <summary>The first frame.</summary>
    Start,

    /// <summary>The first frame behind it.</summary>
    End,

    /// <summary>Both, keeping the length.</summary>
    Both,
}

/// <summary>The part of a sample that is on screen, and what dragging does to loops and envelope points. The twin of <c>web/lib/tracker-host/wave-model.mjs</c>.</summary>
/// <param name="Frames">The frames of the sample.</param>
/// <param name="Width">The width of the drawing.</param>
/// <param name="First">The first frame shown.</param>
/// <param name="PerPixel">Frames per pixel.</param>
public sealed record TrackerWaveModel(int Frames, double Width, double First, double PerPixel)
{
    /// <summary>The whole sample.</summary>
    /// <param name="frames">Its frames.</param>
    /// <param name="width">The width of the drawing.</param>
    /// <returns>The view.</returns>
    public static TrackerWaveModel Whole(int frames, double width) => new(frames, width, 0, Math.Max(1, frames) / Math.Max(1, width));

    /// <summary>The frame at a place of the drawing.</summary>
    /// <param name="x">The place.</param>
    /// <returns>A whole frame from 0 to the end.</returns>
    public int FrameAt(double x) => (int)Math.Clamp(Math.Floor(First + (x * PerPixel) + 0.5), 0, Frames);

    /// <summary>The place of a frame.</summary>
    /// <param name="frame">The frame.</param>
    /// <returns>The place; outside the drawing when it is not shown.</returns>
    public double XOf(double frame) => (frame - First) / PerPixel;

    /// <summary>Zooms around a place that stays where it is.</summary>
    /// <param name="factor">Below 1 is closer.</param>
    /// <param name="x">The place.</param>
    /// <returns>The view; never wider than the sample, never closer than 16 pixels per frame.</returns>
    public TrackerWaveModel Zoom(double factor, double x)
    {
        double at = First + (x * PerPixel), next = Math.Clamp(PerPixel * factor, 1.0 / 16, Math.Max(1, Frames) / Math.Max(1, Width));
        return (this with { PerPixel = next }).From(at - (x * next));
    }

    /// <summary>Shows a range with some room on both sides.</summary>
    /// <param name="start">Its first frame.</param>
    /// <param name="end">The frame behind it.</param>
    /// <returns>The view.</returns>
    public TrackerWaveModel Show(int start, int end)
    {
        double room = Math.Max(8, (end - start) * 0.1), next = Math.Clamp((end - start + (2 * room)) / Math.Max(1, Width), 1.0 / 16, Math.Max(1, Frames) / Math.Max(1, Width));
        return (this with { PerPixel = next }).From(start - room);
    }

    /// <summary>Scrolls to a frame.</summary>
    /// <param name="first">The first frame to show.</param>
    /// <returns>The view, inside the sample.</returns>
    public TrackerWaveModel From(double first) => this with { First = Math.Clamp(first, 0, Math.Max(0, Frames - (Width * PerPixel))) };

    /// <summary>A loop after one of its ends was dragged: whole frames, the start before the end, inside the sample.</summary>
    /// <param name="start">Its first frame.</param>
    /// <param name="end">The frame behind it.</param>
    /// <param name="handle">What is dragged.</param>
    /// <param name="frame">Where to; for both, where the start goes.</param>
    /// <returns>The loop.</returns>
    public (int Start, int End) Drag(int start, int end, TrackerLoopHandle handle, int frame) => handle switch
    {
        TrackerLoopHandle.Start => (Math.Clamp(frame, 0, Math.Max(0, end - 1)), end),
        TrackerLoopHandle.End => (start, Math.Clamp(frame, Math.Min(start + 1, Frames), Frames)),
        _ => Shift(Math.Clamp(frame, 0, Math.Max(0, Frames - (end - start))) - start, start, end),
    };

    /// <summary>The nearest place where the wave goes through zero; the frame itself when there is none near.</summary>
    /// <param name="data">The sound, its channels next to each other.</param>
    /// <param name="channels">1 or 2; the left one is looked at.</param>
    /// <param name="frame">Where to look.</param>
    /// <param name="within">How far on both sides.</param>
    /// <returns>The first frame of a new side of the wave.</returns>
    public static int SnapToZero(ReadOnlySpan<short> data, int channels, int frame, int within)
    {
        int frames = data.Length / Math.Max(1, channels);
        for (int far = 0; far <= within; far++)
        {
            if (Crosses(data, channels, frames, frame - far)) return frame - far;
            if (Crosses(data, channels, frames, frame + far)) return frame + far;
        }

        return Math.Clamp(frame, 0, frames);
    }

    /// <summary>An envelope after a point was dragged: a tick stays between its neighbours, the first one at 0.</summary>
    /// <param name="points">The points.</param>
    /// <param name="index">The point.</param>
    /// <param name="tick">Where to.</param>
    /// <param name="value">Its value.</param>
    /// <param name="low">The lowest value: 0 for volume, -32 for the others.</param>
    /// <param name="high">The highest: 64 or 32.</param>
    /// <returns>The point where it may stand.</returns>
    public static EnvelopePoint DragPoint(ImmutableArray<EnvelopePoint> points, int index, int tick, int value, int low, int high)
    {
        int from = index == 0 ? 0 : points[index - 1].Tick + 1, to = index == 0 ? 0 : index + 1 < points.Length ? points[index + 1].Tick - 1 : 65535;
        return new EnvelopePoint(Math.Clamp(tick, from, Math.Max(from, to)), Math.Clamp(value, low, high));
    }

    private static (int, int) Shift(int by, int start, int end) => (start + by, end + by);

    // a frame where the sign is another one than before it, or the start
    private static bool Crosses(ReadOnlySpan<short> data, int channels, int frames, int at) =>
        at > 0 && at < frames && data[at * channels] >= 0 != data[(at - 1) * channels] >= 0;
}
