using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What Koda says by itself, without a model: a title, a few sentences and the details to unfold.</summary>
/// <param name="Title">A short title ("bass is a Bass synth").</param>
/// <param name="Text">What the documentation says, with what the song says about it now.</param>
/// <param name="More">The details (one parameter per line), or an empty text.</param>
public sealed record KodaLocalAnswer(string Title, string Text, string More);

/// <summary>
/// The answer AMPLE can give by itself from the documentation of the block types and the state of the song (a port of <c>explainLocally</c> in <c>web/lib/koda-context.mjs</c>):
/// Koda says this first, without any assistant, and a question after it goes to the model with this answer along. Pure.
/// </summary>
public static partial class KodaExplain
{
    private const int MaxDetails = 6;

    /// <summary>What Koda can say about what the person looks at, or null when that needs a real answer (a piece of code outside any block, nothing open).</summary>
    /// <param name="subject">What is looked at.</param>
    /// <param name="song">The parsed song in view, or null.</param>
    /// <param name="spec">The block types.</param>
    /// <param name="problems">The messages the Error List shows for the song (Z16: Koda counts the same ones); null: those of the parsed song.</param>
    public static KodaLocalAnswer? Local(KodaSubject subject, AmpleDocument? song, SpecData? spec, IReadOnlyList<Diagnostic>? problems = null)
    {
        ArgumentNullException.ThrowIfNull(subject);
        if (subject.Items.Count > 0) return OfItems(subject, song, spec);
        if (song is null) return null;
        if (subject.Block.Length > 0 && song.Blocks.FirstOrDefault(b => b.Name == subject.Block && !b.Skipped) is { } node) return Block(node, song, spec);
        if (subject.Selection.Length > 0)
        {
            BlockNode? around = subject.SelectionStart >= 0 ? BlockAt(song, subject.SelectionStart) : BlockAround(song, subject.Selection);
            if (around is null) return null;
            TemplateSpec? t = Template(spec, around.Type);
            string what = string.IsNullOrWhiteSpace(t?.Description) ? SomeBlock(around.Type) : t!.Description;
            return new KodaLocalAnswer($"This is in {around.Name}", $"{what} The selection is part of the block {around.Name}.", string.Empty);
        }

        IReadOnlyList<(string Label, string Value)> rows = SongSummary.Rows(song, problems ?? song.Diagnostics);
        if (rows.Count == 0) return null;
        string name = song.Project?.Name is { Length: > 0 } n ? n : subject.File;
        string first = string.Join(" ", rows.Skip(1).Take(4).Select(r => $"{r.Label}: {r.Value}."));
        return new KodaLocalAnswer($"The song {name}", first, string.Join("\n", rows.Skip(5).Select(r => $"{r.Label}: {r.Value}")));
    }

    /// <summary>One plain sentence about a block that shows LIVE or TAKE on the board (W45), or empty when it is not in the Fuse playback.</summary>
    /// <param name="kind">The Fuse state of the block, or null.</param>
    /// <param name="why">Why the chain stops at its source (<c>FusePlan.Why</c>), or empty.</param>
    /// <param name="lookAheadMs">The look-ahead of the chain in milliseconds.</param>
    /// <param name="measures">The block whose take this block measures before it plays at its level (a normalize in Pulse), or null.</param>
    /// <returns>The sentence.</returns>
    public static string FuseSentence(FuseKind? kind, string why, double lookAheadMs, string? measures = null)
    {
        if (kind == FuseKind.Rendering && measures is { Length: > 0 })
        {
            return $"Fuse: this block measures its input first (the take of {measures}, built in the background); it plays at 0 dB until then and moves to the measured "
                + "level on a bar line.";
        }

        if (kind is null) return string.Empty;
        string ahead = lookAheadMs > 0 ? $" The live chain looks {lookAheadMs:0} ms ahead." : string.Empty;
        if (kind == FuseKind.Realtime) return "Fuse: this block runs live while you listen, so a changed value is heard at once." + ahead;
        if (kind == FuseKind.Approximation) return "Fuse: this block runs live as an approximation, close to the build but not equal to it." + ahead;
        if (kind == FuseKind.Rendering) return "Fuse: the take of this block is being made; the chain plays when it is ready.";
        if (kind == FuseKind.Stale) return "Fuse: this block plays its take, which is older than the text; the chain is being made again.";
        string reason = why.Length > 0 ? " " + why.TrimEnd().TrimEnd('.') + "." : string.Empty;
        return "Fuse: this block plays from its take, the sound of its last build." + reason + ahead;
    }

    private static KodaLocalAnswer Block(BlockNode node, AmpleDocument song, SpecData? spec)
    {
        TemplateSpec? t = Template(spec, node.Type);
        string title = t?.Title is { Length: > 0 } tt ? tt : node.Type;
        List<string> reads = [.. node.Froms.Where(f => !f.Disabled).Select(f => f.Block).Distinct(StringComparer.Ordinal)];
        List<string> feeds = [.. song.Blocks.Where(b => b.Froms.Any(f => f.Block == node.Name && !f.Disabled)).Select(b => b.Name).Distinct(StringComparer.Ordinal)];
        static string Link(List<string> names, string word) => names.Count == 0 ? string.Empty : $"{word} {string.Join(", ", names)}.";
        string[] lines =
        [
            t?.Description ?? string.Empty,
            Link(reads, "It reads from"),
            Link(feeds, "It feeds"),
            node.Flags.Contains("disabled") ? "It is disabled now, so it makes no sound." : string.Empty,
        ];
        string text = string.Join(" ", lines.Where(l => l.Length > 0));
        IEnumerable<string> details = node.Parameters.GroupBy(p => p.Name).Select(g => g.Last())
            .Select(p => (p, Doc: t is not null && t.ParameterSpecs.TryGetValue(p.Name, out TemplateParameterSpec? ps) ? ps.Documentation ?? string.Empty : string.Empty))
            .Where(x => x.Doc.Length > 0)
            .Take(MaxDetails)
            .Select(x => $"{x.p.Name} ({(x.p.Value.Length > 0 ? Clip(x.p.Value, 60) : "empty")}): {x.Doc}");
        string summary = text.Length > 0 ? text : SomeBlock(node.Type);
        return new KodaLocalAnswer($"{node.Name} is {Grammar.A(title)}", summary, string.Join("\n", details));
    }

    /// <summary>The block whose lines hold the first place where the selected text stands in the song (null when it is outside every block).</summary>
    private static string SomeBlock(string type) => $"{(Grammar.Article(type) == "an" ? "An" : "A")} {type} block.";

    // only for a subject that does not say where its text starts (an older caller): the first place the text stands, which can be another block
    private static BlockNode? BlockAround(AmpleDocument song, string selection)
    {
        int at = song.Text.IndexOf(selection.Trim(), StringComparison.Ordinal);
        if (at < 0) return null;
        int line = song.Text.AsSpan(0, at).Count('\n');
        return song.Blocks.FirstOrDefault(b => !b.Skipped && b.Line <= line && (b.CloseLine < 0 || line <= b.CloseLine));
    }

    private static TemplateSpec? Template(SpecData? spec, string type) => spec is not null && spec.Templates.TryGetValue(type, out TemplateSpec? t) ? t : null;

    private static string Clip(string text, int max) => text.Length > max ? text[..max] + "…" : text;
}
