using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The waveform on a card of the board, twin of web/lib/wave-shape.mjs and web/app/block-waves.js (BlockWaves).</summary>
public sealed class BlockWavesTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "block-waves";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["choices"] = _ => TwinVectors.List(BlockWaves.Choices, c => new JsonObject { ["value"] = c.Value, ["label"] = c.Label }),
        ["levels"] = a => TwinVectors.List(BlockWaves.Levels(Peaks(a), a.Whole("count")), v => TwinVectors.Of(v)),
        ["shape"] = a => Drawn(BlockWaves.Shape(a.Word("style"), Peaks(a), new Size(a.Num("width"), a.Num("height")))),
    };

    private static WavePeaks Peaks(JsonObject a)
    {
        List<float> pairs = a.Items("pairs", n => (float)TwinVectors.Number(n));
        return new WavePeaks([.. pairs.Where((_, i) => i % 2 == 0)], [.. pairs.Where((_, i) => i % 2 == 1)], 1);
    }

    // a figure with a line round it is the shape of the hills, one without is a box
    private static JsonObject Drawn(Geometry shape)
    {
        List<(bool Line, List<Point> Points)> figures = [.. PathGeometry.CreateFromGeometry(shape).Figures.Select(Read)];
        return figures is [{ Line: true } hills]
            ? new JsonObject { ["polygon"] = TwinVectors.List(hills.Points, p => Numbers(p.X, p.Y)) }
            : new JsonObject { ["boxes"] = TwinVectors.List(figures, f => Numbers(f.Points[0].X, f.Points[0].Y, f.Points[2].X - f.Points[0].X, f.Points[2].Y - f.Points[0].Y)) };
    }

    private static (bool Line, List<Point> Points) Read(PathFigure figure)
    {
        List<Point> points = [figure.StartPoint];
        foreach (PathSegment segment in figure.Segments) points.AddRange(segment is PolyLineSegment many ? many.Points : [((LineSegment)segment).Point]);
        return (figure.Segments[0].IsStroked, points);
    }

    private static JsonArray Numbers(params double[] values) => TwinVectors.List(values, v => TwinVectors.Of(v));
}
