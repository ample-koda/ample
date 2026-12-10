using Ample.Language;

namespace Ample.Serendipity;

/// <summary>One input lane of a mixer or bus: the link into it, the block whose sound it is, and the effects in between (from the source towards the mixer).</summary>
/// <param name="Mixer">The mixer or bus block.</param>
/// <param name="Input">The input of the mixer as written (audio1).</param>
/// <param name="Source">The block whose sound the lane is (an instrument, a clip, another mixer).</param>
/// <param name="Effects">The effect blocks between the source and the mixer, in the order the sound passes them.</param>
/// <param name="Sends">The send blocks of the lane (E4), from the source towards the mixer; they sit after the effects.</param>
/// <param name="Into">The block the chain of effects plays into: the first send, else the mixer.</param>
/// <param name="IntoInput">Its input as written (audio1 of a send, the lane's input of the mixer).</param>
/// <param name="Straight">False when a send sits between two effects: the chips do not change such a chain.</param>
public sealed record MixerLane(string Mixer, string Input, string Source, IReadOnlyList<string> Effects, IReadOnlyList<string> Sends, string Into, string IntoInput, bool Straight = true);

/// <summary>What a chip action of a lane does.</summary>
public enum ChainAction
{
    /// <summary>Adds an effect at the end of the chain (just before the mixer).</summary>
    Add,

    /// <summary>Takes an effect out of the chain (and out of the song).</summary>
    Remove,

    /// <summary>Moves an effect one place earlier (-1) or later (+1).</summary>
    Move,

    /// <summary>Switches an effect on or off (its <c>enabled</c> parameter).</summary>
    Bypass,
}

/// <summary>
/// The effects under a fader of the mixer (plan/native-studio-gaps.md E3, the web's <c>web/app/mixer-view.js</c> fxBox and <c>web/lib/effect-chain-edit.mjs</c>):
/// the chain between the source of a lane and its mixer input, and the edits that add, remove, reorder and bypass an effect. Each edit is one change of the song
/// (Undo takes it back whole); a chain that is not one straight line of audio is refused.
/// </summary>
public static class EffectChain
{
    /// <summary>The effects the + of a lane offers: type and label.</summary>
    public static readonly IReadOnlyList<(string Type, string Label)> Choices = [("peq", "EQ"), ("compressor", "Compressor"), ("reverb", "Reverb"), ("delay", "Delay")];

    private static readonly HashSet<string> NotEffect = new(StringComparer.Ordinal) { "mixer", "bus", "master", "send", "volume" };

    // a new effect starts neutral, so adding it changes nothing until it is turned (as the web)
    private static readonly Dictionary<string, (string Name, string Value)[]> Neutral = new(StringComparer.Ordinal)
    {
        ["eq"] = [("low", "0 dB"), ("mid", "0 dB"), ("high", "0 dB")],
        ["compressor"] = [("ratio", "1"), ("makeup", "0 dB")],
        ["duck"] = [("depth", "0 dB")],
        ["distortion"] = [("mix", "0 %")],
        ["delay"] = [("mix", "0 %")],
        ["reverb"] = [("mix", "0 %")],
        ["filter"] = [("enabled", "off")],
    };

    /// <summary>True when a block is an effect: audio in and audio out, and not a mixer, bus, master, send or volume.</summary>
    public static bool IsEffect(TemplateSpec? template) =>
        template is not null && !NotEffect.Contains(template.Id) && AudioIn(template) is not null && AudioOut(template) is not null;

    /// <summary>The lane of a mixer input: walks back from the mixer through the effects in front of it; null when nothing is connected.</summary>
    /// <param name="document">The song.</param>
    /// <param name="spec">The spec.</param>
    /// <param name="mixer">The mixer or bus.</param>
    /// <param name="lane">The lane, 0 for audio1.</param>
    public static MixerLane? LaneOf(AmpleDocument document, SpecData spec, string mixer, int lane)
    {
        ArgumentNullException.ThrowIfNull(document);
        BlockNode? node = document.Blocks.FirstOrDefault(b => b.Name == mixer);
        FromLine? link = node?.Froms.FirstOrDefault(f => !f.Disabled && LaneLevels.LaneOf(f.Input) == lane);
        if (node is null || link is null) return null;
        List<string> effects = [], sends = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        string current = link.Block;
        if (link.RawOutput == "send") return new MixerLane(mixer, link.RawInput, current, [], [], mixer, link.RawInput);   // a bus input fed by a send: the send is its source
        bool straight = true;
        string into = mixer, intoInput = link.RawInput;
        while (document.Blocks.FirstOrDefault(b => b.Name == current) is { } block && seen.Add(current))
        {
            TemplateSpec? template = ComponentTemplates.For(document, block, spec);
            bool send = block.Type == "send";
            if (!send && !IsEffect(template)) break;
            string? input = send ? null : AudioIn(template!);
            FromLine? back = block.Froms.FirstOrDefault(f => !f.Disabled && (send ? LaneLevels.LaneOf(f.Input) == 0 : f.Input == input || f.Input is "audio" or "in"));
            if (back is null) break;   // a block with nothing in front of it is the start of the lane
            if (send)
            {
                if (effects.Count > 0) straight = false;   // a send in front of an effect
                sends.Insert(0, current);
                into = current;
                intoInput = back.RawInput;
            }
            else
            {
                effects.Insert(0, current);
            }

            current = back.Block;
        }

        return new MixerLane(mixer, link.RawInput, current, effects, sends, into, intoInput, straight);
    }

