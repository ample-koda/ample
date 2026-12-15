using System.Globalization;
using Ample.Audio.Voice;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The operators of an FM synth block as a graph: which are heard, which modulates which, where the feedback goes, and a row per operator for drawing.</summary>
/// <param name="Operators">The operator numbers, ascending.</param>
/// <param name="Carriers">The operators that are heard.</param>
/// <param name="Links">The modulations: from, to.</param>
/// <param name="Feedback">The operator whose output feeds back, or 0.</param>
/// <param name="Algorithm">The number of the algorithm, or 0 when the links are written one by one.</param>
public sealed record FmGraph(IReadOnlyList<int> Operators, IReadOnlyList<int> Carriers, IReadOnlyList<(int From, int To)> Links, int Feedback, int Algorithm)
{
    /// <summary>Gets the section path of each link (<c>link1</c>); empty strings for the links of an algorithm.</summary>
    public IReadOnlyList<string> LinkPaths { get; init; } = [];

    /// <summary>Gets the index text of each link, as written (empty when not written).</summary>
    public IReadOnlyList<string> LinkIndex { get; init; } = [];

    /// <summary>Gets the written feedback of each operator that has one.</summary>
    public IReadOnlyDictionary<int, string> FeedbackText { get; init; } = new Dictionary<int, string>();

    /// <summary>Gets a value indicating whether the block has operators at all.</summary>
    public bool Any => Operators.Count > 0;

    /// <summary>
    /// Reads the graph of a block as the engine resolves it: the carriers are the operators that are heard (an output and a level above 0, so an <c>output</c> written on an operator
    /// counts), and the links of an <c>algorithm</c> are followed by the <c>link</c> sections, as the audio adds both. A block the engine cannot read is drawn from its text.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="specs">The sections of the synth template.</param>
    /// <returns>The graph (empty without operators).</returns>
    public static FmGraph Of(BlockNode block, IReadOnlyList<SectionSpec> specs)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(specs);
        FmGraph text = Of(block);
        FmSpec? fm;
        try
        {
            fm = SynthPatchReader.Read(block.Name, block.Sections, specs, 44100, 0, out _, Ample.Audio.Engine.SampleMath.Legacy).Fm;   // legacy: the window draws the FM routing, never a sample
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return text;
        }

        if (fm is null) return text;
        List<int> carriers = [.. Enumerable.Range(1, fm.Operators.Count).Where(n => fm.Operators[n - 1].Output > 0 && fm.Operators[n - 1].Level > 0)];
        FmGraph result = text with { Carriers = carriers };
        if (text.Algorithm == 0) return result;

        // the link sections come on top of the algorithm
        string Value(SectionNode s, string name) => s.Parameters.LastOrDefault(x => x.Name == name)?.Value.Trim() ?? string.Empty;
        int Int(string t) => int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out int v) ? v : 0;
        List<SectionNode> extra = [.. block.Sections.Where(s => s.Kind == "link" && Int(Value(s, "from")) > 0 && Int(Value(s, "to")) > 0)];
        return result with
        {
            Links = [.. text.Links, .. extra.Select(s => (Int(Value(s, "from")), Int(Value(s, "to"))))],
            LinkPaths = [.. text.LinkPaths, .. extra.Select(s => s.Path)],
            LinkIndex = [.. text.LinkIndex, .. extra.Select(s => Value(s, "index"))],
        };
    }

    /// <summary>Reads the graph of a block from its text: an <c>algorithm</c> section gives the DX7 scheme, otherwise the <c>link</c> sections do.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The graph (empty without operators).</returns>
    public static FmGraph Of(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        string Value(SectionNode s, string name) => s.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim() ?? string.Empty;
        int Int(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int v) ? v : 0;
        List<int> ops = [.. block.Sections.Where(s => s.Kind == "op").Select(s => Int(s.Label ?? string.Empty)).Where(n => n > 0).Distinct().Order()];
        Dictionary<int, string> feedback = [];
        foreach (SectionNode op in block.Sections.Where(s => s.Kind == "op"))
        {
            if (Value(op, "feedback") is { Length: > 0 } fb && Int(op.Label ?? string.Empty) is > 0 and int n) feedback[n] = fb;
        }

        if (block.Sections.FirstOrDefault(s => s.Kind == "algorithm") is { } a && Int(Value(a, "number")) is >= 1 and <= 32 and int number)
        {
            DxAlgorithm dx = DxAlgorithm.All[number - 1];
            string index = Value(a, "index");
            return new FmGraph([.. Enumerable.Range(1, DxAlgorithm.Operators)], dx.Carriers, dx.Links, dx.FeedbackFrom, number)
            {
                LinkPaths = [.. dx.Links.Select(_ => string.Empty)],
                LinkIndex = [.. dx.Links.Select(_ => index)],
                FeedbackText = feedback,
            };
        }

        List<SectionNode> linkSections = [.. block.Sections.Where(s => s.Kind == "link" && Int(Value(s, "from")) > 0 && Int(Value(s, "to")) > 0)];
        List<(int, int)> links = [.. linkSections.Select(s => (Int(Value(s, "from")), Int(Value(s, "to"))))];
        foreach ((int f, int t) in links) { if (!ops.Contains(f)) ops.Add(f); if (!ops.Contains(t)) ops.Add(t); }
        ops.Sort();
        return new FmGraph(ops, [.. ops.Where(o => links.All(l => l.Item1 != o || l.Item2 == o))], links, 0, 0)
        {
            LinkPaths = [.. linkSections.Select(l => l.Path)],
            LinkIndex = [.. linkSections.Select(l => Value(l, "index"))],
            FeedbackText = feedback,
        };
    }

    /// <summary>The row of each operator: 0 for a carrier, one more for each step of modulators above it. Loops are cut.</summary>
    /// <returns>The row by operator.</returns>
    public IReadOnlyDictionary<int, int> Rows()
    {
        Dictionary<int, int> rows = Operators.ToDictionary(o => o, _ => 0);
        for (int pass = 0; pass < Operators.Count; pass++)
        {
            foreach ((int from, int to) in Links)
            {
                if (from != to && rows[from] < rows[to] + 1 && rows[to] + 1 <= Operators.Count) rows[from] = rows[to] + 1;
            }
        }

        return rows;
    }
}
