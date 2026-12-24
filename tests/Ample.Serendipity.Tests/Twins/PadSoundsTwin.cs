using System.Text.Json.Nodes;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The own sounds and the colours of the pads, twin of web/lib/pad-sounds.mjs.</summary>
public sealed class PadSoundsTwin : TwinAdapter
{
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    /// <inheritdoc/>
    public override string Topic => "pad-sounds";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["sounds"] = a => TwinVectors.List(PadSoundEdits.Of(Kit(a.Word("map"))), s => new JsonArray(s.Pitch, s.Folder, s.Sample)),
        ["free"] = a => PadSoundEdits.FreePitch(Kit(string.Join(';', a["used"]!.AsArray().Select(p => $"note-{p}:samples/a/b"))), a["given"]?.AsArray().Select(p => p!.GetValue<int>())),
        ["ownonly"] = a => PadSoundEdits.IsOwnOnly(Kit(a.Word("map"), kit: a.Word("kit"))),
        ["older"] = a => KitPads.OlderKey(a.Word("key")),
        ["played"] = a => PadSoundEdits.IsPlayed(Kit(string.Empty, a.Word("pattern")), a.Whole("pitch")),
        ["name"] = a => a.Whole("pitch") < PadSoundEdits.First ? null : KitPads.NameOf(Kit(a.Word("map")), a.Whole("pitch")),
        ["plain"] = a => PadSoundFile.Plain(a.Word("text"), "sound"),
        ["folder"] = a => PadSoundFile.FolderOf(a.Word("block")),
        ["look"] = a => Look(PadLooks.Of(Kit(a.Word("map")), a.Whole("drum"), PadColour.Of(a["colour"]?.GetValue<string>()))),
        ["colours"] = _ => TwinVectors.List(PadColour.All, c => new JsonArray(c.Id, c.Name, c.Rgb, c.Lit, c.Dim)),
        ["clean"] = Clean,
    };

    private static JsonArray Look(DrumLook look) => new(look.Cell, look.Name, look.Rgb, look.Lit, look.Dim);

    private static BlockNode Kit(string map, string pattern = "", string kit = "")
    {
        string lines = (kit.Length > 0 ? $"  kit {kit}\n" : string.Empty) + (map.Length > 0 ? $"  map \"{map}\"\n" : string.Empty) + (pattern.Length > 0 ? $"  pattern \"{pattern}\"\n" : string.Empty);
        return Parser.Parse($"composition \"t\" {{ ample 3 }}\n\ndrums beat {{\n{lines}}}\n", Spec, new ParseOptions()).Blocks[0];
    }

    private static JsonObject Clean(JsonObject a)
    {
        MidiSettings settings = new();
        settings.PadColours["kit"] = a["saved"]!.AsObject().ToDictionary(p => p.Key, p => p.Value!.GetValue<string>());
        settings.Normalize();
        JsonObject left = [];
        foreach ((int note, PadColour colour) in settings.ColoursOf("kit").OrderBy(p => p.Key)) left[note.ToString(System.Globalization.CultureInfo.InvariantCulture)] = colour.Id;
        return left;
    }
}