    /// <summary>The song text after a chip action on a lane, or the reason it was refused.</summary>
    /// <param name="document">The parsed song.</param>
    /// <param name="spec">The spec.</param>
    /// <param name="text">The song text.</param>
    /// <param name="lane">The lane.</param>
    /// <param name="action">What to do.</param>
    /// <param name="target">The effect type to add, or the effect block to remove, move or bypass.</param>
    /// <param name="delta">For a move, -1 (earlier) or +1 (later); for a bypass, 0 switches it off and 1 on.</param>
    /// <param name="parse">Parses a song text.</param>
    public static (string? Text, string? Error) Edit(
        AmpleDocument document, SpecData spec, string text, MixerLane lane, ChainAction action, string target, int delta, Func<string, AmpleDocument> parse)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(lane);
        ArgumentNullException.ThrowIfNull(parse);
        if (action == ChainAction.Bypass)
        {
            EditResult r = delta == 0 ? Edits.SetParameter(document, target, "enabled", "off") : Edits.RemoveParameter(document, target, "enabled");
            return r.Ok ? (Edits.Apply(text, r.Edits), null) : (null, r.Error ?? $"{target} could not be switched.");
        }

        if (!lane.Straight) return (null, "A send sits between the effects of this lane: change this chain on the board.");

        // every effect of the chain feeds only the next one: an effect with a second listener cannot be moved or taken out safely
        foreach (string effect in lane.Effects)
        {
            int listeners = document.Blocks.Sum(b => b.Froms.Count(f => !f.Disabled && f.Block == effect));
            if (listeners > 1 && action != ChainAction.Add) return (null, $"{effect} also feeds another block: change this chain on the board.");
        }

        List<string> desired = [.. lane.Effects];
        string? added = null;
        switch (action)
        {
            case ChainAction.Add:
                if (!spec.Templates.TryGetValue(target, out TemplateSpec? kind) || !IsEffect(kind)) return (null, "Choose an effect with audio input and output.");
                HashSet<string> taken = [.. document.Blocks.Select(b => b.Name)];
                string root = new([.. $"{lane.Source}-{target}".Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '-')]);
                root = root[..Math.Min(54, root.Length)];
                added = root;
                for (int n = 2; taken.Contains(added); n++) added = $"{root}-{n}";
                desired.Add(added);
                break;
            case ChainAction.Remove:
                if (!desired.Remove(target)) return (null, "The effect is no longer in this chain.");
                break;
            case ChainAction.Move:
                int at = desired.IndexOf(target), other = at + Math.Sign(delta);
                if (at < 0) return (null, "The effect is no longer in this chain.");
                if (other < 0 || other >= desired.Count) return (null, "The effect is already at that end of the chain.");
                (desired[at], desired[other]) = (desired[other], desired[at]);
                break;
            default:
                return (null, "Unknown chain action.");
        }

        string next = text;
        AmpleDocument model = document;
        bool Step(Func<AmpleDocument, EditResult> edit, out string? why)
        {
            EditResult r = edit(model);
            why = r.Ok ? null : r.Error;
            if (!r.Ok) return false;
            next = Edits.Apply(next, r.Edits);
            model = parse(next);
            return true;
        }

        if (added is not null)
        {
            if (!Step(d => Edits.AddBlock(d, spec, target, added), out string? why)) return (null, why ?? $"A {target} could not be added.");
            foreach ((string name, string value) in Neutral.GetValueOrDefault(target, []))
            {
                if (!Step(d => Edits.SetParameter(d, added, name, value), out why)) return (null, why);
            }
        }

        // take the old wiring away: the input of every effect of the chain and the mixer input, then wire source → effects → mixer again
        foreach (string effect in lane.Effects)
        {
            string input = InputOf(model, spec, effect);
            if (!Step(d => Edits.Disconnect(d, effect, Written(d, effect, x => x.RawInput == input || x.Input == input || x.Input is "audio" or "in")), out string? why)) return (null, why);
        }

        if (!Step(d => Edits.Disconnect(d, lane.Into, Written(d, lane.Into, x => x.RawInput == lane.IntoInput)), out string? off)) return (null, off);
        if (action == ChainAction.Remove && !Step(d => Edits.RemoveBlock(d, target), out string? gone)) return (null, gone);
        string from = lane.Source;
        foreach (string effect in desired)
        {
            string output = OutputOf(model, spec, from), input = InputOf(model, spec, effect);
            string source = from;
            if (!Step(d => Edits.Connect(d, spec, source, output, effect, input), out string? why)) return (null, why);
            from = effect;
        }

        string last = from, lastOutput = OutputOf(model, spec, from);
        return Step(d => Edits.Connect(d, spec, last, lastOutput, lane.Into, lane.IntoInput), out string? end) ? (next, null) : (null, end);
    }

    // the input name the parser keeps for a link (the template's internal name, in1 for audio1), which Edits.Disconnect looks for
    private static string Written(AmpleDocument doc, string block, Func<FromLine, bool> which) =>
        doc.Blocks.FirstOrDefault(b => b.Name == block)?.Froms.FirstOrDefault(f => !f.Disabled && which(f))?.Input ?? string.Empty;

    private static string? AudioIn(TemplateSpec template) => template.Inputs.FirstOrDefault(p => p.Type == "audio" && p.Name != "key")?.Name;

    private static string? AudioOut(TemplateSpec template) => template.Outputs.FirstOrDefault(p => p.Type == "audio")?.Name;

    private static string InputOf(AmpleDocument doc, SpecData spec, string block) =>
        doc.Blocks.FirstOrDefault(b => b.Name == block) is { } n && ComponentTemplates.For(doc, n, spec) is { } t ? AudioIn(t) ?? "audio" : "audio";

    private static string OutputOf(AmpleDocument doc, SpecData spec, string block) =>
        doc.Blocks.FirstOrDefault(b => b.Name == block) is { } n && ComponentTemplates.For(doc, n, spec) is { } t ? AudioOut(t) ?? "audio" : "audio";
}
