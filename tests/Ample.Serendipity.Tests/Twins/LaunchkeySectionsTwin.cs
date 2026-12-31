using System.Text.Json.Nodes;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>What the encoders turn in a block with sections, twin of web/lib/launchkey-sections.mjs.</summary>
public sealed class LaunchkeySectionsTwin : TwinAdapter
{
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    /// <inheritdoc/>
    public override string Topic => "launchkey-sections";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["page"] = a => Page(a.Word("type"), a.Word("body")),
        ["home"] = a => Home(a.Word("type"), a.Word("body"), a.Word("name")),
        ["turn"] = a => Turn(a.Word("type"), a.Word("body"), a.Word("name"), a["norm"]!.GetValue<double>()),
    };

    private static AmpleDocument Song(string type, string body) => Parser.Parse(
        $"composition \"t\" {{ ample 4  tempo 100  master-seed 5 }}\n\n{type} x {{\n{body}\n}}\n", Spec, new ParseOptions { RequireProjectLine = false });

    // the first eight: the path and what the encoder shows
    private static JsonArray Page(string type, string body) => TwinVectors.List(
        LaunchkeyPages.PageOf(type, LaunchkeyParameters.OfBlock(Song(type, body), Spec, "x")).Take(8),
        p => new JsonArray(LaunchkeyPages.NameOf(p), p.Knob.Text));

    // what a turn of an encoder to a place writes into the song
    private static string Turn(string type, string body, string name, double norm) =>
        LaunchkeyParameters.OfBlock(Song(type, body), Spec, "x").First(p => LaunchkeyPages.NameOf(p) == name).At(norm).Value;

    private static string? Home(string type, string body, string name) =>
        LaunchkeySections.HomeOf(Song(type, body).Blocks.First(b => b.Name == "x"), Spec.Templates[type], name);
}
