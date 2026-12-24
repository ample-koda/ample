using System.Text.Json.Nodes;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>MIDI learn for knobs, twin of web/lib/midi-learn-model.mjs.</summary>
public sealed class MidiLearnTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "midi-learn";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["play"] = Play,
        ["label"] = a => KnobLearnState.Label(a.Word("key")),
        ["norm"] = a => KnobLearnState.CcToNorm(a.Whole("value")),
        ["saved"] = a => Saved(Loaded(a.Text("text"))),
        ["steps"] = a => a.Word("encoding") == "absolute" ? null : KnobEncodings.Ticks(a.Whole("value"), KnobEncodings.Read(a.Text("encoding"))!.Value),
        ["guess"] = Guess,
        ["press"] = Press,
        ["learned"] = Learned,
        ["takeover"] = Takeover,
        ["range"] = a => Mapping(a).PlaceOf(a.Num("place")),
        ["back"] = a => Mapping(a).TravelOf(a.Num("value")),
    };

    // the fields of a mapping without a target, as the file has them
    private static MidiMapping Mapping(JsonObject a)
    {
        JsonObject fields = a["mapping"]!.DeepClone().AsObject();
        (fields["block"], fields["name"]) = ("a", "x");
        return MidiMapping.Read(System.Text.Json.JsonSerializer.SerializeToElement(fields))!;
    }

    // every step of a story, with what it gave and the bindings after it
    private static JsonObject Play(JsonObject a)
    {
        KnobLearnState state = Loaded(a.Text("saved"));
        JsonArray seen = [.. a.Items("steps", s => JsonValue.Create(Step(state, s.AsArray())?.Key))];
        return new() { ["seen"] = seen, ["waiting"] = state.Waiting?.Key, ["bindings"] = TwinVectors.Map(state.Bindings, t => t.Key) };
    }

    private static LearnTarget? Step(KnobLearnState state, JsonArray step)
    {
        switch (step[0]!.GetValue<string>())
        {
            case "listen": state.Listen(Target(step[1]!)); return null;
            case "cancel": state.Cancel(); return null;
            case "clear": state.Clear(Target(step[1]!)); return null;
            case "hear": return state.Hear(step[1]!.GetValue<int>(), step[2]!.GetValue<int>());
            default: return state.Lookup(step[1]!.GetValue<int>(), step[2]!.GetValue<int>());
        }
    }

    private static JsonNode? Guess(JsonObject a)
    {
        EncodingGuess guess = new();
        KnobEncoding? found = null;
        foreach (int value in a.Items("values", v => v.GetValue<int>())) found = guess.See(value);
        return found is { } encoding ? KnobEncodings.Word(encoding) : null;
    }

    private static JsonArray Press(JsonObject a)
    {
        CommandPress press = new();
        return [.. a.Items("values", v => JsonValue.Create(press.Is("1:1", v.GetValue<int>())))];
    }

    // a target waits, a controller sends these values, then maybe a choice by hand: what is saved (as KnobLearn.Controller does it)
    private static JsonNode? Learned(JsonObject a)
    {
        KnobLearnState state = new();
        int channel = a.Whole("channel"), cc = a.Whole("cc");
        string key = KnobLearnState.CcKey(channel, cc);
        state.Listen(Target(a["target"]!));
        EncodingGuess? guess = state.Hear(channel, cc)!.Command is null ? new() : null;
        foreach (int value in a.Items("values", v => v.GetValue<int>()))
        {
            if (guess?.See(value) is { } encoding) state.SetMode(key, state.ModeOf(key) with { Encoding = encoding });
        }

        if (a["choose"] is { } choose)
        {
            KnobMode mode = state.ModeOf(key);
            state.SetMode(key, new(KnobEncodings.Read(choose.Text("encoding")) ?? mode.Encoding, KnobEncodings.ReadTakeover(choose.Text("takeover")) ?? mode.Takeover));
        }

        return Saved(state);
    }

    // ["cc", value] moves the controller, ["mouse", place] moves the parameter by something else; what the parameter is after each step
    private static JsonArray Takeover(JsonObject a)
    {
        KnobFollower follower = new();
        KnobMode mode = new(KnobEncodings.Read(a.Text("encoding")) ?? KnobEncoding.Absolute, KnobEncodings.ReadTakeover(a.Text("takeover")) ?? KnobTakeover.Pickup);
        double now = a.Num("current"), snap = a.Num("snap");
        JsonArray seen = [];
        foreach (JsonArray step in a.Items("steps", s => s.AsArray()))
        {
            if (step[0]!.GetValue<string>() == "mouse")
            {
                now = TwinVectors.Number(step[1]!);
            }
            else if (follower.Move("1:1", mode, step[1]!.GetValue<int>(), now) is { } next)
            {
                now = snap > 0 ? Math.Floor((next * snap) + 0.5) / snap : next;
                follower.Landed("1:1", now);
            }

            seen.Add(JsonValue.Create(now));
        }

        return seen;
    }

    private static KnobLearnState Loaded(string? text)
    {
        KnobLearnState state = new();
        state.Load(text);
        return state;
    }

    private static JsonNode? Saved(KnobLearnState state) => JsonNode.Parse(state.Serialize());

    private static LearnTarget Target(JsonNode key)
    {
        string text = key.GetValue<string>();
        if (text.StartsWith("command:", StringComparison.Ordinal)) return LearnTarget.For(text["command:".Length..])!;
        return text.Split('.') is [string block, string name] ? new(block, name) : throw new ArgumentException("no target");
    }
}
