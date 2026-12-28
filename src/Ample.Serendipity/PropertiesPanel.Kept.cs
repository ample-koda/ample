using System.Text;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// After a check of the song the panel is kept as it is when nothing it shows changed: making it again cost a big song 200-870 ms of the UI thread at every
/// check. Its editors then take the new revision of the song, so an edit made in a kept panel is applied.
/// </summary>
public sealed partial class PropertiesPanel
{
    private PanelStamp stamp = new(0);
    private KeepKey? kept;

    /// <summary>Gets how often the panel was made from a block (a test counts the rebuilds).</summary>
    internal int Builds { get; private set; }

    /// <summary>Shows the block after a check of the song: when nothing the panel shows changed it stays as it is and its editors take the new revision.</summary>
    /// <param name="node">The block, or null.</param>
    /// <param name="spec">The spec.</param>
    /// <param name="document">The song.</param>
    public void ShowChecked(BlockNode? node, SpecData spec, SongDocument? document)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (node is not null && document is not null && ReferenceEquals(document, owner) && node.Name == block && waiting is null && kept is { } before && template is { } shown
            && ReferenceEquals(spec, specData) && ComponentTemplates.For(document.Parsed, node, spec) is { } found && ReferenceEquals(found, shown)
            && KeepKey.Of(this, node, found, document) is { } now && now.Same(before))
        {
            stamp.Revision = document.Revision;
            ShowHead(node, document);   // the block may have come into another group
            return;
        }

        Show(node, spec, document);
    }

    /// <summary>The revision of the song a panel was made for; a kept panel moves it on, a new panel gets its own.</summary>
    private sealed class PanelStamp(long revision)
    {
        public long Revision { get; set; } = revision;
    }

    /// <summary>What the panel of a block shows, read from the song: the same key means the same panel.</summary>
    private sealed class KeepKey(string text, object?[] objects)
    {
        private string Text { get; } = text;

        private object?[] Objects { get; } = objects;

        public bool Same(KeepKey other) =>
            Text == other.Text && Objects.Length == other.Objects.Length && Objects.Zip(other.Objects).All(p => ReferenceEquals(p.First, p.Second));

        public static KeepKey? Of(PropertiesPanel panel, BlockNode node, TemplateSpec found, SongDocument? document)
        {
            if (document?.Parsed is not { } song || panel.SectionsOverride is not null) return null;
            if (ComponentLayout.DefinitionOf(song, node, found) is not null) return null;   // a component: its panel is always made again
            if (StudioPlugins.IsPluginBlock(node.Type)) return null;   // a plugin: its controls come from the catalog
            if (BlockText(song, node) is not { } own) return null;
            StringBuilder key = new();
            key.Append(node.Name).Append('\n').Append(node.Type).Append('\n').Append(own);
            foreach (Parameter p in node.Parameters) key.Append(p.Name).Append('=').Append(p.Value).Append('\n');
            if (song.Project is { } project)
            {
                key.Append(project.Name).Append('|').Append(project.Tempo).Append('|').Append(project.MasterSeed).Append('|').Append(project.Ample)
                    .Append('|').Append(project.MeterNumerator).Append('/').Append(project.MeterDenominator).Append('\n');
            }

            SpecData spec = song.Spec ?? panel.specData!;
            if (KeyEdits.Has(found))
            {
                key.Append("sidechain ").Append(KeyEdits.Current(song, node.Name)).Append(':');
                foreach ((string block, string output) in KeyEdits.Candidates(song, spec, node.Name)) key.Append(block).Append('.').Append(output).Append(',');
                key.Append('\n');
            }

            if (HasTrack(found)) key.Append("track ").Append(TrackKey(song, spec, node.Name)).Append('\n');
            object? peaks = null;
            if (EffectPanels.Has(node.Type))
            {
                key.Append("live ").Append(Playback.FusePlan.For(song, spec, node.Name) is { Live.Count: 0 } cannot ? cannot.Why : string.Empty).Append('\n');
                peaks = document.InputPeaks(node.Name);
            }

            key.Append("looping ").Append(document.LoopingBlock == node.Name).Append('\n');
            key.Append("search ").Append(panel.search.Text.Trim()).Append('\n').Append(document.Path).Append('\n');
            object? servers = EngineChoice.Types.Contains(node.Type) ? panel.EngineServersOf?.Invoke() : null;
            object? seeds = found.Dynamic ? document.Controls : null;
            return new KeepKey(key.ToString(), [peaks, servers, seeds]);
        }

        // the lines of the block in the song (its header to its closing brace); null when they cannot be found
        private static string? BlockText(AmpleDocument song, BlockNode node)
        {
            IReadOnlyList<string> lines = song.Lines;
            int header = HeaderIndex(lines, node);
            if (header < 0) return null;
            int close = node.CloseLine < 0 ? header : node.CloseLine - (node.Line - header);
            if (close < header || close >= lines.Count) return null;
            return string.Join('\n', lines.Skip(header).Take(close - header + 1)) + "\n";
        }

        // the parser counts lines from 0 or from 1: the header is the one of the two that names the block
        private static int HeaderIndex(IReadOnlyList<string> lines, BlockNode node)
        {
            string name = node.RawName.Length > 0 ? node.RawName : node.Name;
            foreach (int at in new[] { node.Line, node.Line - 1 })
            {
                if (at >= 0 && at < lines.Count && lines[at].Contains(name, StringComparison.Ordinal) && lines[at].Contains(node.Type, StringComparison.Ordinal)) return at;
            }

            return -1;
        }
    }
}
