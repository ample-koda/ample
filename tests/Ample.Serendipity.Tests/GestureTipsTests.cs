using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>Q3: a tip shows the first few times a gesture is possible, once per session, never after Got it, and not at all when tips are off.</summary>
public sealed class GestureTipsTests
{
    [Fact]
    public void A_tip_shows_at_most_three_times_and_once_per_session()
    {
        TipSettings tips = new();
        for (int session = 0; session < GestureTips.TimesShown; session++)
        {
            HashSet<string> seen = [];
            GestureTip? tip = GestureTips.Next(tips, "koda-moved", seen);
            Assert.Equal("koda-aim", tip?.Id);
            seen.Add(tip!.Id);
            GestureTips.MarkShown(tips, tip);
            Assert.Null(GestureTips.Next(tips, "koda-moved", seen));   // not again in the same session
        }

        Assert.Null(GestureTips.Next(tips, "koda-moved", new HashSet<string>()));   // shown three times: done
    }

    [Fact]
    public void The_tips_of_a_moment_come_one_after_the_other()
    {
        TipSettings tips = new();
        HashSet<string> seen = [];
        List<string> order = [];
        while (GestureTips.Next(tips, "block-chosen", seen) is { } tip)
        {
            order.Add(tip.Id);
            seen.Add(tip.Id);
        }

        Assert.Equal(["board-shift-add", "board-double-click", "board-drop-file"], order);
    }

    [Fact]
    public void Got_it_and_no_more_tips_are_kept_and_reset_brings_them_back()
    {
        TipSettings tips = new();
        GestureTips.Dismiss(tips, GestureTips.Find("board-shift-add")!);
        Assert.Equal("board-double-click", GestureTips.Next(tips, "block-chosen", new HashSet<string>())?.Id);
        tips.On = false;
        Assert.Null(GestureTips.Next(tips, "view-roll", new HashSet<string>()));
        GestureTips.Reset(tips);
        Assert.Equal("board-shift-add", GestureTips.Next(tips, "block-chosen", new HashSet<string>())?.Id);
    }

    [Fact]
    public void The_tip_settings_survive_a_save_and_odd_values_are_cleaned()
    {
        string file = Path.Combine(Path.GetTempPath(), "ample-tips-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            StudioSettings settings = new();
            settings.Tips.Shown["koda-aim"] = 2;
            settings.Tips.Dismissed.Add("roll-alt-wheel");
            Assert.True(settings.Save(file));
            StudioSettings read = StudioSettings.Load(file);
            Assert.Equal(2, read.Tips.Shown["koda-aim"]);
            Assert.Equal(["roll-alt-wheel"], read.Tips.Dismissed);

            File.WriteAllText(file, "{\"Tips\":{\"On\":true,\"Shown\":{\"koda-aim\":999,\"unknown\":1},\"Dismissed\":[\"x\",\"koda-aim\",\"koda-aim\"]}}");
            read = StudioSettings.Load(file);
            Assert.Equal(GestureTips.TimesShown, read.Tips.Shown["koda-aim"]);
            Assert.False(read.Tips.Shown.ContainsKey("unknown"));
            Assert.Equal(["koda-aim"], read.Tips.Dismissed);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Every_moment_of_a_tip_is_known_and_every_view_moment_has_a_tip()
    {
        Assert.All(GestureTips.All, t => Assert.Contains(t.Moment, GestureTips.Moments));
        Assert.Equal(GestureTips.All.Count, GestureTips.All.Select(t => t.Id).Distinct().Count());
        foreach (int view in new[] { 1, 2, 3, 4 }) Assert.Contains(GestureTips.All, t => t.Moment == GestureTips.MomentOfView(view));
        Assert.Null(GestureTips.MomentOfView(0));
    }
}
