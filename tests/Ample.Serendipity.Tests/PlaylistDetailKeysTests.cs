using System.Windows.Input;

namespace Ample.Serendipity.Tests;

public sealed class PlaylistDetailKeysTests
{
    private static readonly PlaylistDetail Curve = new(PlaylistDetailKind.Curve, "v", "v gain")
    {
        Points = [new AutoPoint(1, -6), new AutoPoint(3, 0)],
        Range = new AutoRange(-60, 12, "dB"),
    };

    private static readonly PlaylistDetail Drums = new(PlaylistDetailKind.Drums, "d", "d patterns")
    {
        Sections = [new PatternSection("a", 4), new PatternSection("b", 2)],
    };

    [Fact]
    public void The_arrows_choose_and_move_a_point_of_a_curve()
    {
        Assert.Equal(1, PlaylistDetailKeys.Press(Curve, 0, Key.Right, ModifierKeys.None)!.Item);
        Assert.Equal(new AutoPoint(1, -5), PlaylistDetailKeys.Press(Curve, 0, Key.Up, ModifierKeys.Shift)!.Points![0]);
        Assert.Equal(3.25, PlaylistDetailKeys.Press(Curve, 1, Key.Right, ModifierKeys.Shift)!.Points![1].Bar);
        Assert.Equal(3, PlaylistDetailKeys.Press(Curve, 0, Key.Insert, ModifierKeys.None)!.Points!.Count + 0);
        Assert.Single(PlaylistDetailKeys.Press(Curve, 1, Key.Delete, ModifierKeys.None)!.Points!);
        Assert.Null(PlaylistDetailKeys.Press(Curve, 0, Key.Home, ModifierKeys.None));
    }

    [Fact]
    public void The_keys_move_size_repeat_and_remove_a_drum_section()
    {
        Assert.Equal(["b", "a"], PlaylistDetailKeys.Press(Drums, 0, Key.Right, ModifierKeys.Alt)!.Sections!.Select(s => s.Name));
        Assert.Equal(5, PlaylistDetailKeys.Press(Drums, 0, Key.Right, ModifierKeys.Shift)!.Sections![0].Bars);
        Assert.Equal(3, PlaylistDetailKeys.Press(Drums, 0, Key.Insert, ModifierKeys.None)!.Sections!.Count);
        Assert.Single(PlaylistDetailKeys.Press(Drums, 1, Key.Delete, ModifierKeys.None)!.Sections!);
    }
}
