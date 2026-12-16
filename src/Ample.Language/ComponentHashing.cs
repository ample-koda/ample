using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>What a seal says about a component.</summary>
public enum SealState
{
    /// <summary>The component has no seal: it is a development object; it builds, but nothing about it is trusted or reused.</summary>
    Unsealed,

    /// <summary>The seal matches the component exactly.</summary>
    Valid,

    /// <summary>There is a seal, but the component no longer matches it (it was changed after it was sealed): it counts as unsealed.</summary>
    Invalid,
}

/// <summary>The result of checking a seal.</summary>
/// <param name="State">The state.</param>
/// <param name="Reason">Why the seal is invalid (empty otherwise).</param>
/// <param name="Semantic">The semantic hash of the component as it is now.</param>
/// <param name="Payload">The payload hash of the component as it is now.</param>
public sealed record SealCheck(SealState State, string Reason, string Semantic, string Payload);

/// <summary>
/// The two hashes of a component (plan A9, requirement R-B). The <b>semantic hash</b> covers what changes what the component makes: its canonical id, version, contract (ports, property types, defaults and the attributes that
/// constrain a value), the process, everything the process calls, the capabilities and the migrations. The <b>payload hash</b> covers everything the seal protects: the semantic content and the documentation, the presentation
/// attributes, the declarative UI, the deprecation and the KODA facts. A seal protects the payload; the semantic hash is what a song pins and what decides whether anything that depends on the component must be built again.
/// </summary>
public static partial class ComponentHashing
{
    [GeneratedRegex(@"\s+", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Spaces();

    private static string Collapse(string text) => Spaces().Replace(NotePipeline.StripComments(text), " ").Trim();

    /// <summary>
    /// A line of the process as it goes into the semantic hash. The head of a conditional written without the parentheses around its condition (<c>if
    /// a &gt; 5 {</c>) is read as the head with them (<c>if (a &gt; 5) {</c>), so that the
    /// two ways of writing it are one component; a head that already has them, and every other line, is taken exactly as written, so that no hash or
    /// seal that exists changes (before this the parenthesized form was the
    /// only one a process accepted).
    /// </summary>
    private static string CanonicalProcessLine(string line)
    {
        string code = NotePipeline.StripComments(line).Trim();
        return ConditionSyntax.Parse(code) is { Problem: null, Kind: not ConditionSyntax.HeadKind.Else, Wrapped: false } head ? ConditionSyntax.Format(head) : line;
    }

    private const string SourceMark = "source:";

    /// <summary>
    /// The hash format that new seals are written in. Format 1 left the <c>ample N</c> line of the file out of the semantic text, so changing that line kept a seal valid while the
    /// blocks of the file were read under another version. Format 2 puts the line in (<c>ample=N</c>) and makes the hash of a called component independent of the order
    /// of its siblings. A seal says its format (<c>format 2</c>); a seal without that line is format 1 and is checked by the rules of format 1
    /// (see <see cref="Check(ComponentDefinition, Func{IReadOnlyList{string}})"/>).
    /// </summary>
    public const int CurrentFormat = 2;

    [ThreadStatic]
    private static int formatInUse;

    /// <summary>Gets the hash format that the hashes of this thread are made in (<see cref="CurrentFormat"/> unless a check of an older seal is running).</summary>
    public static int Format => formatInUse == 0 ? CurrentFormat : formatInUse;

    private sealed class FormatScope(int previous) : IDisposable
    {
        public void Dispose() => formatInUse = previous;
    }

    /// <summary>Makes every hash of this thread follow the rules of <paramref name="format"/> until the scope is disposed.</summary>
    /// <param name="format">The hash format.</param>
    /// <returns>The scope.</returns>
    public static IDisposable UseFormat(int format)
    {
        int previous = formatInUse;
        formatInUse = format;
        return new FormatScope(previous);
    }

    private static string Sha(string text) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static string I(int n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>The canonical text of the semantic content of a component.</summary>
    /// <param name="d">The component.</param>
    /// <param name="dependencyHashes">The hashes of the helpers and constants that the process uses (with what they use), from the helper table of the file the component lives in.</param>
    /// <returns>The text that is hashed.</returns>
    public static string SemanticText(ComponentDefinition d, IReadOnlyList<string> dependencyHashes)
    {
        ArgumentNullException.ThrowIfNull(d);
        ArgumentNullException.ThrowIfNull(dependencyHashes);
        StringBuilder sb = new();
        sb.Append("ample-component/").Append(I(Format)).Append('\n');
        sb.Append("id=").Append(d.Id).Append('\n');
        sb.Append("version=").Append(d.Version).Append('\n');
        // the blocks of the file are read under this version, so it changes what the component makes
        if (Format >= 2 && d.AmpleVersion is { } ample) sb.Append("ample=").Append(I(ample)).Append('\n');
        sb.Append("requires=").Append(string.Join(',', d.Requires.Order(StringComparer.Ordinal))).Append('\n');
        foreach (ComponentPort p in d.Inputs) sb.Append("input=").Append(p.Name).Append(':').Append(p.Type.TrimEnd('?')).Append(':').Append(p.Optional ? "optional" : "required").Append(':').Append(p.Fallback ?? string.Empty).Append('\n');
        foreach (ComponentPort p in d.Outputs) sb.Append("output=").Append(p.Name).Append(':').Append(p.Type.TrimEnd('?')).Append('\n');
        foreach (ComponentProperty p in d.Properties)
        {
            sb.Append("property=").Append(p.Name).Append(':').Append(p.Type.TrimEnd('?')).Append(':').Append(Collapse(p.Default ?? string.Empty));
            if (p.IsDynamic) sb.Append(":dynamic");   // the mark is part of the meaning (a process that reads it is dynamic); a component without it keeps its hash
            foreach (ComponentAnnotation a in p.Attributes.Where(a => !ComponentAttributes.Presentation.Contains(a.Name)).OrderBy(a => a.Name, StringComparer.Ordinal)) sb.Append(':').Append(a.Name).Append('(').Append(string.Join(',', a.Args)).Append(')');
            sb.Append('\n');
        }

        // a private property that the music reads is content; the others are metadata and only the payload hash (the seal) sees them
        foreach (ComponentProperty p in ComponentHelper.UsedPrivate(d))
            sb.Append("private-property=").Append(p.Name).Append(':').Append(p.Type.TrimEnd('?')).Append(':').Append(Collapse(p.Default ?? string.Empty))
                .Append(p.IsDynamic ? ":dynamic" : string.Empty).Append('\n');
        string fullBody = string.Join('\n', d.ProcessBody.Select(CanonicalProcessLine));
        sb.Append("process=").Append(Collapse(NotePipeline.BlankObservationStatements(fullBody) ?? fullBody)).Append('\n');
        foreach (string hash in dependencyHashes.Where(h => !h.StartsWith(SourceMark, StringComparison.Ordinal)).Order(StringComparer.Ordinal)) sb.Append("uses=").Append(hash).Append('\n');
        foreach (ComponentMigration m in d.Migrations.OrderBy(m => m.To, StringComparer.Ordinal).ThenBy(m => m.From, StringComparer.Ordinal))
            sb.Append("migrate=").Append(m.From ?? string.Empty).Append("->").Append(m.To).Append(':').Append(m.Impact).Append(':').Append(Collapse(string.Join('\n', m.Body.Select(b => b.Text)))).Append('\n');
        return sb.ToString();
    }

    /// <summary>The semantic hash.</summary>
    /// <param name="d">The component.</param>
    /// <param name="dependencyHashes">The hashes of what the process uses.</param>
    /// <returns>The hash, <c>sha256:</c> and 64 hex digits.</returns>
    public static string Semantic(ComponentDefinition d, IReadOnlyList<string> dependencyHashes) => Sha(SemanticText(d, dependencyHashes));

    /// <summary>The payload hash: the semantic content and everything a seal protects besides.</summary>
    /// <param name="d">The component.</param>
    /// <param name="dependencyHashes">The hashes of what the process uses.</param>
    /// <returns>The hash.</returns>
    public static string Payload(ComponentDefinition d, IReadOnlyList<string> dependencyHashes)
    {
        ArgumentNullException.ThrowIfNull(d);
        StringBuilder sb = new(SemanticText(d, dependencyHashes));
        // the source tier (plan R1.1): observation and assert statements are not music, so they are not in the semantic hash,
        // but a seal must notice them; the lines exist only when there is something to notice,
        // so that every payload hash that existed before stays the same
        string fullBody = string.Join('\n', d.ProcessBody.Select(CanonicalProcessLine));
        foreach (ComponentProperty p in d.PrivateProperties.Except(ComponentHelper.UsedPrivate(d)))
            sb.Append("private-metadata=").Append(p.Name).Append(':').Append(p.Type.TrimEnd('?')).Append(':').Append(Collapse(p.Default ?? string.Empty)).Append('\n');
        if (NotePipeline.BlankObservationStatements(fullBody) is not null) sb.Append("process-source=").Append(Collapse(fullBody)).Append('\n');
        foreach (string source in dependencyHashes.Where(h => h.StartsWith(SourceMark, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
            sb.Append("uses-source=").Append(source[SourceMark.Length..]).Append('\n');
        sb.Append("--- presentation\n");
        sb.Append("current=").Append(d.Current ? "yes" : "no").Append('\n');
        sb.Append("doc=").Append(Collapse(d.Doc is null ? string.Empty : d.Doc.Summary + " " + string.Join(' ', d.Doc.Params.Select(p => p.Name + " " + p.Text)))).Append('\n');
        foreach (ComponentAnnotation a in d.Attributes.OrderBy(a => a.Name, StringComparer.Ordinal)) sb.Append("attribute=").Append(a.Name).Append('(').Append(string.Join(',', a.Args)).Append(")\n");
        foreach (ComponentPort p in d.Inputs.Concat(d.Outputs)) foreach (ComponentAnnotation a in p.Attributes.OrderBy(a => a.Name, StringComparer.Ordinal)) sb.Append("attribute=").Append(p.Name).Append('.').Append(a.Name).Append('(').Append(string.Join(',', a.Args)).Append(")\n");
        foreach (ComponentProperty p in d.Properties)
        {
            foreach (ComponentAnnotation a in p.Attributes.Where(a => ComponentAttributes.Presentation.Contains(a.Name)).OrderBy(a => a.Name, StringComparer.Ordinal)) sb.Append("attribute=").Append(p.Name).Append('.').Append(a.Name).Append('(').Append(string.Join(',', a.Args)).Append(")\n");
            sb.Append("editor=").Append(p.Name).Append(':').Append(p.Editor ?? string.Empty).Append('\n');
            sb.Append("doc=").Append(p.Name).Append(':').Append(Collapse(p.Doc?.Summary ?? string.Empty)).Append('\n');
        }

        sb.Append("ui=").Append(Collapse(d.Ui ?? string.Empty)).Append('\n');
        if (d.Deprecation is { } dep) sb.Append("deprecated=").Append(dep.Message).Append('|').Append(dep.Replacement ?? string.Empty).Append('\n');
        foreach (ComponentMigration m in d.Migrations) sb.Append("migration-message=").Append(m.To).Append(':').Append(m.Message).Append('\n');
        return Sha(sb.ToString());
    }

    /// <summary>Checks the seal of a component against the component as it is (for a component whose dependency hashes do not depend on the hash format).</summary>
    /// <param name="d">The component.</param>
    /// <param name="dependencyHashes">The hashes of what the process uses.</param>
    /// <returns>The state of the seal, and the hashes as they are now.</returns>
    public static SealCheck Check(ComponentDefinition d, IReadOnlyList<string> dependencyHashes)
    {
        ArgumentNullException.ThrowIfNull(dependencyHashes);
        return Check(d, () => dependencyHashes);
    }

    /// <summary>
    /// Checks the seal of a component against the component as it is, by the rules of the format the seal was written in.
    /// A seal of format 1 (no <c>format</c> line) is checked the old way: it stays valid when nothing it covers changed,
    /// and its result says that the <c>ample</c> line of the file is not covered, so that nobody takes it for protected.
    /// The hashes in a result are those of the format that was used,
    /// so a pin in <c>ample.lock</c> that was made from a format 1 hash still matches. Only <see cref="Hashes"/> and a new seal use <see cref="CurrentFormat"/>.
    /// </summary>
    /// <param name="d">The component.</param>
    /// <param name="dependencies">Works out the hashes of what the process uses; called once, inside the format of the seal (the hash of a called component depends on the format).</param>
    /// <returns>The state of the seal, and the hashes as they are now.</returns>
    public static SealCheck Check(ComponentDefinition d, Func<IReadOnlyList<string>> dependencies)
    {
        ArgumentNullException.ThrowIfNull(d);
        ArgumentNullException.ThrowIfNull(dependencies);
        if (d.Seal is null) return Hashes(d, dependencies);
        int format = d.Seal.Format;
        if (format > CurrentFormat)
        {
            SealCheck now = Hashes(d, dependencies);
            string unknown = $"the seal is in hash format {I(format)}, which this AMPLE does not know (it knows up to {I(CurrentFormat)}): use an AMPLE that is as new as the one that sealed it.";
            return now with { State = SealState.Invalid, Reason = unknown };
        }

        using IDisposable scope = UseFormat(format);
        IReadOnlyList<string> dependencyHashes = dependencies();
        string semantic = Semantic(d, dependencyHashes), payload = Payload(d, dependencyHashes);
        if (d.Seal.Semantic != semantic)
        {
            string changed = $"the component changed after it was sealed (semantic hash {Abbreviate(d.Seal.Semantic)} is now {Abbreviate(semantic)});"
                + " a sealed version is immutable: make a new version.";
            if (format < 2) changed += " (This seal is in the old hash format 1, which does not cover the ample line of the file.)";
            return new SealCheck(SealState.Invalid, changed, semantic, payload);
        }

        bool observed = NotePipeline.BlankObservationStatements(string.Join('\n', d.ProcessBody)) is not null || dependencyHashes.Any(h => h.StartsWith(SourceMark, StringComparison.Ordinal));
        string what = observed ? "the documentation, presentation, UI or the logging and assertion statements" : "the documentation, presentation or UI";
        if (d.Seal.Payload != payload)
        {
            string reason = $"{what} changed after it was sealed (payload hash {Abbreviate(d.Seal.Payload)} is now {Abbreviate(payload)}).";
            return new SealCheck(SealState.Invalid, reason, semantic, payload);
        }

        return new SealCheck(SealState.Valid, format < 2 ? LegacyNote : string.Empty, semantic, payload);
    }

    /// <summary>What a valid seal of format 1 says besides: it holds, but it does not cover the ample line.</summary>
    public const string LegacyNote = "sealed in the old hash format 1, which does not cover the ample line of the file: "
        + "a change of that line would not be noticed. Seal it again (ample components seal) to cover it.";

    /// <summary>The hashes of a component in <see cref="CurrentFormat"/>, whatever seal it has (what a new seal is made from, and what an unsealed component is pinned by).</summary>
    /// <param name="d">The component.</param>
    /// <param name="dependencies">Works out the hashes of what the process uses (inside the current format).</param>
    /// <returns>
    /// <see cref="SealState.Unsealed"/> when the component has no seal, and otherwise <see cref="SealState.Valid"/> or <see cref="SealState.Invalid"/>
    /// against the seal as if it were in the current format.
    /// </returns>
    public static SealCheck Hashes(ComponentDefinition d, Func<IReadOnlyList<string>> dependencies)
    {
        ArgumentNullException.ThrowIfNull(d);
        ArgumentNullException.ThrowIfNull(dependencies);
        using IDisposable scope = UseFormat(CurrentFormat);
        IReadOnlyList<string> dependencyHashes = dependencies();
        string semantic = Semantic(d, dependencyHashes), payload = Payload(d, dependencyHashes);
        if (d.Seal is null) return new SealCheck(SealState.Unsealed, string.Empty, semantic, payload);
        bool same = d.Seal.Semantic == semantic && d.Seal.Payload == payload;
        return new SealCheck(same ? SealState.Valid : SealState.Invalid, same ? string.Empty : "the component changed after it was sealed.", semantic, payload);
    }

    /// <summary>The hashes a semantic hash must contain besides the text of a component: for a Notes component those of the helpers its process calls, for an Audio component the processors it uses with the version of their blocks. One function, so that sealing, checking, the catalog and the build all agree.</summary>
    /// <param name="d">The component.</param>
    /// <param name="spec">The language data (the block templates are the processors).</param>
    /// <param name="helpers">The hashes of the helper closure (read only for a Notes component).</param>
    /// <param name="visible">The components an Audio component can call as a processor (their code is part of its hash), or null.</param>
    /// <returns>The dependency hashes.</returns>
    public static IReadOnlyList<string> DependenciesOf(ComponentDefinition d, SpecData spec, Func<IReadOnlyList<string>> helpers, IReadOnlyList<ComponentDefinition>? visible = null)
    {
        ArgumentNullException.ThrowIfNull(d);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(helpers);
        return d.IsAudio ? AudioGraphBuilder.Build(d, spec, new Dictionary<string, string>(StringComparer.Ordinal), 120, visible).Dependencies : helpers();
    }

    /// <summary>Gives the first digits of a hash, for messages.</summary>
    /// <param name="hash">The hash.</param>
    /// <returns>For example <c>3e91c0a2</c>.</returns>
    public static string Abbreviate(string hash) => hash.StartsWith("sha256:", StringComparison.Ordinal) && hash.Length > 15 ? hash[7..15] : hash;

    /// <summary>The seal block as the engine writes it (the text of the lines, with the indent of a body inside a component).</summary>
    /// <param name="payload">The payload hash.</param>
    /// <param name="semantic">The semantic hash.</param>
    /// <param name="signedBy">Who signed, or null.</param>
    /// <param name="key">The public key id, or null.</param>
    /// <param name="signature">The signature, or null.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<string> SealLines(string payload, string semantic, string? signedBy = null, string? key = null, string? signature = null)
    {
        List<string> lines = ["  seal {", "    format " + I(CurrentFormat), "    payload " + payload, "    semantic " + semantic];
        if (signedBy is not null) lines.Add("    signed-by \"" + signedBy.Replace("\"", "'", StringComparison.Ordinal) + "\"");
        if (key is not null) lines.Add("    key " + key);
        if (signature is not null) lines.Add("    signature " + signature);
        lines.Add("  }");
        return lines;
    }
}
