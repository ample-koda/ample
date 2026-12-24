using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// The curve calls <c>auto(...)</c>, <c>lfo(...)</c>, <c>env(...)</c>, <c>fadein(...)</c> and <c>fadeout(...)</c> with whitespace between the name and the bracket
/// (<c>gain auto (1:-3, 5:-6)</c>): one rule for the build, the parser checks, the migration and the browser twin (<c>web/lib/curve-calls.mjs</c>; shared vectors
/// <c>spec-tests/curve-calls/cases.json</c>). The renderers look for <c>auto(</c>, so before ample 4 the spaced form was no curve: it gave no error and
/// the block played what its parameter does with text that is no number (the default, a number read from the front of the text, or an error, per parameter).
/// From ample 4 (<see cref="AmpleVersions.CurveCallSpaceFrom"/>) a block reads the spaced form as the call without the space: <see cref="Canonical(string)"/>
/// writes it that way, <see cref="AmpleVersions.ForBuild"/> applies it to a block of ample 4 or later. A block of an older song keeps its text, so it sounds as
/// before; <c>curve-calls ample-legacy-v0.3.0</c> in a block keeps that reading in a block of ample 4 (what the migration writes for a block that keeps its old sound).
/// </summary>
public static partial class CurveCalls
{
    /// <summary>The name of the line that keeps the reading of ample 3 in a block.</summary>
    public const string Parameter = "curve-calls";

    /// <summary>The word of the reading of ample 3: a curve call with a space before the bracket is no curve (0.3.0 is the last release that read it so).</summary>
    public const string Legacy = "ample-legacy-v0.3.0";

    /// <summary>Gets the names a curve call can have.</summary>
    public static IReadOnlyList<string> Names { get; } = [.. NoteCatalog.CurveFunctions, .. NoteCatalog.FadeFunctions];

    /// <summary>
    /// The value with a space, a tab or several between a curve name at its start and the bracket taken out (<c>"auto (1:0)"</c> is <c>"auto(1:0)"</c>); a quote
    /// before the name stays, and everything after the bracket is left byte for byte. Any other value comes back as it is.
    /// </summary>
    /// <param name="value">The value as written.</param>
    /// <returns>The value in its canonical form.</returns>
    public static string Canonical(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Match m = Spaced().Match(value);
        return m.Success ? value[..m.Groups["gap"].Index] + value[(m.Groups["gap"].Index + m.Groups["gap"].Length)..] : value;
    }

    /// <summary>Whether the value is a curve call written with whitespace before its bracket.</summary>
    /// <param name="value">The value as written.</param>
    public static bool IsSpaced(string value) => Canonical(value) != value;

    /// <summary>
    /// The word of the last <c>curve-calls</c> line of the block (a block parameter: not one of a section inside it), without comment, white space or one pair of quotes;
    /// null when the block has none. The twin <c>curveCallsValue</c> reads the text of the line the same way (spec-tests/curve-calls/cases.json).
    /// </summary>
    /// <param name="block">The block.</param>
    public static string? Written(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Parameters.LastOrDefault(p => p.Name == Parameter) is { } p ? Word(p.Value) : null;
    }

    /// <summary>The word a curve-calls value holds: no comment, no white space around it, one pair of quotes taken off.</summary>
    /// <param name="value">The value as read from the line.</param>
    public static string Word(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        string text = Comments.WithoutTrailing(value).Trim();
        return text.Length >= 2 && text[0] == '"' && text[^1] == '"' ? text[1..^1].Trim() : text;
    }

    /// <summary>Whether the block says exactly <c>curve-calls ample-legacy-v0.3.0</c> (its last line of that name; another word is the error AMP2119, never the new sound).</summary>
    /// <param name="block">The block.</param>
    public static bool IsLegacy(BlockNode block) => string.Equals(Written(block), Legacy, StringComparison.Ordinal);

    /// <summary>The block as ample 4 reads it when its author takes the new sound: a spaced curve written without its space (a block with the legacy word is as it is).</summary>
    /// <param name="block">The block.</param>
    public static BlockNode NewView(BlockNode block) => IsLegacy(block) ? block : Canonical(block);

