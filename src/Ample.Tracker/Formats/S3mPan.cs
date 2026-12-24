namespace Ample.Tracker.Formats;

/// <summary>The 16 places of an S3M, and the one that a channel has without a place of its own.</summary>
internal static class S3mPan
{
    /// <summary>The pan of a channel by its type.</summary>
    internal static int Default(int type, bool stereo)
    {
        int kind = type & 127;
        return !stereo || kind >= 16 ? 128 : kind >= 8 ? 204 : 51;
    }

    /// <summary>The pan of one of the 16 places.</summary>
    internal static int Place(int n) => (n * 256 + 8) / 15;

    /// <summary>The place next to a pan.</summary>
    internal static int Number(int pan) => (Math.Clamp(pan, 0, 256) * 15 + 128) / 256;

    /// <summary>The pan that a file can say and that is nearest.</summary>
    internal static int Nearest(int pan, int type, bool stereo)
    {
        int own = Default(type, stereo), place = Place(Number(pan));
        return Math.Abs(own - pan) <= Math.Abs(place - pan) ? own : place;
    }
}
