using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The speech panel, twin of web/lib/speech-defaults.mjs, string-literal.mjs and flite-phones.mjs.</summary>
public sealed class SpeechTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "speech";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["isQuoted"] = a => SpeechModel.IsQuoted(a.Text("raw")),
        ["unquote"] = a => SpeechModel.Unquote(a.Text("raw")),
        ["quote"] = a => SpeechModel.Quote(a.Text("text")),
        ["ranges"] = _ => TwinVectors.Map(SpeechModel.FliteWordsRange, r => new JsonArray(r.Low, r.High)),
        ["phonemes"] = _ => TwinVectors.List(SpeechModel.FlitePhonemes, p => p),
        ["fliteProblem"] = a => SpeechModel.FliteProblem(a.Text("phonemes")),
        ["voiceChanges"] = a => Written(SpeechModel.VoiceChanges(a.Word("key"), a.Fields("written"), a.Flag("phonemes"), a.Word("draft"))),
        ["modeChanges"] = a => Written(SpeechModel.ModeChanges(a.Word("mode"), a.Flag("phonemes"), a.Word("draft"))),
        ["fieldChanges"] = a => Written(SpeechModel.FieldChanges(a.Flag("phonemes"), a.Word("value"))),
    };

    // the Studio takes a line away with an empty value
    private static JsonArray Written(IReadOnlyList<(string Name, string Value)> items) =>
        TwinVectors.List(items, i => new JsonObject { ["name"] = i.Name, ["value"] = i.Value.Length == 0 ? null : i.Value });
}
