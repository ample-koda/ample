using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The routing of the Playlist (plan/playlist-view PV06, plan/native-studio-gaps.md L1): which bus a line plays into, and moving it to another one as one change of
/// the text (the old link goes, a link into the first free input of the new bus comes). Sidechain keys use the existing <see cref="Sidechain"/> edit.
/// </summary>
public static class PlaylistRoutingEdits
{
    /// <summary>Gives the buses a line can play into: every bus or mixer of the song that is not part of the line itself.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="line">The line.</param>
    /// <returns>The bus names, in the order of the song.</returns>
    public static IReadOnlyList<string> Targets(AmpleDocument doc, PlaylistLine line)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(line);
        HashSet<string> own = [.. line.Blocks];
        return [.. doc.Blocks.Where(b => b.Type is "bus" or "mixer" && !own.Contains(b.Name)).Select(b => b.Name)];
    }

    /// <summary>Gives where a line can send to as well: every bus, mixer or send of the song that is not part of the line and that the line does not feed yet.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="line">The line.</param>
    /// <returns>The block names, in the order of the song.</returns>
    public static IReadOnlyList<string> SendTargets(AmpleDocument doc, PlaylistLine line)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(line);
        HashSet<string> own = [.. line.Blocks];
        return [.. doc.Blocks.Where(b => b.Type is "bus" or "mixer" or "send" && !own.Contains(b.Name) && b.Froms.All(f => f.Block != line.TakeBlock))
            .Select(b => b.Name)];
    }

    /// <summary>A send: the line keeps its route and also feeds another bus or send block, in its first free input.</summary>
    /// <param name="text">The song text.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="parse">How the text is read.</param>
    /// <param name="line">The line.</param>
    /// <param name="target">The bus, mixer or send.</param>
    /// <returns>The new text, or why not.</returns>
    public static (string? Text, string? Error) AddSend(string text, SpecData spec, Func<string, AmpleDocument> parse, PlaylistLine line, string target)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(line);
        if (line.TakeBlock is not { } head) return (null, "The line has no block to send.");
        AmpleDocument doc = parse(text);
        SpecData s = doc.Spec ?? spec;
        if (line.Blocks.Contains(target)) return (null, $"{target} is part of the line itself.");
        if (doc.Blocks.FirstOrDefault(b => b.Name == target) is not { Type: "bus" or "mixer" or "send" } node
            || !s.Templates.TryGetValue(node.Type, out TemplateSpec? template))
        {
            return (null, $"There is no bus or send \"{target}\".");
        }

        if (node.Froms.Any(f => f.Block == head)) return (null, $"{line.Name} feeds {target} already.");
        if (FreeInput(node, template) is not { } free) return (null, $"Every input of {target} is taken.");
        EditResult join = Edits.Connect(doc, s, head, "audio", target, free);
        return join.Ok ? (Edits.Apply(text, join.Edits), null) : (null, join.Error);
    }

    // the first audio input of a block that no link uses, whichever way the song writes the port
    private static string? FreeInput(BlockNode node, TemplateSpec template) => template.Inputs.FirstOrDefault(
        p => p.Type == "audio" && node.Froms.All(f => f.Input != p.Name && f.Input != PortNames.Public(p, template.Inputs, false)))?.Name;

    /// <summary>Moves a line from the bus it plays into to another bus: the old link goes, a link into the first free input of the new bus comes.</summary>
    /// <param name="text">The song text.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="parse">How the text is read.</param>
    /// <param name="line">The line.</param>
    /// <param name="bus">The new bus.</param>
    /// <returns>The new text, or why not.</returns>
    public static (string? Text, string? Error) Reroute(string text, SpecData spec, Func<string, AmpleDocument> parse, PlaylistLine line, string bus)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(line);
        if (line.Terminal == bus) return (null, $"{line.Name} plays into {bus} already.");
        if (line.TakeBlock is not { } head) return (null, "The line has no block to route.");
        AmpleDocument doc = parse(text);
        SpecData s = doc.Spec ?? spec;
        if (doc.Blocks.FirstOrDefault(b => b.Name == bus) is not { Type: "bus" or "mixer" } target || !s.Templates.TryGetValue(target.Type, out TemplateSpec? busTemplate))
        {
            return (null, $"There is no bus \"{bus}\".");
        }

        if (line.Blocks.Contains(bus)) return (null, $"{bus} is part of the line itself.");
        if (FreeInput(target, busTemplate) is not { } free) return (null, $"Every input of {bus} is taken.");
        string output = "audio";
        string current = text;
        if (line.Terminal is { } old && line.Input is { } input)
        {
            FromLine? link = doc.Blocks.FirstOrDefault(b => b.Name == old)?.Froms.FirstOrDefault(f => f.Input == input);
            if (link is not null) output = link.Output;
            EditResult cut = Edits.Disconnect(doc, old, input);
            if (!cut.Ok) return (null, cut.Error);
            current = Edits.Apply(current, cut.Edits);
        }

        EditResult join = Edits.Connect(parse(current), s, head, output, bus, free);
        return join.Ok ? (Edits.Apply(current, join.Edits), null) : (null, join.Error);
    }
}
