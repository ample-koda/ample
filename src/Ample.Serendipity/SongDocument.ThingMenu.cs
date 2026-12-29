using System.Windows.Controls;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What the right-click menu of a block has everywhere: play it on its own, its colour, and where else it can be shown.</summary>
public sealed partial class SongDocument
{
    /// <summary>The items that show a block in another view. A view the song does not have now is left out.</summary>
    /// <param name="block">The block.</param>
    /// <param name="here">The view the menu is in, or null.</param>
    /// <returns>The items: Rack, Playlist, Mixer and Board, as they stand in the submenu Show in.</returns>
    internal IEnumerable<(string Header, string Gesture, Action Run)> ShowItems(string block, string? here)
    {
        if (HasLanes)
        {
            if (here != "Rack") yield return ("Rack", string.Empty, () => ShowBlockInRack(block));
            if (here != "Playlist") yield return ("Playlist", string.Empty, () => ShowBlockIn(block, LanePart.Playlist));
            if (here != "Mixer") yield return ("Mixer", string.Empty, () => ShowBlockIn(block, LanePart.Mixer));
        }

        if (here != "Board") yield return ("Board", string.Empty, () => ShowBlockOnBoard(block));
    }

    /// <summary>The colour of blocks, for their menu.</summary>
    /// <param name="blocks">The blocks: they all get the colour that is chosen, as one change.</param>
    /// <returns>The item, or null when none of them is a block of the song.</returns>
    internal MenuColourItem? ColourItem(params IReadOnlyList<string> blocks)
    {
        string[] own = [.. blocks.Where(b => ModelNow().Blocks.Any(n => n.Name == b))];
        if (own.Length == 0) return null;
        string?[] now = [.. own.Select(TintNow).Distinct()];
        return new(now.Length == 1 ? BlockTints.ColourOf(now[0]) : null, now.Any(t => t is not null), to => TintBlocks(own, to)) { IsEnabled = !session.ReadOnly };
    }

    /// <summary>Plays a block on its own; again stops it.</summary>
    /// <param name="block">The block.</param>
    internal void PlayAlone(string block) => BlockPlayRequested?.Invoke(block, null);

    private void TintBlocks(IReadOnlyList<string> blocks, string? tint)
    {
        if (blocks.Count == 1)
        {
            SetTint(blocks[0], tint);
            return;
        }

        EditSong(
            (text, context) => blocks.Aggregate(SongEditResult.Of(text), (made, b) => made.Ok ? Tinted(made.Text!, context, b, tint) : made),
            tint is null ? $"{blocks.Count} blocks have the colour of their kind." : $"Coloured {blocks.Count} blocks.");
    }

    // a block that makes sound can be heard on its own
    private bool Sounds(string type) => (Parsed?.Spec ?? session.Spec).Templates.TryGetValue(type, out TemplateSpec? template) && template.Outputs.Any(o => o.Type == "audio");

    private void ShowBlockIn(string block, LanePart part)
    {
        board.SelectBlock(block);
        ShowLane(part);
    }

    private void ShowBlockOnBoard(string block)
    {
        views.SelectedIndex = 0;
        board.SelectBlock(block);
        board.BringIntoView([block]);
    }

    private static void AddTo(ItemsControl to, IEnumerable<(string Header, string Gesture, Action Run)> items)
    {
        foreach ((string header, _, Action run) in items) AddTo(to, header, run);
    }
}
