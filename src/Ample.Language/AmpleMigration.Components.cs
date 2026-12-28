namespace Ample.Language;

/// <summary>
/// The part of a song migration that is about the components the song declares itself. The blocks that such a component makes follow the song's version (a component from a
/// file follows its file), so the old words of the steps are written into the calls of its process, as <see cref="ComponentFileMigration"/> does for a file. What the
/// expansion makes of the song before and after is compared; a difference that cannot be written (a clip made by a Notes component) refuses the migration.
/// </summary>
public static partial class AmpleMigration
{
    private const string NodeMark = "__";   // the block of a processor: instance__node (ComponentExpander)

    // an old word that was written into a component: a call made for two instances has it in both, also in the one that plays the same without it
    private readonly record struct ComponentWord(string Type, string Name, string Value);

    private static List<BlockNode> OwnInstances(AmpleDocument song)
    {
        if (song.Components.Count == 0) return [];
        HashSet<string> own = [.. song.Components.Select(c => c.Name)];
        return [.. song.Blocks.Where(b => !b.Skipped && own.Contains(b.Type))];
    }

    // the song with the instances of its components as the blocks they make, read as the build reads it before the steps
    private static AmpleDocument Expanded(AmpleDocument song, string text, SpecData spec, ParseOptions context)
    {
        // of an imported file only its components and its version count here
        List<ComponentSource> sources = [.. (context.Components ?? []).GroupBy(c => (c.Origin, c.AmpleVersion)).Select(g => new ComponentSource(
            g.Key.Origin, g.Key.AmpleVersion is { } version ? $"ample {version}" : string.Empty, [.. g]))];
        ComponentExpansion expansion = ComponentExpander.Expand(text, spec, sources, read: song);
        ParseOptions options = context.ForMigration();
        options.BlockVersions = expansion.BlockVersions;
        return Parser.Parse(expansion.Text, spec, options);
    }

    private static string WriteComponents(string text, AmpleDocument read, int from, List<UpgradeStep> applied, SpecData spec, ParseOptions context, HashSet<ComponentWord> written)
    {
        List<BlockNode> instances = [.. OwnInstances(read).Where(i => read.Components.Any(c => c.IsAudio && c.ProcessLine >= 0 && c.Name == i.Type))];
        if (applied.Count == 0 || instances.Count == 0) return text;
        AmpleDocument expanded = Expanded(read, text, spec, context);
        SongFacts facts = SongFacts.Of(expanded) with { SetShift = context.SetShift, SequenceBends = context.SequenceBends, SfzOffsets = context.SfzOffsets, WritesText = true };
        ILookup<string, BlockNode> made = expanded.Blocks.ToLookup(b => b.Name, StringComparer.Ordinal);
        List<ComponentDefinition> all = [.. read.Components, .. context.Components ?? []];
        ComponentFileMigration.CallSites sites = new(text.Split('\n'));
        foreach (BlockNode instance in instances)
        {
            if (!VersionRequest.TryParse(instance.Version, out VersionRequest request)) continue;
            if (ComponentVersions.Pick([.. all.Where(c => c.Name == instance.Type)], request) is not { IsAudio: true, ProcessLine: >= 0 } def || !read.Components.Contains(def)) continue;
            // song-clock-ok: only the names of the nodes are read from this graph, no time
            AudioGraph graph = AudioGraphBuilder.Build(def, read.Spec ?? spec, ComponentExpander.ValuesOf(instance, def), read.Project?.Tempo ?? 120, all);
            foreach (AudioNode node in graph.Nodes)
            {
                // a processor of a component that this one calls is written where that component is declared; when it is not, the check below refuses
                if (node.Id.Contains('_', StringComparison.Ordinal) || made[instance.Name + NodeMark + node.Id].FirstOrDefault() is not { } block) continue;
                BlockNode after = AmpleVersions.UpgradeBlock(block, AmpleVersions.OfBlock(block, from), applied, facts);
                if (ReferenceEquals(after, block)) continue;
                foreach (Parameter p in after.Parameters)
                {
                    string? old = block.Parameters.FirstOrDefault(o => o.Name == p.Name)?.Value;
                    if (old == p.Value) continue;
                    sites.Change(def, node, p.Name, old, p.Value);
                    written.Add(new ComponentWord(block.Type, p.Name, p.Value));
                }
            }
        }

        return sites.Write();
    }

    // the blocks the song's own components make, before and after: the same reading, apart from a word that the migration wrote for another instance of the same call
    private static void VerifyComponents(AmpleDocument before, string beforeText, AmpleDocument after, string migrated, SpecData spec, ParseOptions context, IReadOnlySet<ComponentWord> written)
    {
        List<BlockNode> instances = OwnInstances(before);
        if (instances.Count == 0) return;
        AmpleDocument want = AmpleVersions.ForBuild(Expanded(before, beforeText, spec, context), null, context.SetShift, null, context.SequenceBends, context.SfzOffsets, asWritten: true);
        AmpleDocument got = AmpleVersions.ForBuild(Expanded(after, migrated, spec, context), null, context.SetShift, sequenceBends: context.SequenceBends, sfzOffsets: context.SfzOffsets);
        foreach (BlockNode instance in instances)
        {
            List<BlockNode> old = MadeBy(want, instance), now = MadeBy(got, instance);
            // the reading of the note steps is kept in doubt; a component that calls no such step, no helper and no other component plays the same under both
            bool steps = before.Components.Where(c => c.Name == instance.Type).Any(c => NoteSteps.MayCall(c.Text,
                before.Helpers.Select(h => h.Name).Concat(before.Components.Concat(context.Components ?? []).Select(o => o.Name).Where(n => n != c.Name))));
            bool same = old.Count == now.Count;
            for (int i = 0; same && i < old.Count; i++) same = SameBlock(old[i], now[i], written, steps);
            if (same) continue;
            throw new InvalidOperationException($"Not migrated: \"{instance.Name}\" ({instance.Type}, a component of this song) would play other blocks in ample {AmpleVersions.Of(after.Project)}: "
                + "an old reading cannot be written into its process. Move the component to a file of its own (it keeps its own ample line), then migrate.");
        }
    }

    private static List<BlockNode> MadeBy(AmpleDocument song, BlockNode instance) =>
        [.. song.Blocks.Where(b => b.Name == instance.Name || b.Name.StartsWith(instance.Name + NodeMark, StringComparison.Ordinal))];

    private static bool SameBlock(BlockNode old, BlockNode now, IReadOnlySet<ComponentWord> written, bool steps)
    {
        List<string> want = [.. BlockReading(old).Select(l => l.Line)];
        List<string> got = [.. BlockReading(now).Select(l => l.Line)];
        if (!steps) want.Remove($"{NoteSteps.Parameter} {NoteSteps.Legacy}");
        foreach (Parameter p in now.Parameters)
        {
            if (old.Parameters.All(o => o.Name != p.Name) && written.Contains(new ComponentWord(now.Type, p.Name, Value(p)))) got.Remove($"{p.Name} {Value(p)}");
        }

        return want.SequenceEqual(got, StringComparer.Ordinal);
    }
}
