using System.Text.Json.Nodes;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>MIDI Learn from the choice of a target to a mapping, twin of web/lib/learn-flow.mjs.</summary>
public sealed class MidiLearnFlowTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "midi-learn-flow";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>> { ["flow"] = Flow };

    // a story: after every step "phase|text|what is saved"; what is saved changes the bindings of the story
    private static JsonArray Flow(JsonObject a)
    {
        long clock = 0;
        Dictionary<(LearnScope Scope, string Control), string> map = [];
        foreach (LearnScope scope in Enum.GetValues<LearnScope>())
        {
            if (a["bindings"]?[Word(scope)] is not JsonObject there) continue;
            foreach ((string control, JsonNode? key) in there) map[(scope, control)] = key!.GetValue<string>();
        }

        LearnItem Target(string key)
        {
            JsonNode about = a["targets"]![key]!;
            return new(key, about[0]!.GetValue<string>(), Enum.Parse<LearnShape>(about[1]!.GetValue<string>(), true));
        }

        LearnFlow flow = new(() => clock, (scope, control) => map.TryGetValue((scope, control), out string? key) ? Target(key) : null);
        LearnAct? Step(JsonArray step)
        {
            string Key() => step[1]!.GetValue<string>();
            switch (step[0]!.GetValue<string>())
            {
                case "learn":
                    flow.Learn(Target(Key()));
                    return null;
                case "hear":
                    JsonNode names = a["controls"]![Key()]!;
                    return flow.Hear(new LearnControl(Key(), names[0]!.GetValue<string>(), names[1]!.GetValue<string>()), step[2]!.GetValue<int>());
                case "at":
                    clock = step[1]!.GetValue<int>();
                    return flow.Tick();
                case "replace":
                    return flow.Replace();
                case "cancel":
                    flow.Cancel();
                    return null;
                default:
                    return flow.Undo();
            }
        }

        JsonArray said = [];
        foreach (JsonArray step in a.Items("steps", s => s.AsArray()))
        {
            LearnAct? act = Step(step);
            if (act is { Do: LearnDo.Remove }) map.Remove((act.Scope, act.Control));
            else if (act is not null) map[(act.Scope, act.Control)] = act.Target!.Key;
            said.Add(JsonValue.Create($"{flow.Phase.ToString().ToLowerInvariant()}|{flow.Text}|{Said(act)}"));
        }

        return said;
    }

    private static string Word(LearnScope scope) => scope.ToString().ToLowerInvariant();

    private static string Said(LearnAct? act) => act is null ? string.Empty : string.Join(' ', new[]
    {
        act.Do.ToString().ToLowerInvariant(), Word(act.Scope), act.Control, act.Target?.Key,
        act.Encoding is { } encoding ? KnobEncodings.Word(encoding) : act.Press?.ToString().ToLowerInvariant(),
    }.Where(w => w is not null));
}