    /// <summary>Whether a block reads a spaced curve call as the call: it is of ample 4 or later and does not keep the reading of ample 3.</summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    public static bool Reads(BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        return AmpleVersions.OfBlock(block, songVersion) >= AmpleVersions.CurveCallSpaceFrom && !IsLegacy(block);
    }

    /// <summary>
    /// Whether a parameter or a section option of the block that can take a curve (<see cref="CurveParameters"/>) holds a spaced curve call. A text, a lyric or a file
    /// name that happens to start with a curve name is no curve call.
    /// </summary>
    /// <param name="block">The block.</param>
    public static bool HasSpaced(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Parameters.Any(p => IsSpaced(block.Type, p)) || block.Sections.Any(s => HasSpaced(block.Type, s));
    }

    private static bool IsSpaced(string type, Parameter p) => CurveParameters.IsParameter(type, p.Name) && IsSpaced(p.Value);

    private static bool HasSpaced(string type, SectionNode section) =>
        section.Parameters.Any(p => CurveParameters.IsOption(type, section.Kind, p.Name) && IsSpaced(p.Value)) || section.Sections.Any(s => HasSpaced(type, s));

    /// <summary>The names of the parameters and section options (<c>low.gain</c>) of the block that hold a spaced curve call.</summary>
    /// <param name="block">The block.</param>
    public static IReadOnlyList<string> SpacedNames(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        List<string> names = [.. block.Parameters.Where(p => IsSpaced(block.Type, p)).Select(p => p.Name)];
        IEnumerable<string> Walk(SectionNode s) =>
            s.Parameters.Where(p => CurveParameters.IsOption(block.Type, s.Kind, p.Name) && IsSpaced(p.Value)).Select(p => s.Path + "." + p.Name).Concat(s.Sections.SelectMany(Walk));
        names.AddRange(block.Sections.SelectMany(Walk));
        return [.. names.Distinct(StringComparer.Ordinal)];
    }

    /// <summary>The value of a parameter of a block as a block that reads curve calls from ample 4 reads it: canonical when the parameter can take a curve.</summary>
    /// <param name="block">The block.</param>
    /// <param name="name">The parameter.</param>
    /// <param name="value">The value as written.</param>
    public static string Canonical(BlockNode block, string name, string value)
    {
        ArgumentNullException.ThrowIfNull(block);
        return CurveParameters.IsParameter(block.Type, name) ? Canonical(value) : value;
    }

    /// <summary>
    /// The block as an editor or a check of a song of <paramref name="doc"/> sees it: the block with its spaced curve calls written without the space from ample 4
    /// (<see cref="Reads"/>), else the block as written (an ample 3 song shows what plays: no curve).
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="doc">The song the block belongs to.</param>
    public static BlockNode Seen(BlockNode block, AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(doc);
        return Reads(block, AmpleVersions.Of(doc)) ? Canonical(block) : block;
    }

    /// <summary>
    /// The block with every spaced curve call of its parameters and section options in its canonical form, or the block itself when it has none (a block that keeps the
    /// reading of ample 3 is not changed either).
    /// </summary>
    /// <param name="block">The block.</param>
    public static BlockNode Canonical(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (IsLegacy(block) || !HasSpaced(block)) return block;
        BlockNode copy = block.CopyHeader(CanonicalSections(block.Type, block.Sections));
        copy.Parts.AddRange(block.Parts);
        copy.Flags.AddRange(block.Flags);
        copy.Directives.AddRange(block.Directives);
        copy.Froms.AddRange(block.Froms);
        copy.ControlRefs.AddRange(block.ControlRefs);
        copy.Parameters.AddRange(block.Parameters.Select(p => CurveParameters.IsParameter(block.Type, p.Name) ? p with { Value = Canonical(p.Value) } : p));
        return copy;
    }

    private static List<SectionNode> CanonicalSections(string type, IReadOnlyList<SectionNode> sections)
    {
        List<SectionNode> copies = [];
        foreach (SectionNode s in sections)
        {
            SectionNode copy = new() { Kind = s.Kind, Label = s.Label, Path = s.Path, Line = s.Line, Column = s.Column, CloseLine = s.CloseLine, CloseColumn = s.CloseColumn };
            copy.Parameters.AddRange(s.Parameters.Select(p => CurveParameters.IsOption(type, s.Kind, p.Name) ? p with { Value = Canonical(p.Value) } : p));
            copy.Sections.AddRange(CanonicalSections(type, s.Sections));
            copies.Add(copy);
        }

        return copies;
    }

    /// <summary>
    /// The step from ample 3 (a sound choice): a block that is read as ample 3, has no <c>curve-calls</c> line and holds a spaced curve call gets the line <c>curve-calls
    /// ample-legacy-v0.3.0</c>, so ample 4 reads it as ample 3 did; any other block is left as it is (it sounds the same).
    /// </summary>
    /// <param name="block">The block.</param>
    public static BlockNode KeepLegacy(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Parameters.Any(p => p.Name == Parameter) || !HasSpaced(block)
            ? block
            : AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter(Parameter, Legacy, block.Line)]);
    }

    /// <summary>
    /// Whether a line of the song may hold a curve written with a space before its bracket (a cheap look at the text, before anything is parsed: it can say yes where
    /// the parameter is no curve one, never no where a block has one).
    /// </summary>
    /// <param name="lines">The lines of the song.</param>
    public static bool MayHaveSpaced(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return lines.Any(line => AnySpaced().IsMatch(line));
    }

    [GeneratedRegex("\\b(?:auto|lfo|env|fadein|fadeout)[ \\t]+\\(", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AnySpaced();

    // a curve name at the start of the value (after white space and one quote), then white space on the line, then the bracket
    [GeneratedRegex("^(?:[ \\t]*\"?[ \\t]*)(?:auto|lfo|env|fadein|fadeout)(?<gap>[ \\t]+)\\(", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Spaced();
}
