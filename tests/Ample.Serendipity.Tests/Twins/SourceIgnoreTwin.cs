using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>"Ignore this here", the hidden problems and the output of the command line, twin of web/lib/source-ignore.mjs.</summary>
public sealed class SourceIgnoreTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "source-ignore";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["ignoreHere"] = a => SourceDiagnostics.SuppressHere(a.Word("text"), a.Whole("line"), a.Words("codes")),
        ["key"] = a => SourceDiagnostics.IgnoreKey(Problem(a!["problem"]), a.Word("text")),
        ["output"] = a => SourceDiagnostics.CheckOutput(a.Word("file"), a.Items("problems", Problem)),
    };

    private static Diagnostic Problem(JsonNode? p) => new(
        p.Word("code"),
        p.Word("severity") switch { "error" => Severity.Error, "warning" => Severity.Warning, _ => Severity.Info },
        p.Whole("line"),
        p.Whole("col"),
        p.Whole("col"),
        p.Word("message"),
        string.Empty,
        null,
        null);
}
