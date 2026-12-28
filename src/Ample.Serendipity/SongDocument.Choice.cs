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
    private string? arrivingClip;   // the clip a take went into, until the view that is open showed it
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

    // the clip a take went into, once every view has the song: the views get it one after another, the playlist last
    private void ShowArrived()
    {
        if (arrivingClip is not { } came || !HasBlock(came)) return;
        arrivingClip = null;
        ShowInThisView(came);
    }

    // the blocks a take adds are chosen on the board and in view. The keys go to a new instrument, for it is the sound that was played; else they stay where they are
    private void ShowAdded(string before, string after, string clip)
    {
        arrivingClip = clip;
        AmpleDocument now = session.Parse(after);
        HashSet<string> had = [.. session.Parse(before).Blocks.Select(b => b.Name)];
        string? player = MidiLive.LiveSounds.PlayerOf(now, clip)?.Name;
        arrivingPlayer = player is not null && !had.Contains(player) ? player : null;
        arriving = [.. now.Blocks.Select(b => b.Name).Where(n => !had.Contains(n))];
        if (arriving.Count > 0) board.SelectWhenShown([.. arriving, .. (arrivingPlayer ?? chosen) is { } last ? [last] : Array.Empty<string>()]);
    }

    /// <summary>Gets the line of the text the caret is on (for a test).</summary>
    internal string SourceLine => editor.Text[editor.CaretIndex..].Split('\n')[0];

    /// <summary>Gets the block whose notes the piano roll shows (for a test).</summary>
    internal string? RollShows => rollBlock ?? rollWritten;

    /// <summary>Brings a block into view in the view that is open, and leaves the keys where they are.</summary>
    /// <param name="block">The block.</param>
    internal void ShowInThisView(string block)
    {
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return;
        switch (ViewIndex)
        {
            case 0:
                board.BringIntoView([block]);
                break;
            case 1:
                int line = Math.Clamp(node.Line, 0, Math.Max(0, editor.LineCount - 1));
                editor.CaretIndex = Math.Max(0, editor.GetCharacterIndexFromLineIndex(line));
                editor.ScrollToLine(line);
                break;
            case 3:
                if (rollBlock == block || rollWritten == block) break;
                pinnedRoll = block;   // the keys stay on their instrument, so the roll is kept on the clip
                ShowRoll();
                break;
            case PlaylistIndex or LanesIndex or MixerIndex:   // the playlist can stand beside the rack and the mixer
                if (tracksMode) tracksView?.ShowClip(block);
                else playlist.ShowClip(block);
                break;
        }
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
