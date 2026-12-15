using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity.Plugins;

/// <summary>
/// The avatar of a plugin (the Standard's avatar file): vector shapes whose numbers follow named values. Data only: nothing of the plugin runs here. The file is
/// read with limits (size, layers, depth, path length, number range) and anything unreadable is refused.
/// </summary>
public sealed class PluginAvatar : ILlamaRig
{
    private const int MaxLayers = 400;
    private const int MaxDepth = 4;
    private const int MaxPath = 2000;
    private const double MaxNumber = 5000;
    private static readonly string[] Names = ["mouth", "level", "pitch", "vibrato", "blink", "beat", "singing"];
    private readonly List<Layer> layers;
    private int count;

    private PluginAvatar(double width, double height, JsonElement list)
    {
        Width = width;
        Height = height;
        layers = Read(list, 0);
    }

    /// <summary>Gets the width of the picture in its own units.</summary>
    public double Width { get; }

    /// <summary>Gets the height of the picture in its own units.</summary>
    public double Height { get; }

    /// <summary>Gets the number of layers, groups included.</summary>
    public int Layers => count;

    /// <summary>Reads an avatar file.</summary>
    /// <param name="path">The file (already checked to lie in the plugin folder).</param>
    /// <returns>The avatar.</returns>
    /// <exception cref="InvalidDataException">The file is not acceptable.</exception>
    public static PluginAvatar Load(string path)
    {
        if (new FileInfo(path).Length > 256 * 1024) throw new InvalidDataException("The avatar file is too big.");
        return Parse(File.ReadAllText(path));
    }

