using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The chosen block of the song (M25): one choice for the keys, Properties, the encoders and a take. The board shows it when it has a card for it. A block in a closed group has none, and
/// the choice stands all the same, until another block is chosen, the board is clicked beside the cards, or the block leaves the song.
/// </summary>
public sealed partial class SongDocument
{
    private string? chosen;
    private IReadOnlyList<string> arriving = [];   // blocks a take added, until the song was read again
    private string? arrivingPlayer;
    private string? onlyShown;   // the card the board has chosen beside the chosen block, to show what was added
    private bool settling;   // the board is being shown again: what it does to its selection is no choice of a person

    /// <summary>Gets the chosen block, or null.</summary>
    public string? ChosenBlock => chosen;

    // the board chose a card, or nothing
    private void BoardChose(string? block)
    {
        if (settling) return;
        onlyShown = null;
        if (block is null || !IsGroupName(block)) chosen = block;
        else if (chosen is not null) StatusChanged?.Invoke($"The keys still play {chosen}.");
        ShowHolder();
        ShowRoll();
        SelectionChanged?.Invoke(block);
    }

    // a block that the board has no card for (it is in a closed group, or the board does not have the last text yet)
    private void ChooseHidden(string block)
    {
        if (IsGroupName(block)) return;

        Quietly(() => board.SelectBlock(null));
        if (chosen == block) return;
        chosen = block;
        ShowHolder();
        ShowRoll();
        SelectionChanged?.Invoke(block);
    }

    // after the board was shown again: its card, the group that holds it, or no block any more
    private void KeepChoice()
    {
        if (arriving.Count > 0 && Parsed?.Blocks.Any(b => b.Name == arriving[0]) == true)
        {
            board.BringIntoView(arriving);
            (string? player, arriving) = (arrivingPlayer, []);
            bool other = player is not null && player != chosen;
            if (other) chosen = player;
            onlyShown = board.SelectedBlock != chosen ? board.SelectedBlock : null;
            if (other)
            {
                ShowHolder();
                ShowRoll();
                SelectionChanged?.Invoke(chosen);
            }
        }

        if (board.SelectedBlock is { } shown && shown != chosen && shown != onlyShown && !IsGroupName(shown))
        {
            BoardChose(shown);   // blocks that were just pasted are chosen when the board shows them
            return;
        }

        if (chosen is { } block)
        {
            if (HasCard(block))
            {
                if (board.SelectedBlock is null) Quietly(() => board.SelectBlock(block));
            }
            else if (Parsed is { } doc && doc.Blocks.All(b => b.Name != block) && doc.Diagnostics.All(d => d.Severity != Severity.Error))
            {
                // a song that is half typed has fewer blocks for a moment: only one without errors says that the block is gone
                chosen = null;
                ShowHolder();
                ShowRoll();
                SelectionChanged?.Invoke(null);
                return;
            }
        }

        ShowHolder();
    }

    // the blocks a take adds are chosen on the board and in view. The keys go to a new instrument, for it is the sound that was played; else they stay where they are
    private void ShowAdded(string before, string after, string clip)
    {
        AmpleDocument now = session.Parse(after);
        HashSet<string> had = [.. session.Parse(before).Blocks.Select(b => b.Name)];
        string? player = MidiLive.LiveSounds.PlayerOf(now, clip)?.Name;
        arrivingPlayer = player is not null && !had.Contains(player) ? player : null;
        arriving = [.. now.Blocks.Select(b => b.Name).Where(n => !had.Contains(n))];
        if (arriving.Count > 0) board.SelectWhenShown([.. arriving, .. (arrivingPlayer ?? chosen) is { } last ? [last] : Array.Empty<string>()]);
    }

    private void Quietly(Action act)
    {
        bool was = settling;
        settling = true;
        try
        {
            act();
        }
        finally
        {
            settling = was;
        }
    }

    private bool HasCard(string block) => shownBoard?.Nodes.Any(n => n.Name == block && !n.IsGroupPart) == true;

    // a group is no instrument: it is chosen for the board only
    private bool IsGroupName(string name) => IsGroupPart(name) || (LoadGroups().Any(g => g.Id == name) && Parsed?.Blocks.Any(b => b.Name == name) != true);

    private bool IsGroupCard(string name) => shownBoard?.Nodes.Any(n => n.Name == name && n.IsGroupPart) == true;

    private void ShowHolder() =>
        board.Holder = chosen is { } block && !HasCard(block) ? LoadGroups().FirstOrDefault(g => IsGroupCard(g.Id) && g.Members.Contains(block))?.Id : null;
}
