using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;

namespace Ample.Stairway.UiTests;

/// <summary>B4: a group of the board collapses to one card from the menu of one of its blocks, and expands again from the menu of the card.</summary>
public sealed class GroupCardUiTests
{
    [UiFact]
    public void A_group_collapses_to_one_card_and_expands_again()
    {
        // the group is made through the board (Ctrl+A, then "Group 2 blocks"): AMPLE_STUDIO_SHOT_GROUP only works with --shot, so it never made a group here
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        AutomationElement board = studio.WaitFor("Block board");
        studio.Main.SetForeground();
        string first = studio.ChooseBlock();
        AutomationElement card = board.FindFirstDescendant(studio.By.ByName(first)) ?? throw new InvalidOperationException("no card " + first);
        // exactly two blocks are chosen with the SelectionItem pattern: the starter song has more than two blocks (4 on the VM), so Ctrl+A gave "Group 4 blocks"
        foreach (AutomationElement each in board.FindAllChildren(studio.By.ByControlType(FlaUI.Core.Definitions.ControlType.ListItem))
            .Where(c => c.Name != first).Take(1).Prepend(card))
        {
            each.Patterns.SelectionItem.Pattern.AddToSelection();
        }

        int chosen = board.Patterns.Selection.Pattern.Selection.Value.Length;
        UiAssert.True(chosen == 2, $"{chosen} block(s) chosen after AddToSelection, 2 wanted");
        Mouse.RightClick(card.GetClickablePoint());
        AutomationElement group2 = Retry.WhileNull(() => studio.FindAnywhere("Group 2 blocks"), TimeSpan.FromSeconds(5)).Result
            ?? throw new TimeoutException($"no 'Group 2 blocks' in the menu of {first} ({board.Patterns.Selection.Pattern.Selection.Value.Length} chosen)");
        group2.AsMenuItem().Invoke();
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().Contains("Made Group 1", StringComparison.Ordinal), TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result, studio.StatusText());
        card = Retry.WhileNull(() => board.FindFirstDescendant(studio.By.ByName(first)), TimeSpan.FromSeconds(5)).Result
            ?? throw new InvalidOperationException("no card " + first + " after grouping");
        Mouse.RightClick(card.GetClickablePoint());
        AutomationElement collapse = Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByName("Collapse Group 1 to one card")) ??
            studio.FindAnywhere("Collapse Group 1 to one card"), TimeSpan.FromSeconds(5)).Result
            ?? throw new TimeoutException("no 'Collapse Group 1 to one card' in the menu: " + studio.StatusText());
        collapse.AsMenuItem().Invoke();
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().Contains("Collapsed the group", StringComparison.Ordinal), TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result, studio.StatusText());
        AutomationElement group = Retry.WhileNull(() => board.FindFirstDescendant(studio.By.ByName("group-1")), TimeSpan.FromSeconds(5)).Result!;
        Mouse.RightClick(group.GetClickablePoint());
        AutomationElement expand = Retry.WhileNull(() => studio.FindAnywhere("Expand Group 1"), TimeSpan.FromSeconds(5)).Result!;
        expand.AsMenuItem().Invoke();
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().Contains("Expanded the group", StringComparison.Ordinal), TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result, studio.StatusText());
    }
}