    /// <summary>Reads the text of an avatar file.</summary>
    /// <param name="json">The text.</param>
    /// <returns>The avatar.</returns>
    /// <exception cref="InvalidDataException">The text is not acceptable.</exception>
    public static PluginAvatar Parse(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
            double width = doc.RootElement.GetProperty("width").GetDouble(), height = doc.RootElement.GetProperty("height").GetDouble();
            if (width is not (>= 10 and <= 2000) || height is not (>= 10 and <= 2000)) throw new InvalidDataException("The avatar has an unusable size.");
            return new PluginAvatar(width, height, doc.RootElement.GetProperty("layers"));
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("The avatar file cannot be read: " + ex.Message);
        }
    }

    /// <summary>The values the numbers of a layer follow.</summary>
    /// <param name="state">What the instrument does.</param>
    /// <param name="seconds">The time, for blinking and the swing.</param>
    /// <returns>The values by name.</returns>
    public static IReadOnlyDictionary<string, double> Values(LlamaState state, double seconds)
    {
        ArgumentNullException.ThrowIfNull(state);
        bool singing = state.Singing;
        return new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["singing"] = singing ? 1 : 0,
            ["level"] = singing ? state.Level : 0,
            ["mouth"] = singing ? Math.Clamp(state.Mouth * (0.4 + state.Level), 0, 1) : 0,
            ["pitch"] = singing && state.Pitch is { } p ? Math.Clamp((p - 36) / 60.0, 0, 1) : 0,
            ["vibrato"] = singing ? Math.Sin(seconds * 2 * Math.PI * 4) * state.Vibrato : 0,
            ["blink"] = !singing && seconds % 4.2 < 0.16 ? 1 : 0,
            ["beat"] = singing ? Math.Sin(seconds * 2 * Math.PI * 1.6) : 0,
        };
    }

    /// <summary>Draws the avatar into a box, keeping its proportions, at the bottom in the middle.</summary>
    /// <param name="dc">Where to draw.</param>
    /// <param name="box">The box.</param>
    /// <param name="state">What it shows.</param>
    /// <param name="seconds">The time.</param>
    public void Draw(DrawingContext dc, Rect box, LlamaState state, double seconds)
    {
        ArgumentNullException.ThrowIfNull(dc);
        double k = Math.Min(box.Width / Width, box.Height / Height);
        dc.PushTransform(new MatrixTransform(k, 0, 0, k, box.X + ((box.Width - (Width * k)) / 2), box.Y + box.Height - (Height * k)));
        Draw(dc, layers, Values(state, seconds));
        dc.Pop();
    }

    private static void Draw(DrawingContext dc, List<Layer> list, IReadOnlyDictionary<string, double> v)
    {
        foreach (Layer layer in list)
        {
            if (layer.When is { } when && v[when] <= 0) continue;
            if (layer.Unless is { } unless && v[unless] > 0) continue;
            switch (layer.Shape)
            {
                case "group":
                    dc.PushTransform(new TranslateTransform(layer.A.At(v), layer.B.At(v)));
                    dc.PushTransform(new RotateTransform(layer.C.At(v), layer.Pivot.X, layer.Pivot.Y));
                    Draw(dc, layer.Children, v);
                    dc.Pop();
                    dc.Pop();
                    break;
                case "ellipse":
                    dc.DrawEllipse(layer.Fill, layer.Pen, new Point(layer.A.At(v), layer.B.At(v)), Math.Max(0, layer.C.At(v)), Math.Max(0, layer.D.At(v)));
                    break;
                default:
                    dc.DrawGeometry(layer.Fill, layer.Pen, layer.Path);
                    break;
            }
        }
    }

    private List<Layer> Read(JsonElement list, int depth)
    {
        List<Layer> made = [];
        foreach (JsonElement e in list.EnumerateArray())
        {
            if (++count > MaxLayers) throw new InvalidDataException("The avatar has too many layers.");
            string shape = e.GetProperty("shape").GetString() ?? string.Empty;
            Layer layer = new() { Shape = shape, When = Name(e, "when"), Unless = Name(e, "unless"), Fill = Paint(e, "fill") };
            if (Paint(e, "stroke") is { } stroke)
            {
                double width = e.TryGetProperty("strokeWidth", out JsonElement w) ? Math.Clamp(w.GetDouble(), 0, 100) : 1;
                Pen pen = new(stroke, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                pen.Freeze();
                layer.Pen = pen;
            }

            switch (shape)
            {
                case "ellipse":
                    (layer.A, layer.B, layer.C, layer.D) = (Value(e, "cx"), Value(e, "cy"), Value(e, "rx"), Value(e, "ry"));
                    break;
                case "path":
                    string data = e.GetProperty("d").GetString() ?? string.Empty;
                    // only path commands and numbers: nothing else reaches the geometry reader
                    if (data.Length > MaxPath || data.Any(c => !(char.IsAsciiDigit(c) || "MmLlHhVvCcSsQqTtAaZz .,-".Contains(c, StringComparison.Ordinal))))
                    {
                        throw new InvalidDataException("A path of the avatar is not valid.");
                    }

                    Geometry geometry = Geometry.Parse(data);
                    geometry.Freeze();
                    layer.Path = geometry;
                    break;
                case "group":
                    if (depth >= MaxDepth) throw new InvalidDataException("The groups of the avatar are too deep.");
                    (layer.A, layer.B, layer.C) = (Value(e, "dx"), Value(e, "dy"), Value(e, "rotate"));
                    if (e.TryGetProperty("pivot", out JsonElement p)) layer.Pivot = new Point(Limit(p[0].GetDouble()), Limit(p[1].GetDouble()));
                    layer.Children = Read(e.GetProperty("layers"), depth + 1);
                    break;
                default:
                    throw new InvalidDataException($"The avatar has an unknown shape '{shape}'.");
            }

            made.Add(layer);
        }

        return made;
    }

    private static string? Name(JsonElement e, string property)
    {
        if (!e.TryGetProperty(property, out JsonElement value)) return null;
        string name = value.GetString() ?? string.Empty;
        return Names.Contains(name, StringComparer.Ordinal) ? name : throw new InvalidDataException($"The avatar uses an unknown value '{name}'.");
    }

    private static Brush? Paint(JsonElement e, string property)
    {
        if (!e.TryGetProperty(property, out JsonElement value)) return null;
        string text = value.GetString() ?? string.Empty;
        if (text.Length != 7 || text[0] != '#' || !int.TryParse(text.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out int rgb))
        {
            throw new InvalidDataException("A colour of the avatar is not #rrggbb.");
        }

        SolidColorBrush brush = new(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }

    private static double Limit(double x) => double.IsFinite(x) ? Math.Clamp(x, -MaxNumber, MaxNumber) : 0;

    private static Number Value(JsonElement e, string property)
    {
        if (!e.TryGetProperty(property, out JsonElement value)) return new Number(0, []);
        if (value.ValueKind == JsonValueKind.Number) return new Number(Limit(value.GetDouble()), []);
        double start = 0;
        List<(string, double)> parts = [];
        foreach (JsonProperty part in value.EnumerateObject())
        {
            if (part.Name == "base") start = Limit(part.Value.GetDouble());
            else if (Names.Contains(part.Name, StringComparer.Ordinal)) parts.Add((part.Name, Limit(part.Value.GetDouble())));
            else throw new InvalidDataException($"The avatar uses an unknown value '{part.Name}'.");
        }

        return new Number(start, parts);
    }

    private readonly record struct Number(double Base, List<(string Name, double Factor)> Parts)
    {
        public double At(IReadOnlyDictionary<string, double> v)
        {
            double x = Base;
            if (Parts is not null)
            {
                foreach ((string name, double factor) in Parts) x += factor * v[name];
            }

            return x;
        }
    }

    private sealed class Layer
    {
        public string Shape = string.Empty;
        public string? When, Unless;
        public Brush? Fill;
        public Pen? Pen;
        public Number A, B, C, D;
        public Geometry? Path;
        public Point Pivot;
        public List<Layer> Children = [];
    }
}
