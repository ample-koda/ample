using System.Text.Json.Nodes;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>Which parameters the encoders turn, twin of web/lib/launchkey-pages.mjs.</summary>
public sealed class LaunchkeyPagesTwin : TwinAdapter
{
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    /// <inheritdoc/>
    public override string Topic => "launchkey-pages";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["page"] = a => Page(a.Word("type")),
        ["own"] = a => TwinVectors.List(LaunchkeySounds.Own(a.Whole("program")), k => new JsonArray(k.Key, k.Title, k.Name, Math.Round(k.Norm, 6), k.Text, k.Steps)),
        ["turned"] = a => LaunchkeySounds.Turned(a.Word("key"), a.Num("norm"), a.Whole("program")),
        ["kit"] = Kit,
        ["nextProgram"] = a => LaunchkeySounds.NextProgram(a.Whole("now"), a.Whole("step")),
        ["nextOf"] = a => LaunchkeySounds.NextOf(a.Items("names", n => n.GetValue<string>()), a.Text("now"), a.Whole("step")),
        ["backTo"] = a => LaunchkeySounds.BackTo(a.Items("names", n => n.GetValue<string>()), a.Text("last")),
        ["never"] = a => LaunchkeyPages.NeverOnAnEncoder(a.Word("type"), a.Word("name")),
    };

    // the encoder of a kit, and what each place writes
    private static JsonArray? Kit(JsonObject a)
    {
        BlockNode block = new() { Type = a.Word("type"), Name = "x", RawName = "x" };
        if (a.Text("kit") is { Length: > 0 } kit) block.Parameters.Add(new Parameter("kit", kit, 0));
        if (LaunchkeySounds.Kit(block) is not { } made) return null;
        LaunchkeyKnob k = made.Knob;
        return new JsonArray(k.Key, k.Text, Math.Round(k.Norm, 6), k.Steps, TwinVectors.List(new[] { 0, 0.34, 0.67, 1 }, n => JsonValue.Create(made.At(n).Value)));
    }

    // the first eight of a block of which nothing is written
    private static JsonArray Page(string type)
    {
        string song = $"composition \"t\" {{ ample 1  tempo 100  master-seed 5 }}\n\n{type} x {{\n}}\n";
        AmpleDocument doc = Parser.Parse(song, Spec, new ParseOptions { RequireProjectLine = false });
        return TwinVectors.List(LaunchkeyPages.PageOf(type, LaunchkeyParameters.OfBlock(doc, Spec, "x")).Take(8), p => JsonValue.Create(LaunchkeyPages.NameOf(p)));
    }
}
