using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The step editors, twin of web/lib/stepseq-model.js.</summary>
public sealed class StepsTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "steps";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["constants"] = _ => new JsonObject
        {
            ["named"] = TwinVectors.Map(StepPatterns.Named, n => n),
            ["drum"] = TwinVectors.List(StepPatterns.DrumCycle, c => c.ToString()),
            ["velocity"] = TwinVectors.List(StepPatterns.VelocityCycle, c => c.ToString()),
            ["strum"] = TwinVectors.List(StepPatterns.StrumCycle, c => c.ToString()),
        },
        ["stepsOfBlock"] = a => StepPatterns.StepsOfBlock(a.Text("text"), a.Num("beatsPerBar")),
        ["stepsPerBar"] = a => StepPatterns.StepsPerBar(a.Num("beatsPerBar")),
        ["full"] = a => StepPatterns.Full(a.Word("steps"), a.Whole("width")),
        ["drums"] = a => StepPatterns.ParseDrums(a.Text("text"), a.Whole("width"), a.Whole("version")) is var (voices, named, error)
            ? new JsonObject
            {
                ["voices"] = TwinVectors.List(voices, v => Shown(v, true)),
                ["named"] = named,
                ["error"] = error,
                ["written"] = error is null ? StepPatterns.FormatDrums(voices, a.Whole("version")) : null,
            }
            : null,
        ["formatDrums"] = a => StepPatterns.FormatDrums(a.Items("voices", Voice), a.Whole("version")),
        ["solo"] = a => TwinVectors.List(StepPatterns.ToggleSolo(a.Items("voices", Voice), a.Whole("index")), v => v.Mute),
        ["cycleCell"] = a => StepPatterns.CycleCell(a.Word("steps"), a.Whole("index"), Cycle(a.Word("cycle")), a.Whole("width")),
        ["strum"] = a => StepPatterns.ParseStrum(a.Text("text"), a.Whole("width")) is var (bars, error)
            ? new JsonObject { ["bars"] = TwinVectors.List(bars, b => b), ["error"] = error, ["written"] = StepPatterns.FormatStrum(bars) }
            : null,
        ["velocityOf"] = a => StepPatterns.VelocityOf(a.Word("cell")[0]),
        ["withVelocity"] = a => StepPatterns.WithVelocity(a.Word("steps"), a.Whole("index"), a.Whole("level"), a.Whole("width")),

        // the length box of the native editor reads its text with Typed, as the web's withLength does
        ["withLength"] = a => Shown(StepPatterns.WithLength(Voice(a["voice"]!), StepPatterns.Typed(a.Text("length"), 1, a.Whole("width"), a.Whole("width")), a.Whole("width")), false),
        ["nameOf"] = a => StepPatterns.NameOf(StepPatterns.ParseDrums(a.Text("text"), a.Whole("width")).Voices, a.Whole("width")),
        ["missing"] = a => TwinVectors.List(StepPatterns.MissingVoices(a.Words("names").Select(n => new DrumVoice(n, "x", 1)), a.Words("files")), n => n),
        ["map"] = a => TwinVectors.Map(StepPatterns.ParseVoiceMap(a.Text("text")), t => t),
        ["samplePath"] = a => StepPatterns.VoiceSamplePath(a.Word("voice"), StepPatterns.ParseVoiceMap(a.Text("map")), a.Text("kit")),
        ["choke"] = a => TwinVectors.Map(StepPatterns.ParseChoke(a.Text("text")), r => TwinVectors.List(r, c => c)),
        ["formatChoke"] = a => StepPatterns.FormatChoke(((JsonObject)a["rules"]!).ToDictionary(r => r.Key, r => (IReadOnlyList<string>)a["rules"].Words(r.Key))),
    };

    private static IReadOnlyList<char> Cycle(string name) => name switch { "velocity" => StepPatterns.VelocityCycle, "strum" => StepPatterns.StrumCycle, _ => StepPatterns.DrumCycle };

    private static DrumVoice Voice(JsonNode v) => new(
        v.Word("name"), v.Word("steps"), v.Whole("length"), v.Flag("mute"), v.Whole("level"), v.Whole("pan"), v.Whole("swing", -1), v.Whole("tune"),
        v["tokens"] is null ? null : v.Words("tokens"));

    private static JsonObject Shown(DrumVoice v, bool tokens)
    {
        JsonObject shown = new()
        {
            ["name"] = v.Name,
            ["steps"] = v.Steps,
            ["length"] = v.Length,
            ["mute"] = v.Mute,
            ["level"] = v.Level,
            ["pan"] = v.Pan,
            ["swing"] = v.Swing,
            ["tune"] = v.Tune,
        };
        if (tokens) shown["tokens"] = TwinVectors.List(v.Tokens ?? [], t => t);
        return shown;
    }
}
