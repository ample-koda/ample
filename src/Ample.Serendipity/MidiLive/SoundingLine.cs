using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// The composition line (tempo, meter) that a place in seconds is counted with. It is asked at the moment itself: a copy that is renewed while the position is drawn
/// still has the line of the song before, or none, in the first moment that a song plays, and a recording that begins then lands on another bar.
/// </summary>
internal static class SoundingLine
{
    /// <summary>The line of what sounds.</summary>
    /// <param name="live">The line of the song that plays live, or null when none does.</param>
    /// <param name="loaded">Whether a built song is loaded.</param>
    /// <param name="built">The line that song was built with.</param>
    /// <param name="shown">The line of the song that is shown: the one that plays next.</param>
    /// <returns>The line, or null when no song has one.</returns>
    public static ProjectInfo? Of(ProjectInfo? live, bool loaded, ProjectInfo? built, ProjectInfo? shown) => live ?? (loaded ? built : shown ?? built);

    /// <summary>The tempo of a line where it starts.</summary>
    /// <param name="line">The line, or null.</param>
    /// <returns>Beats a minute; 120 without a line.</returns>
    public static double TempoOf(ProjectInfo? line) => line?.Tempo is { } tempo and > 0 ? tempo : 120;
}
