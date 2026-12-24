namespace Ample.Language;

/// <summary>One input lane of a mixer or bus: the link into it, the block whose sound it is, and the effects in between (from the source towards the mixer).</summary>
/// <param name="Mixer">The mixer or bus block.</param>
/// <param name="Input">The input of the mixer as written (audio1).</param>
/// <param name="Source">The block whose sound the lane is (an instrument, a clip, another mixer).</param>
/// <param name="Effects">The effect blocks between the source and the mixer, in the order the sound passes them.</param>
/// <param name="Sends">The send blocks of the lane, from the source towards the mixer; they sit after the effects.</param>
/// <param name="Into">The block the chain of effects plays into: the first send, else the mixer.</param>
/// <param name="IntoInput">Its input as written (audio1 of a send, the lane's input of the mixer).</param>
/// <param name="Straight">False when a send sits between two effects: such a chain is not changed from the mixer.</param>
public sealed record MixerLane(
    string Mixer, string Input, string Source, IReadOnlyList<string> Effects, IReadOnlyList<string> Sends, string Into, string IntoInput, bool Straight = true)
{
    /// <summary>The lane of a mixer input: walks back from the mixer through the effects in front of it.</summary>
    /// <param name="document">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="mixer">The mixer or bus.</param>
    /// <param name="lane">The lane, 0 for audio1.</param>
    /// <returns>The lane, or null when nothing is connected to the input.</returns>
    public static MixerLane? Of(AmpleDocument document, SpecData spec, string mixer, int lane)
    {
        ArgumentNullException.ThrowIfNull(document);
        BlockNode? node = document.Blocks.FirstOrDefault(b => b.Name == mixer);
        FromLine? link = node?.Froms.FirstOrDefault(f => !f.Disabled && PortNames.LaneOf(f.Input) == lane);
        if (node is null || link is null) return null;
        List<string> effects = [], sends = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        string current = link.Block;
        if (link.RawOutput == "send") return new MixerLane(mixer, link.RawInput, current, [], [], mixer, link.RawInput);   // a bus input fed by a send: the send is its source
        bool straight = true;
        string into = mixer, intoInput = link.RawInput;
        while (document.Blocks.FirstOrDefault(b => b.Name == current) is { } block && seen.Add(current))
        {
            TemplateSpec? template = BlockTemplates.Of(document, block, spec);
            bool send = block.Type == "send";
            if (!send && !EffectBlocks.IsEffect(template)) break;
            string? input = send ? null : EffectBlocks.AudioIn(template!)?.Name;
            FromLine? back = block.Froms.FirstOrDefault(f => !f.Disabled && (send ? PortNames.LaneOf(f.Input) == 0 : f.Input == input || f.Input is "audio" or "in"));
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

    /// <summary>
    /// Where a new sound joins a song: the last mixer or bus before the effects on the whole mix. A song without one gets a new mixer in front of those effects, never behind a limiter.
    /// </summary>
    /// <param name="document">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <returns>The mixer or bus, or null when there is none; and the block and the input that a new one plays into. Null for a song without a master.</returns>
    public static (BlockNode? Sum, string Block, string Input)? End(AmpleDocument document, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Blocks.FirstOrDefault(b => b.Type == "master") is not { } master) return null;
        HashSet<string> seen = new(StringComparer.Ordinal) { master.Name };
        (string block, string input) = (master.Name, "mix");
        while (true)
        {
            BlockNode reader = document.Blocks.First(b => b.Name == block);
            string? from = reader.Froms.FirstOrDefault(f => !f.Disabled && f.Input == input)?.Block;
            if (from is null || !seen.Add(from) || document.Blocks.FirstOrDefault(b => b.Name == from) is not { } node) return (null, block, input);
            if (node.Type is "mixer" or "bus") return (node, block, input);
            TemplateSpec? kind = BlockTemplates.Of(document, node, document.Spec ?? spec);
            if (kind is null || (node.Type != "volume" && !EffectBlocks.IsEffect(kind)) || EffectBlocks.AudioIn(kind) is not { } next) return (null, block, input);
            (block, input) = (node.Name, next.Name);
        }
    }
}

/// <summary>What the editors call an effect: a block that takes sound in and gives sound out, and what a new one starts with.</summary>
public static class EffectBlocks
{
    private static readonly HashSet<string> NotEffect = new(StringComparer.Ordinal) { "mixer", "bus", "master", "send", "volume" };

    // a new effect starts neutral, so adding it changes nothing until it is turned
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

    /// <summary>Whether a block is an effect: audio in and audio out, and not a mixer, bus, master, send or volume.</summary>
    /// <param name="template">The template of the block.</param>
    /// <returns>True when it is.</returns>
    public static bool IsEffect(TemplateSpec? template) =>
        template is not null && !NotEffect.Contains(template.Id) && AudioIn(template) is not null && AudioOut(template) is not null;

    /// <summary>The input the sound of a chain comes in through (never the key).</summary>
    /// <param name="template">The template of the block.</param>
    /// <returns>The input, or null.</returns>
    public static PortSpec? AudioIn(TemplateSpec template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return template.Inputs.FirstOrDefault(p => p.Type == "audio" && p.Name != "key");
    }

    /// <summary>The output the sound of a block goes out through.</summary>
    /// <param name="template">The template of the block.</param>
    /// <returns>The output, or null.</returns>
    public static PortSpec? AudioOut(TemplateSpec template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return template.Outputs.FirstOrDefault(p => p.Type == "audio");
    }

    /// <summary>The settings a new effect starts with, so that adding it changes nothing yet.</summary>
    /// <param name="type">The block type.</param>
    /// <returns>The settings, none for a type that starts as its template says.</returns>
    public static IReadOnlyList<(string Name, string Value)> NeutralSettings(string type) => Neutral.GetValueOrDefault(type, []);
}
