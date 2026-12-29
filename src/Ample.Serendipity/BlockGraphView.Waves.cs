using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>The waveform behind the text of a card, for the choices of <see cref="BlockWaves"/> that have no row of their own.</summary>
public sealed partial class BlockGraphView
{
    /// <summary>How strong the colour of what has played is, and the grey of the rest: soft, so the text on top stays easy to read.</summary>
    internal const byte LitAlpha = 0x3C, QuietAlpha = 0x1C;

    private static readonly Brush WaveQuiet = Frozen(new SolidColorBrush(StudioTheme.Argb(QuietAlpha, 0xD7, 0xD0, 0xE2)));
    private static readonly Brush WaveOnColour = Frozen(new SolidColorBrush(StudioTheme.Argb(0x38, 0, 0, 0)));   // on a head in the colour of a group
    private readonly Dictionary<string, (WavePeaks Peaks, string Choice, Size Size, Geometry Shape)> waveShapes = new(StringComparer.Ordinal);

    private readonly Dictionary<string, (WavePeaks[] Parts, WavePeaks Peaks)> groupWaves = new(StringComparer.Ordinal);

    // the waveform of the block that plays on its own: its colour up to the play position. It is not frozen, so the position moves without a new draw of the board and stays behind the text
    private readonly GradientStop litEnd = new(), quietStart = new();
    private LinearGradientBrush? litBrush;
    private double soloPart;

    /// <summary>Gets or sets how far the block that plays on its own is (0 to 1).</summary>
    internal double SoloPart
    {
        get => soloPart;
        set => soloPart = litEnd.Offset = quietStart.Offset = value;
    }

    private LinearGradientBrush LitBrush(Brush ink, Brush quiet, double width)
    {
        Color on = ink is SolidColorBrush solid ? solid.Color : Colors.White;
        litEnd.Color = Color.FromArgb(LitAlpha, on.R, on.G, on.B);
        quietStart.Color = ((SolidColorBrush)quiet).Color;
        litBrush ??= new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), GradientStops = { litEnd, quietStart } };
        litBrush.EndPoint = new Point(width, 0);
        return litBrush;
    }

    /// <summary>The waveform of a block as its card shows it, from the left top of <see cref="WaveWellRect"/>, with the colour of the block.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The shape and the colour, or null when the card shows none or has a row for it.</returns>
    internal (Geometry Shape, Brush Ink)? WaveOnCard(string block)
    {
        if (!ShowWaveforms || zoom < 0.3 || !derived.ByName.TryGetValue(block, out GraphNode? node) || ChoiceOf(node) == Ample.Storage.Projects.ProjectBlockWaves.Row) return null;
        if (PeaksOf(node) is not { } peaks) return null;
        Size size = WellRect(node, Where(node)).Size;
        string choice = ChoiceOf(node);
        if (!waveShapes.TryGetValue(block, out var made) || !ReferenceEquals(made.Peaks, peaks) || made.Choice != choice || made.Size != size)
            waveShapes[block] = made = (peaks, choice, size, BlockWaves.Shape(choice, peaks, size));
        return (made.Shape, RoleOf(node.Category).Frame.Brush);
    }

    // a group card has no row for a waveform: it is in its head then
    private static string ChoiceOf(GraphNode node) => BlockWaves.InRow && node.IsGroupPart ? Ample.Storage.Projects.ProjectBlockWaves.Head : BlockWaves.Choice;

    // the waveform of a block, or for a group card that of the blocks that make its sound
    private WavePeaks? PeaksOf(GraphNode node)
    {
        if (node.HasAudio) return waves.TryGetValue(node.Name, out (WavePeaks Peaks, StreamGeometry Shape) own) ? own.Peaks : null;
        WavePeaks[] parts = [.. node.Heard.Where(waves.ContainsKey).Select(b => waves[b].Peaks)];
        if (parts.Length < 2) return parts.FirstOrDefault();
        if (!groupWaves.TryGetValue(node.Name, out var made) || !made.Parts.SequenceEqual(parts, ReferenceEqualityComparer.Instance))
            groupWaves[node.Name] = made = (parts, WavePeaks.Together(parts));
        return made.Peaks;
    }

    // the small text of a card with a waveform behind it is lighter
    private bool TextOverWave(string block) => BlockWaves.Choice != Ample.Storage.Projects.ProjectBlockWaves.Head && !BlockWaves.InRow && WaveOnCard(block) is not null;

    private void DrawWaveOnCard(DrawingContext dc, GraphNode node, Point p, bool coloured)
    {
        if (WaveOnCard(node.Name) is not { } wave) return;
        Rect at = WellRect(node, p);
        dc.PushTransform(new TranslateTransform(at.X, at.Y));
        Brush quiet = coloured && ChoiceOf(node) == Ample.Storage.Projects.ProjectBlockWaves.Head ? WaveOnColour : WaveQuiet;
        dc.DrawGeometry(node.Name == soloBlock ? LitBrush(wave.Ink, quiet, at.Width) : quiet, null, wave.Shape);
        dc.Pop();
    }

    // the play button in the head, in the place and the colour of the light it stands for
    private void DrawHeadPlay(DrawingContext dc, GraphNode node, Point p)
    {
        Rect play = PlayRect(node, p);
        bool sounds = node.Name == soloBlock, metal = StudioMaterials.On;
        if (metal && sounds) StudioMaterials.Key(dc, play, StudioMaterials.Green);
        else DrawCardButton(dc, play, hoverButton2 == (node.Name, "play"), 4);
        Brush light = Plays(node) ? LedOn : LedOf(buildStates.GetValueOrDefault(node.Name));
        Brush ink = sounds && metal ? StudioMaterials.DarkInkBrush : ReferenceEquals(light, LedOff) ? PlayGlyph : light;
        double x = play.X + (play.Width / 2), y = play.Y + (play.Height / 2);
        if (sounds) dc.DrawRectangle(ink, null, new Rect(x - 3.5, y - 3.5, 7, 7));
        else
        {
            dc.PushTransform(new MatrixTransform(0.75, 0, 0, 0.75, x + 0.5, y));
            dc.DrawGeometry(ink, null, PlayTriangle);
            dc.Pop();
        }
    }

    // a card without a light in its head: the word of the state in the tool row leads to the failed line
    private static Rect FailedRect(GraphNode node, Point p)
    {
        Rect right = HasAvatar(node.Type) ? AvatarRect(p) : SourceRect(p);
        return new Rect(right.X - 60, right.Y, 56, right.Height);
    }

    /// <summary>Where a click on a card goes on from: only in the block that plays on its own, so a click that chooses a block makes no sound.</summary>
    /// <param name="block">The block of the card.</param>
    /// <param name="screen">Where the click is, in the view.</param>
    /// <returns>The block and the part (0 to 1), or null for a click that only chooses.</returns>
    internal (GraphNode Node, double Part)? JumpAt(string block, Point screen) =>
        !BlockWaves.InRow && block == soloBlock && WaveAt(screen) is { } at && at.Node.Name == block ? at : null;

    // the line of the play position, wide enough to take hold of
    private (GraphNode Node, double Part)? PlayLineAt(Point screen)
    {
        if (soloBlock is null || WaveAt(screen) is not { } at || at.Node.Name != soloBlock) return null;
        return Math.Abs(at.Part - SoloPart) * WellRect(at.Node, Where(at.Node)).Width * zoom <= 5 ? at : null;
    }
}
