using System.Globalization;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>A line of a song, or an input of a mixer, as the views of many lines see it.</summary>
/// <param name="Group">The title of the group of the song it is in, or null.</param>
/// <param name="Number">Its number, from 1: the place of a line, the input of a mixer.</param>
public readonly record struct ManyLine(string? Group, int Number);

/// <summary>What opens and closes together: a group of the song, or a block of lines without one.</summary>
/// <param name="Title">The title of the group, or the numbers of the block ("17–32").</param>
/// <param name="Block">Whether it is a block of lines without a group.</param>
/// <param name="Lines">The places of its lines in the list that was asked.</param>
public sealed record ManyPart(string Title, bool Block, IReadOnlyList<int> Lines);

/// <summary>A small clip on the bar of a closed group.</summary>
/// <param name="Band">The band, 0 at the top.</param>
/// <param name="Start">The first bar.</param>
/// <param name="Length">The length in bars.</param>
public readonly record struct BandClip(int Band, double Start, double Length);

/// <summary>
/// A song with many lines: when they fold, which groups there are, what stays in view and the small clips of a closed group. For the Playlist and the mixer. The twin of
/// web/lib/many-lines.mjs; both are held to spec-tests/twins/many-lines.json. It is a matter of the view: the song and its sound stay as they are.
/// </summary>
public static class ManyLines
{
    /// <summary>The lines in a block of lines without a group.</summary>
    public const int BlockSize = 16;

    /// <summary>The bands of small clips on the bar of a closed group.</summary>
    public const int Bands = 4;

    /// <summary>Raised when the choice of the open project changed.</summary>
    public static event Action? Changed;

    /// <summary>Gets the choices with their words and what they do, the default first.</summary>
    public static IReadOnlyList<(string Value, string Label, string Tip)> Choices { get; } =
    [
        (ProjectManyLines.Auto, "Automatic", "A song with many lines opens with its groups closed. Lines without a group stand in blocks of 16."),
        (ProjectManyLines.Open, "All open", "Every line is in view."),
        (ProjectManyLines.Sounding, "Only what sounds", "The lines that have a clip at the playhead are in view."),
    ];

    /// <summary>Gets the choice of the open project.</summary>
    public static string Choice { get; private set; } = ProjectManyLines.Auto;

    /// <summary>Gets from how many lines on the open project folds them.</summary>
    public static int From { get; private set; } = ProjectManyLines.DefaultFrom;

    /// <summary>Takes the choice of the project that is open.</summary>
    /// <param name="choice">The choice; null for the default.</param>
    /// <param name="from">From how many lines on; null for the default.</param>
    public static void Use(string? choice, int? from)
    {
        string known = ProjectManyLines.Known(choice);
        int number = ProjectManyLines.KnownFrom(from);
        if (known == Choice && number == From) return;
        (Choice, From) = (known, number);
        Changed?.Invoke();
    }

    /// <summary>Whether the lines of a song are folded.</summary>
    /// <param name="choice">The choice of the project.</param>
    /// <param name="count">The number of lines.</param>
    /// <param name="from">From how many lines on.</param>
    /// <returns>True when the groups begin closed and lines without a group stand in blocks.</returns>
    public static bool Folds(string choice, int count, int from) => choice == ProjectManyLines.Auto && count >= from;

    /// <summary>The groups and blocks of a list of lines, in the order of their first line. A block holds the lines whose numbers are in the same sixteen.</summary>
    /// <param name="lines">The lines.</param>
    /// <returns>The parts; every line is in one of them.</returns>
    public static IReadOnlyList<ManyPart> Parts(IReadOnlyList<ManyLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        List<(string? Group, int Block, List<int> Lines)> parts = [];
        Dictionary<(string?, int), int> places = [];
        for (int i = 0; i < lines.Count; i++)
        {
            (string? group, int number) = lines[i];
            (string?, int) key = (group, group is null ? (Math.Max(1, number) - 1) / BlockSize : 0);
            if (!places.TryGetValue(key, out int at))
            {
                places[key] = at = parts.Count;
                parts.Add((key.Item1, key.Item2, []));
            }

            parts[at].Lines.Add(i);
        }

        return [.. parts.Select(p => new ManyPart(p.Group ?? Numbers(p.Block, p.Lines.Max(i => lines[i].Number)), p.Group is null, p.Lines))];
    }

