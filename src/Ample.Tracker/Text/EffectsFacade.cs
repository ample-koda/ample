using Ample.Tracker.Text;

namespace Ample.Tracker;

public static partial class TrackerEffects
{
    private static readonly IReadOnlyList<TrackerEffectInfo>[] All =
        [.. Enum.GetValues<TrackerFormat>().Select(f => (IReadOnlyList<TrackerEffectInfo>)EffectHelp.For(f))];

    public static partial IReadOnlyList<TrackerEffectInfo> For(TrackerFormat format) => All[(int)format];
}
