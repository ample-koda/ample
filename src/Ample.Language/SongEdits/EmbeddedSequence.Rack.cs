using System.Globalization;

namespace Ample.Language;

/// <summary>
/// The first channel rack of a song, as one edit: a block with a kick, a clap, a hat and a snare, all of its steps empty, connected to the mixer. A sequence plays files, and a new
/// project has none; so the rack is a <c>drums</c> block with the built-in kit, which sounds in every project. A rack made of the person's own files (<c>samples</c>) is a
/// <c>sequencer</c> that is kept in the song.
/// </summary>
public static partial class EmbeddedSequence
{
    // the voices of a new rack, in the order of the rows
    private static readonly string[] RackVoices = ["kick", "clap", "hat", "snare"];

    private static IEnumerable<KeyValuePair<string, SongEditRule>> RackRules =>
    [
        new("kept.new-rack", (text, op, ctx) => NewRack(
            text,
            ctx,
            new RackPlan(op.TextOrNull("name"), op.WholeOrNull("bars") ?? 4, op.FlagOrNull("connect") ?? true)
            {
                Samples = [.. op.Objects("samples").Select(s => (s.Text("name"), s.Text("file")))],
                Place = op.WholeOrNull("x") is { } x && op.WholeOrNull("y") is { } y ? (x, y) : null,
            })),
    ];

    /// <summary>Adds a channel rack to a song: see the class.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="plan">What the rack is called, how long it plays and what it plays.</param>
    /// <returns>The result; the new block is chosen. A rack that finds no free input of a mixer is made all the same, and the summary says that it is not connected.</returns>
    public static SongEditResult NewRack(string text, SongEditContext context, RackPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        EditSteps steps = new(text, context);
        if (plan.Bars is < 1 or > ClipEdits.LastBar) return SongEditResult.Refuse($"A rack plays 1 to {ClipEdits.LastBar} bars.");
        if (plan.Name is { } wished && (wished.Trim().Length == 0 || wished.Any(char.IsControl))) return SongEditResult.Refuse("The rack needs a name.");
        if (steps.Doc.Project is null && steps.Doc.Blocks.Count == 0) return SongEditResult.Refuse("There is no song here to put a rack in.");
        string type = plan.Samples.Count > 0 ? "sequencer" : "drums", name = LineEdits.FreshName(steps.Doc, plan.Name?.Trim() ?? type);
        string bars = plan.Bars.ToString(CultureInfo.InvariantCulture);
        List<string> lines = [$"{type} {Edits.Quote(name)} at 1 for {bars} {{"];
        if (plan.Samples.Count > 0)
        {
            string sequence = "sequencer 1\n";
            foreach ((string channel, string file) in plan.Samples)
            {
                SongEditResult made = SequenceEdits.AddChannel(sequence, channel, "drum", [("sample", file)], fromFile: true);
                if (!made.Ok) return made;
                sequence = made.Text!;
            }

            sequence = sequence.TrimEnd() + "\npattern a bars=1\nplaylist\n  clip a track=1 at=1 for=" + bars + "\n";
            lines.AddRange(AsPart(sequence, 2));
        }
        else
        {
            // song-clock-ok: the empty pattern of a new channel, which begins in bar 1
            int count = DrumPatternBlock.StepsPerBar(new BlockNode { Type = type, Name = name }, steps.Doc.Project?.BeatsPerBar ?? 4);
            string empty = new('.', count);
            lines.AddRange(["  kit ample-circuit", "  pattern " + string.Join(' ', RackVoices.Select(v => v + ":" + empty))]);
        }

        lines.Add("}");
        steps.Do(d => Edits.InsertBlocks(d, string.Join('\n', lines)));
        if (plan.Place is { } place) steps.Do(d => Edits.SetLayout(d, name, place.X, place.Y));
        SongEditResult added = steps.Result(SongSelection.Block(name));
        return added.Ok && plan.Connect ? RouteEdits.Auto(added.Text!, context, name, optional: true) : added;
    }
}

/// <summary>What a new channel rack is.</summary>
/// <param name="Name">The name of the block, or null for the name of its type; a name that is taken gets a number.</param>
/// <param name="Bars">How many bars it plays, from bar 1.</param>
/// <param name="Connect">Whether it is connected to the mixer.</param>
public sealed record RackPlan(string? Name = null, int Bars = 4, bool Connect = true)
{
    /// <summary>Gets the files of its channels with their names; none for the built-in kit.</summary>
    public IReadOnlyList<(string Name, string File)> Samples { get; init; } = [];

    /// <summary>Gets the place of its card on the board, or null.</summary>
    public (int X, int Y)? Place { get; init; }
}
