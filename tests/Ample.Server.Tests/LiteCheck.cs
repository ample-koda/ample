using Ample.Language;
using Ample.Server.Lite;

namespace Ample.Server.Tests;

/// <summary>The checks of Remix for one project that nobody gives up, with an allowance of its own.</summary>
internal static class LiteCheck
{
    internal static void Files(string entry, IReadOnlyList<LiteFile> files, LiteLimits limits) =>
        LitePolicy.CheckFiles(entry, files, limits, LiteTrackerAllowance.ForProject(), CancellationToken.None);

    internal static void Song(IReadOnlyDictionary<string, string> texts, AmpleDocument doc, SpecData spec, LiteLimits limits) =>
        LitePolicy.CheckSong(texts, doc, spec, limits, LiteTrackerAllowance.ForProject(), CancellationToken.None);

    internal static void Tracker(string where, string text, LiteLimits limits) =>
        LitePolicy.CheckTracker(where, text, limits, LiteTrackerAllowance.ForProject(), CancellationToken.None);
}
