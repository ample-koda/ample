namespace Ample.Serendipity;

/// <summary>Slides: a note that is not struck, but bends the note that sounds to its own pitch (<c>;slide=1</c>).</summary>
public static partial class RollTools
{
    private static readonly HashSet<string> Bending = new(["synth", "sampler", "opl"], StringComparer.Ordinal);

    /// <summary>Whether an instrument bends its notes with a slide. The others leave a slide out.</summary>
    /// <param name="type">The type of the block.</param>
    /// <returns>True when it does.</returns>
    public static bool Slides(string type) => Bending.Contains(type);

    /// <summary>Whether a note is a slide.</summary>
    /// <param name="marks">The marks of the note.</param>
    /// <returns>True when it is.</returns>
    public static bool IsSlide(string marks) => NoteExpressionLane.Get(marks, "slide", 0) == 1;

    /// <summary>Makes slides of the selected notes; when all of them are slides already they are struck again.</summary>
    /// <param name="all">Every note of the clip.</param>
    /// <returns>Every note; without a selection nothing changes, because a clip of slides alone is silent.</returns>
    public static IReadOnlyList<RollPick> Slide(IReadOnlyList<RollPick> all)
    {
        ArgumentNullException.ThrowIfNull(all);
        int slide = all.Where(p => p.Selected).All(p => IsSlide(p.Note.Marks)) ? 0 : 1;
        return
        [
            .. Numbered(all).Select(p => p.Selected ? p with { Note = p.Note with { Marks = NoteExpressionLane.Set(p.Note.Marks, "slide", slide, 0) } } : p),
        ];
    }

    /// <summary>Counts the slides that begin while no note of their voice sounds: nothing is heard of them.</summary>
    /// <param name="all">The notes.</param>
    /// <returns>How many.</returns>
    public static int SilentSlides(IEnumerable<RollItem> all)
    {
        ArgumentNullException.ThrowIfNull(all);
        int silent = 0;
        foreach (IGrouping<string, RollItem> voice in all.GroupBy(n => n.Voice, StringComparer.Ordinal))
        {
            RollItem[] inTime = [.. voice.OrderBy(n => n.Start).ThenBy(n => IsSlide(n.Marks))];
            double sounds = double.NegativeInfinity;   // where what sounds ends; a slide makes it longer
            foreach (RollItem n in inTime)
            {
                if (IsSlide(n.Marks) && sounds < n.Start - 1e-6) silent++;
                else sounds = Math.Max(sounds, n.Start + n.Length);
            }
        }

        return silent;
    }
}
