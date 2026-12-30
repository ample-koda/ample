using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using Xunit.Abstractions;

namespace Ample.Serendipity.UiTests;

/// <summary>A group of the board is one card at the song level (as on the web); its menu hides its contents and opens it.</summary>
[StudioCloses]
public sealed class GroupCardUiTests(ITestOutputHelper output)
{
    // groups two blocks of the starter song through the board and its menu; gives the first block and the card
    private static (string First, AutomationElement Card) GroupTwo(StudioApp studio, AutomationElement board)
    {
        string first = studio.ChooseBlock();
        AutomationElement card = board.FindFirstDescendant(studio.By.ByName(first)) ?? throw new InvalidOperationException("no card " + first);
        foreach (AutomationElement each in board.FindAllChildren(studio.By.ByControlType(FlaUI.Core.Definitions.ControlType.ListItem))
            .Where(c => c.Name != first).Take(1).Prepend(card))
        {
            each.Patterns.SelectionItem.Pattern.AddToSelection();
        }

        AutomationElement group2 = studio.RightClickInFront(card, "Group 2 blocks");
        group2.AsMenuItem().Invoke();
        AutomationElement group = Retry.WhileNull(() => board.FindFirstDescendant(studio.By.ByName("group-1")), TimeSpan.FromSeconds(5)).Result
            ?? throw new InvalidOperationException("no card group-1 after grouping");
        return (first, group);
    }

    [RealInputUiFact]
    public void A_collapsed_point_shows_no_entry_and_a_drag_from_it_adds_no_link()
    {
        // real mouse input through the checked helper: runs on the test VM (AMPLE_STUDIO_UITESTS_REAL_INPUT=1)
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        AutomationElement board = studio.BlockBoard();
        (_, AutomationElement group) = GroupTwo(studio, board);
        AutomationElement collapse = studio.RightClickInFront(group, "Collapse ports");
        collapse.AsMenuItem().Invoke();
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().Contains("Collapsed the ports", StringComparison.Ordinal), TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result, studio.StatusText());
        studio.Menu("File", "Save");
        string song = Path.Combine(studio.ProjectFolder, "song.amplet");
        UiAssert.True(Retry.WhileFalse(() => StudioApp.TextOf(song).Contains("collapsedPorts true", StringComparison.Ordinal), TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result, "the view block does not hold collapsedPorts true after Save");
        string saved = StudioApp.TextOf(song);

        // the output point of a collapsed card: the right edge, 65 units below the top (PortsTop 56 + half a row of 18); the card is 220 units wide,
        // which gives the zoom (its height is not 82 units: a group card can be taller than its rows)
        group = Retry.WhileNull(() => board.FindFirstDescendant(studio.By.ByName("group-1")), TimeSpan.FromSeconds(5)).Result!;
        System.Drawing.Rectangle box = group.BoundingRectangle;
        double scale = box.Width / 220.0;
        System.Drawing.Point point = new(box.Right - 1, box.Top + (int)Math.Round(65 * scale));
        studio.MoveTo(point);
        bool no = Retry.WhileFalse(() => CursorIsNo(), TimeSpan.FromSeconds(3), TimeSpan.FromMilliseconds(100)).Result;
        if (!no && CursorIsSuppressed())
        {
            // there is no cursor to look at then, whatever the board asks for; the drag below is checked all the same
            output.WriteLine("Cursor not checked: Windows suppresses it in this session (no mouse). " + CursorReport(point, box));
        }
        else
        {
            UiAssert.True(no, "the cursor over a collapsed point is not No: " + CursorReport(point, box));
        }

        AutomationElement target = board.FindAllChildren(studio.By.ByControlType(FlaUI.Core.Definitions.ControlType.ListItem)).First(c => c.Name != "group-1");
        studio.Drag(point, target.GetClickablePoint());
        studio.Menu("File", "Save");
        Thread.Sleep(500);   // test-pattern-ok: a check that nothing changed; Save of an unchanged song writes nothing, so no event to wait for
        UiAssert.True(StudioApp.TextOf(song) == saved, "a drag from a collapsed point changed the song");
    }

    private static bool CursorIsNo()
    {
        CursorInfo info = new() { Size = System.Runtime.InteropServices.Marshal.SizeOf<CursorInfo>() };
        return GetCursorInfo(ref info) && info.Cursor == LoadCursor(IntPtr.Zero, 32648);   // IDC_NO
    }

    // CURSOR_SUPPRESSED and not shown: a session without a mouse, such as a VM that nobody looks at; a hidden cursor (0) is still a failure
    private static bool CursorIsSuppressed()
    {
        CursorInfo info = new() { Size = System.Runtime.InteropServices.Marshal.SizeOf<CursorInfo>() };
        return GetCursorInfo(ref info) && info.Flags == 2;
    }

    // what the cursor is and where, for a failure: the handles of No, Arrow and Hand to compare with
    private static string CursorReport(System.Drawing.Point point, System.Drawing.Rectangle box)
    {
        CursorInfo info = new() { Size = System.Runtime.InteropServices.Marshal.SizeOf<CursorInfo>() };
        bool read = GetCursorInfo(ref info);
        return $"read {read}, cursor {info.Cursor}, at {info.X},{info.Y}; no {LoadCursor(IntPtr.Zero, 32648)}, arrow {LoadCursor(IntPtr.Zero, 32512)}, "
            + $"hand {LoadCursor(IntPtr.Zero, 32649)}; flags {info.Flags} (0 hidden, 1 shown, 2 suppressed: a session without a mouse); point {point.X},{point.Y} of card {box}";
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct CursorInfo
    {
        public int Size;
        public int Flags;
        public IntPtr Cursor;
        public int X;
        public int Y;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetCursorInfo(ref CursorInfo info);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr LoadCursor(IntPtr instance, int name);

    [RealInputUiFact]
    public void A_group_is_one_card_that_hides_its_contents_and_opens()
    {
        // the group is made through the board (Ctrl+A, then "Group 2 blocks"): AMPLE_STUDIO_SHOT_GROUP only works with --shot, so it never made a group here
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        AutomationElement board = studio.BlockBoard();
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
        AutomationElement group2 = studio.RightClickInFront(card, "Group 2 blocks", output.WriteLine);
        group2.AsMenuItem().Invoke();
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().Contains("Made Group 1", StringComparison.Ordinal), TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result, studio.StatusText());
        // as on the web the group is one card at the song level: its blocks are not on the board
        AutomationElement group = Retry.WhileNull(() => board.FindFirstDescendant(studio.By.ByName("group-1")), TimeSpan.FromSeconds(5)).Result
            ?? throw new InvalidOperationException("no card group-1 after grouping");
        UiAssert.True(board.FindFirstDescendant(studio.By.ByName(first)) is null, first + " is still on the board at the song level");
        AutomationElement hide = studio.RightClickInFront(group, "Hide contents", output.WriteLine);
        hide.AsMenuItem().Invoke();
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().Contains("Hid the contents", StringComparison.Ordinal), TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result, studio.StatusText());
        group = Retry.WhileNull(() => board.FindFirstDescendant(studio.By.ByName("group-1")), TimeSpan.FromSeconds(5)).Result!;
        AutomationElement open = studio.RightClickInFront(group, "Open", output.WriteLine);
        open.AsMenuItem().Invoke();
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().Contains("Inside Group 1", StringComparison.Ordinal), TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result, studio.StatusText());
        UiAssert.True(Retry.WhileNull(() => board.FindFirstDescendant(studio.By.ByName(first)), TimeSpan.FromSeconds(5)).Result is not null,
            first + " is not on the board inside the group");
    }
}
