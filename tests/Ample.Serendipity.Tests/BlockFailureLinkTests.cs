using System.Windows;

namespace Ample.Serendipity.Tests;

/// <summary>BL4: the red light of a failed card is a button that leads to the Build Log.</summary>
public sealed class BlockFailureLinkTests
{
    [Fact]
    public void The_hit_box_of_the_light_covers_the_light_and_stays_inside_the_card_header()
    {
        Point card = new(100, 50);
        Rect hit = BlockGraphView.LedRect(card);
        Point drawn = new(card.X + 14, card.Y + (BlockGraph.HeadHeight / 2));   // where the light is drawn
        Assert.True(hit.Contains(drawn));
        Assert.True(hit.Top >= card.Y);
        Assert.True(hit.Bottom <= card.Y + BlockGraph.HeadHeight + 4);
        Assert.False(hit.Contains(new Point(card.X + BlockGraph.NodeWidth - 20, card.Y + 15)));   // not the power ring on the right
    }
}
