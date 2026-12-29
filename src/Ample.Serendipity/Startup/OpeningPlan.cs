namespace Ample.Serendipity.Startup;

/// <summary>What the start knows about what to open.</summary>
/// <param name="Named">The project the command line names (a picture run, a file of a project), or null.</param>
/// <param name="FileToOpen">Whether the Studio was started with a file: no question then.</param>
/// <param name="Remembers">Whether this run knows the projects of the person (not a picture run or a UI test).</param>
/// <param name="ReopenLast">The setting "Always reopen the last project".</param>
/// <param name="Last">The project of the last time, or empty.</param>
/// <param name="FirstSong">The folder of the first song project.</param>
internal sealed record OpeningFacts(string? Named, bool FileToOpen, bool Remembers, bool ReopenLast, string Last, string FirstSong);

/// <summary>What the start does: opens a project, or lets the person choose one.</summary>
/// <param name="Folder">The project to open; null: the chooser.</param>
internal sealed record OpeningPlan(string? Folder)
{
    /// <summary>Gets a value indicating whether the person chooses.</summary>
    internal bool Asks => Folder is null;

    /// <summary>Works out what the start does. A project of the last time that is gone is never opened: that would make an empty project in its place.</summary>
    /// <param name="facts">What is known.</param>
    /// <param name="exists">Whether a folder is there.</param>
    /// <returns>The plan.</returns>
    internal static OpeningPlan Of(OpeningFacts facts, Func<string, bool> exists)
    {
        if (facts.Named is { } named) return new(named);
        if (!facts.Remembers) return new(facts.FirstSong);
        if (facts.ReopenLast && facts.Last.Length == 0) return new(facts.FirstSong);   // nothing was open: as always
        if (facts.ReopenLast && exists(facts.Last)) return new(facts.Last);
        return new(facts.FileToOpen ? facts.FirstSong : null);
    }
}
