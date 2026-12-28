using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Ample.Serendipity;

/// <summary>
/// The play position of a block that plays on its own (the play button of its card): a thin glowing line in the waveform well of the card and a soft shade over what was played.
/// It lies over the board like the play lights and moves on its own, so the board is not drawn again for every tick of the player.
/// </summary>
public sealed class BoardPlayheadLayer : Canvas
{
    private static readonly Brush HeadBrush = Freeze(new SolidColorBrush(StudioTheme.Rgb(0x5F, 0xB3, 0xFF)));
    private static readonly Brush PlayedBrush = Freeze(new SolidColorBrush(StudioTheme.Argb(0x38, 0x5F, 0xB3, 0xFF)));
    private readonly MatrixTransform transform = new();
    private readonly Rectangle played = new() { Fill = PlayedBrush, IsHitTestVisible = false };
    private readonly Rectangle head = new()
    {
        Fill = HeadBrush,
        Width = 2,
        IsHitTestVisible = false,
        Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = StudioTheme.Rgb(0x5F, 0xB3, 0xFF), BlurRadius = 6, ShadowDepth = 0, Opacity = 0.9 },
    };
    private BlockGraphView? board;
    private string? block;
    private double fraction;

    /// <summary>Initializes a new instance of the <see cref="BoardPlayheadLayer"/> class.</summary>
    public BoardPlayheadLayer()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        Canvas world = new() { RenderTransform = transform, IsHitTestVisible = false };
        world.Children.Add(played);
        world.Children.Add(head);
        Children.Add(world);
        played.Visibility = head.Visibility = Visibility.Collapsed;
    }

    /// <summary>Gets the block whose play position is shown, or null.</summary>
    public string? Block => block;

    /// <summary>Gets the part of the block that has played (0 to 1).</summary>
    public double Fraction => fraction;

    /// <summary>Follows a board: after each of its draws the line takes the place of the card again.</summary>
    /// <param name="view">The board.</param>
    public void Follow(BlockGraphView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (board is not null) board.Drawn -= Place;
        board = view;
        board.Drawn += Place;
    }

    /// <summary>Shows where a block that plays on its own is (null: none plays).</summary>
    /// <param name="name">The block.</param>
    /// <param name="part">The part that has played (0 to 1).</param>
    public void Show(string? name, double part)
    {
        block = name;
        fraction = Math.Clamp(double.IsFinite(part) ? part : 0, 0, 1);
        Place();
    }

    private void Place()
    {
        if (board is null || block is null || board.WaveWellRect(block) is not { } well)
        {
            played.Visibility = head.Visibility = Visibility.Collapsed;
            return;
        }

        transform.Matrix = board.BoardTransform;
        double x = well.X + (well.Width * fraction);
        SetLeft(played, well.X);
        SetTop(played, well.Y);
        played.Width = Math.Max(0, x - well.X);
        played.Height = well.Height;
        SetLeft(head, x - 1);
        SetTop(head, well.Y - 2);
        head.Height = well.Height + 4;
        head.Visibility = Visibility.Visible;
        board.SoloPart = fraction;
        played.Visibility = BlockWaves.InRow ? Visibility.Visible : Visibility.Collapsed;   // the board colours a waveform behind the text itself
    }

    private static T Freeze<T>(T freezable)
        where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
