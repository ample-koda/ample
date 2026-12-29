using System.Windows.Controls;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>Layers: another instrument on the same notes.</summary>
public sealed partial class SongDocument
{
    /// <summary>Lets another instrument play the notes of a block as well, as one step of Undo.</summary>
    /// <param name="block">The block.</param>
    /// <param name="type">The type of the new instrument.</param>
    /// <returns>The new block, or null when it was refused.</returns>
    internal string? AddLayer(string block, string type)
    {
        if (Refused("Add a layer")) return null;
        SongEditResult? made = EditSong((t, c) => Layers.Add(t, c, block, type), $"Added a layer to {block}.");
        if (made is not { Ok: true } || made.Selection?.Names is not [string name, ..]) return null;
        Announce(name, made.Summary);
        return name;
    }

    /// <summary>The chosen block, when a type can play its notes as well.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The block, or null.</returns>
    internal string? LayerFor(string type) =>
        !IsReadOnly && Parsed is { } doc && doc.Blocks.FirstOrDefault(b => b.Name == ChosenBlock) is { } node && Layers.HasNotes(node) && Layers.PlaysNotes(doc.Spec ?? session.Spec, type)
            ? node.Name : null;

    /// <summary>The instruments that can play the notes of a block too, in the groups of the menu Add instrument.</summary>
    /// <param name="menu">The menu.</param>
    /// <param name="block">The block.</param>
    /// <param name="free">Whether the song can be changed.</param>
    private void AddLayerItems(ItemsControl menu, string block, bool free)
    {
        if (Parsed is not { } doc || doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node || !Layers.HasNotes(node)) return;
        SpecData spec = doc.Spec ?? session.Spec;
        MenuItem all = new() { Header = "Add a layer", IsEnabled = free };
        foreach ((string group, IReadOnlyList<(string Type, string Title, string About)> types) in InstrumentGroups.Of(spec))
        {
            (string Type, string Title, string About)[] fit = [.. types.Where(t => Layers.PlaysNotes(spec, t.Type))];
            if (fit.Length == 0) continue;
            if (all.Items.Count > 0) all.Items.Add(new Separator());
            foreach ((string type, string title, string about) in fit)
            {
                MenuItem item = new() { Header = title, ToolTip = about.Length > 0 ? about : null };
                item.Click += (_, _) => AddLayer(block, type);
                all.Items.Add(item);
            }
        }

        if (all.Items.Count > 0) menu.Items.Add(all);
    }
}
