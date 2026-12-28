using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Engine.Segments;

/// <summary>
/// What an effect's twin is made for, as Fuse makes it (FuseChainHost.MakeEffect): the output of the block that the blocks reading it read (a splitter's left or
/// right), and whether its input is mono (a mono take pans with the equal-power table, a 2.0 dynamics block runs one lane). Build makes the block for both, so
/// a twin made without them is another sound.
/// </summary>
internal sealed partial class SegmentPlanner
{
    /// <summary>The output of a block that the blocks reading it read, or null when nothing reads it (the target is heard at its main sound).</summary>
    /// <param name="name">The block.</param>
    /// <returns>The output, as the song writes it in the reader's <c>from</c> line.</returns>
    internal string? OutputOf(string name)
    {
        string[] read = [.. doc.Blocks.Where(b => !b.Skipped).SelectMany(b => b.Froms).Where(f => !f.Disabled && f.Block == name).Select(f => f.Output).Distinct()];
        return read.Length switch
        {
            0 => null,
            1 => read[0],
            _ => throw new NotSupportedException($"{name}: its outputs {string.Join(", ", read)} are read by different blocks; the planner plays one output of a block"),
        };
    }

    /// <summary>Whether the sound a block gives is mono, as Build and Fuse decide it (StreamingEffects.MonoAfter over the chain).</summary>
    /// <param name="name">The block.</param>
    /// <returns>True when it is mono.</returns>
    internal bool MonoOf(string name) => shared.Mono.GetOrCompute(name, () =>
    {
        BlockNode block = Block(name);
        if (shared.PluginNames.Contains(name)) return false;   // a running plugin gives two channels
        if (IsPluginBlock(block.Type) && Takes is not null && Takes.TryGetValue(name, out short[][]? made)) return made.Length == 1;   // asking its live form would start the plugin
        if (InstrumentLike(block)) return Channels(block) == 1;
        if (PlaysTake(name)) return Takes![name].Length == 1;   // the take is what plays: its own channels, nothing under it is made to find out
        if (block.Type is "crossfade" or "vocoder") return false;   // not a chain of one input: stereo, as Fuse takes a block it does not follow
        if (block.Type == "join") return ChannelMode.Of(block, doc) == "mono";   // Build writes a stereo file; only the channel mode makes it mono
        return StreamingEffects.MonoAfter(block.Type, Text(block), OutputOf(name), InputMono(block), ChannelMode.Of(block, doc), SectionsOf(block));
    });

    // the sections of a 2.0 block, read against its template, or null
    private EffectSections? SectionsOf(BlockNode block) => block.Sections.Count > 0 && spec.Templates.TryGetValue(block.Type, out TemplateSpec? template)
        ? new EffectSections(block.Sections, template.Sections) : null;

    // the channels of an instrument's twin; one the planner cannot make is taken as stereo, as Fuse takes a take it has not read
    private int Channels(BlockNode block)
    {
        try
        {
            return Make(block).Channels;
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
        {
            return 2;
        }
    }

    // the channels a twin is made for: a block without one audio input (a clip asked what kind it is, a crossfade, a vocoder) takes stereo, as before; the range
    // of such a block is refused where it is played
    private bool TwinInputMono(BlockNode block)
    {
        if (block.Type is "crossfade" or "vocoder") return false;
        try
        {
            return InputMono(block);
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    // whether the sound coming into a block is mono: a mixer or bus is mono when its channels say so, or when every input is and nothing is placed (as Fuse's
    // BottomAsync decides); another block takes its one input's
    private bool InputMono(BlockNode block)
    {
        if (block.Type == "send") return block.Froms.Where(f => !f.Disabled).All(f => MonoOf(f.Block));   // Build: stereo when any input is
        if (block.Type is not ("mixer" or "bus")) return MonoOf(Input(block).Block);
        string? Value(string name) => block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"');
        bool placed = (Value("pan") ?? "c").Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(p => p is not ("c" or "centre" or "center" or "0"))
            || Value("channels") == "stereo";
        return Value("channels") == "mono" || (block.Froms.Where(f => !f.Disabled).All(f => MonoOf(f.Block)) && !placed);
    }
}
