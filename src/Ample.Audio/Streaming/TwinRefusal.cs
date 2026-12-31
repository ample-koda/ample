namespace Ample.Audio.Streaming;

/// <summary>
/// Why no live twin came of a block. What makes a twin gives null for a block it refuses, since its take plays instead; the reason was lost there. It is kept for the
/// thread that asked, the first one that was said: a later one is of an attempt to go on.
/// </summary>
public static class TwinRefusal
{
    [ThreadStatic]
    private static string? said;

    /// <summary>Says why there is no twin.</summary>
    /// <param name="why">The reason, for a person.</param>
    public static void Say(string why) => said ??= why;

    /// <summary>Takes the reason that was said last on this thread, and forgets it.</summary>
    /// <returns>The reason, without the point at its end, or null.</returns>
    public static string? Take()
    {
        string? why = said?.Trim().TrimEnd('.');
        said = null;
        return string.IsNullOrEmpty(why) ? null : why;
    }

    /// <summary>Makes a twin and tells why when none came.</summary>
    /// <typeparam name="T">What is made.</typeparam>
    /// <param name="make">Makes it, on this thread.</param>
    /// <param name="refused">Gets the reason, when there is one.</param>
    /// <returns>The twin, or null.</returns>
    public static T? Of<T>(Func<T?> make, Action<string> refused)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(make);
        ArgumentNullException.ThrowIfNull(refused);
        said = null;   // what an earlier block said is not of this one
        T? made = make();
        if (Take() is { } why && made is null) refused(why);
        return made;
    }
}