    // "17–32", or up to the last line there is; one line on its own has one number
    private static string Numbers(int block, int last)
    {
        int first = (block * BlockSize) + 1;
        return last <= first ? first.ToString(CultureInfo.InvariantCulture) : string.Create(CultureInfo.InvariantCulture, $"{first}–{last}");
    }

    /// <summary>Whether a line is in view.</summary>
    /// <param name="folds">Whether the lines are folded.</param>
    /// <param name="open">Whether its group is open.</param>
    /// <param name="kept">Whether it is the chosen line or a soloed one.</param>
    /// <param name="only">What a search or "only what sounds" says about it; null when there is neither.</param>
    /// <returns>True when it is.</returns>
    public static bool Shows(bool folds, bool open, bool kept, bool? only) => only ?? (open || (folds && kept));

    /// <summary>Whether a line is found by what was typed: every word is in its name or in the name of one of its blocks.</summary>
    /// <param name="search">What was typed.</param>
    /// <param name="names">The names.</param>
    /// <returns>True when it is; also for an empty search.</returns>
    public static bool Matches(string search, IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(search);
        List<string> all = [.. names];
        return search.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word => all.Exists(n => n.Contains(word, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Whether one of the clips of a line is at a bar.</summary>
    /// <param name="clips">The clips.</param>
    /// <param name="bar">The bar, with a fraction (1 is the start of the song).</param>
    /// <returns>True when one is.</returns>
    public static bool Sounds(IEnumerable<(double Start, double Length)> clips, double bar) => clips.Any(c => bar >= c.Start && bar < c.Start + c.Length);

    /// <summary>The small clips of a closed group: its lines share a few bands from the top to the bottom, and clips that touch in a band are one.</summary>
    /// <param name="lines">The clips of each line.</param>
    /// <param name="bands">The most bands there is room for.</param>
    /// <returns>The clips, by band and bar.</returns>
    public static IReadOnlyList<BandClip> Small(IReadOnlyList<IReadOnlyList<(double Start, double Length)>> lines, int bands = Bands)
    {
        ArgumentNullException.ThrowIfNull(lines);
        List<BandClip> made = [];
        int rows = Math.Min(bands, lines.Count);
        for (int band = 0; band < rows; band++)
        {
            BandClip? now = null;
            foreach ((double start, double length) in lines.Where((_, i) => i * rows / lines.Count == band).SelectMany(l => l).Where(c => c.Length > 0).OrderBy(c => c.Start))
            {
                if (now is { } run && start <= run.Start + run.Length)
                {
                    now = run with { Length = Math.Max(run.Length, start + length - run.Start) };
                    continue;
                }

                if (now is { } done) made.Add(done);
                now = new BandClip(band, start, length);
            }

            if (now is { } last) made.Add(last);
        }

        return made;
    }
}

/// <summary>Which groups of a view are open. While the lines are folded a group is closed until it is opened; otherwise it is open until it is closed.</summary>
internal sealed class FoldState
{
    private readonly HashSet<string> opened = new(StringComparer.Ordinal), closed = new(StringComparer.Ordinal);

    /// <summary>Gets or sets a value indicating whether the lines are folded.</summary>
    public bool Folds { get; set; }

    /// <summary>Whether a group is open.</summary>
    /// <param name="title">The group.</param>
    /// <returns>True when it is.</returns>
    public bool IsOpen(string title) => Folds ? opened.Contains(title) : !closed.Contains(title);

    /// <summary>Opens or closes a group.</summary>
    /// <param name="title">The group.</param>
    /// <param name="open">True to open it.</param>
    public void Set(string title, bool open)
    {
        if (Folds == open) (Folds ? opened : closed).Add(title);
        else (Folds ? opened : closed).Remove(title);
    }

    /// <summary>Opens every group, or closes them all.</summary>
    /// <param name="titles">The groups.</param>
    /// <param name="open">True to open them.</param>
    public void SetAll(IEnumerable<string> titles, bool open)
    {
        foreach (string title in titles.ToList()) Set(title, open);
    }
}
