using System.IO;
using System.Windows.Input;

namespace Ample.Serendipity.Tests;

/// <summary>The position slider seeks on its keys and on UI Automation; a value change alone never seeks (a drag ends on the release, as in main).</summary>
public sealed class SeekPolicyValueChangeTests
{
    [Theory]
    [InlineData(Key.Right, 10, 20, 15)]
    [InlineData(Key.Left, 10, 20, 5)]
    [InlineData(Key.Left, 3, 20, 0)]
    [InlineData(Key.PageUp, 10, 20, 20)]
    [InlineData(Key.PageDown, 10, 20, 0)]
    [InlineData(Key.PageUp, 1, 60, 16)]
    [InlineData(Key.Home, 10, 20, 0)]
    [InlineData(Key.End, 10, 20, 20)]
    public void A_key_jumps_by_five_or_fifteen_seconds(Key key, double value, double max, double expected) =>
        Assert.Equal(expected, SeekPolicy.KeyTarget(key, value, max));

    [Fact]
    public void A_key_that_is_not_for_the_slider_does_not_jump() => Assert.Null(SeekPolicy.KeyTarget(Key.A, 10, 20));

    private static string Source(string file)
    {
        return File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity", file)).Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    [Fact]
    public void The_value_change_handler_seeks_only_while_dragging_live_and_the_keys_and_UIA_call_the_seek()
    {
        string text = Source("MainWindow.xaml.cs");
        int at = text.IndexOf("private void PositionValueChanged", StringComparison.Ordinal);
        string handler = text[at..text.IndexOf("\n    }\n", at, StringComparison.Ordinal)];
        // the wiring of the handler (SeekPolicy itself is tested in SeekPolicyTests): its shape, not the names of its locals (#2538)
        Assert.Matches(@"if\s*\(\s*!seeking\s*\|\|\s*!SeekPolicy\.ScrubsLive\([^;]*\)\s*\)\s*return\s*;", handler);
        string key = text[text.IndexOf("private void PositionKeyDown", StringComparison.Ordinal)..];
        key = key[..key.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.Contains("SeekTo(target);", key, StringComparison.Ordinal);
        Assert.Contains("e.Handled = true;", key, StringComparison.Ordinal);
        Assert.Contains("private void PositionUiaSeek(double seconds) => SeekTo(seconds);", text, StringComparison.Ordinal);
        Assert.Contains("owner.RaiseUiaSeek(value);", Source("PositionSlider.cs"), StringComparison.Ordinal);
        Assert.Contains("PreviewKeyDown=\"PositionKeyDown\"", Source("MainWindow.xaml"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_drag_holds_the_line_and_its_end_jumps_in_both_windows()
    {
        string text = Source("MainWindow.xaml.cs");
        Assert.Contains("private void PositionPressed() => seeking = true;", text, StringComparison.Ordinal);
        Assert.Contains("private void PositionLetBe() => seeking = false;", text, StringComparison.Ordinal);
        Assert.Contains("seeking = false;\n        SeekTo(seconds);", text, StringComparison.Ordinal);
        Assert.Contains("DragBegan=\"PositionPressed\" DragDone=\"PositionReleased\" DragCancelled=\"PositionLetBe\"", Source("MainWindow.xaml"), StringComparison.Ordinal);
        string second = Source("MainWindow.FloatingHeader.cs");
        foreach (string wire in new[] { "DragBegan += PositionPressed", "DragDone += PositionReleased", "DragCancelled += PositionLetBe" }) Assert.Contains(wire, second, StringComparison.Ordinal);
        Assert.DoesNotContain("Maximum=\"1\" SmallChange=\"5\"", Source("MainWindow.xaml"), StringComparison.Ordinal);
    }
}
