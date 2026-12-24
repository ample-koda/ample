namespace Ample.Serendipity;

/// <summary>
/// Tells when something counts as playing while its clock stands still (issue 14): then the screen may not say "Playing". Pure: the place and the time go in.
/// </summary>
public sealed class StallWatch
{
    /// <summary>How long the clock may stand still: a jump, a device that wakes up and a take that is read ahead are shorter.</summary>
    public const double LimitSeconds = 1;

    private double place = double.NaN;
    private double since;
    private bool told;

    /// <summary>Looks at the clock.</summary>
    /// <param name="playing">Whether the playback counts as playing (a pause and a stop do not).</param>
    /// <param name="positionSeconds">Its place.</param>
    /// <param name="nowSeconds">The time of a clock that only goes on.</param>
    /// <returns>True once, when the place did not change for <see cref="LimitSeconds"/>.</returns>
    public bool Stands(bool playing, double positionSeconds, double nowSeconds)
    {
        if (!playing || positionSeconds != place)
        {
            place = playing ? positionSeconds : double.NaN;
            since = nowSeconds;
            told = false;
            return false;
        }

        if (told || nowSeconds - since < LimitSeconds) return false;
        told = true;
        return true;
    }
}
