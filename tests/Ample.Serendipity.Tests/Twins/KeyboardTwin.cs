using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The touch keyboard, twin of web/lib/virtual-keys.mjs.</summary>
public sealed class KeyboardTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "keyboard";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["isBlack"] = a => VirtualKeys.IsBlack(a.Whole("pitch")),
        ["pitchName"] = a => VirtualKeys.PitchName(a.Whole("pitch")),
        ["layout"] = a => VirtualKeys.Layout(a.Whole("first"), a.Whole("last")) is var (keys, whites)
            ? new JsonObject { ["keys"] = TwinVectors.List(keys, k => new JsonObject { ["pitch"] = k.Pitch, ["black"] = k.Black, ["white"] = k.White }), ["whites"] = whites }
            : null,
        ["rangeFor"] = a => Range(VirtualKeys.RangeFor(a.Whole("octave"), a.Whole("octaves"))),
        ["velocityAt"] = a => VirtualKeys.VelocityAt(a.Num("fraction"), a.Flag("fixed")),
        ["snapRange"] = a => Range(VirtualKeys.SnapRange(a.Whole("first"), a.Whole("last"))),
        ["moveRange"] = a => Range(VirtualKeys.MoveRange(a.Whole("first"), a.Whole("last"), a.Whole("delta"))),
        ["zoomRange"] = a => Range(VirtualKeys.ZoomRange(a.Whole("first"), a.Whole("last"), a.Flag("more"))),
        ["scales"] = _ => new JsonObject
        {
            ["scales"] = TwinVectors.Map(VirtualKeys.Scales.ToDictionary(s => s.Name, s => s.Steps), s => TwinVectors.List(s, i => i)),
            ["roots"] = TwinVectors.List(VirtualKeys.Roots, r => r),
        },
        ["scaleSet"] = a => VirtualKeys.ScaleSet(a.Whole("root"), a.Text("scale")) is { } set ? TwinVectors.List(Enumerable.Range(0, set.Length).Where(i => set[i]), i => i) : null,
        ["snapToScale"] = a => VirtualKeys.SnapToScale(a.Whole("pitch"), VirtualKeys.ScaleSet(a.Whole("root"), a.Text("scale"))),
        ["barAt"] = a => VirtualKeys.BarAt(a.Num("x"), a.Num("width"), a.Whole("bars")),
        ["quantize"] = a => Notes(VirtualKeys.Quantize(Read(a), a.Num("grid"))),
        ["takeBars"] = a => VirtualKeys.TakeBars(Read(a), a.Num("beatsPerBar")),
        ["selectBars"] = a => VirtualKeys.SelectBars(Read(a), a.Whole("from"), a.Whole("to"), a.Num("beatsPerBar")) is var (notes, bars)
            ? new JsonObject { ["notes"] = Notes(notes), ["bars"] = bars }
            : null,
    };

    private static JsonObject Range((int First, int Last) range) => new() { ["first"] = range.First, ["last"] = range.Last };

    private static List<ToolNote> Read(JsonObject a) => a.Items("notes", n => new ToolNote(n.Num("start"), n.Num("length"), n.Whole("pitch"), n.Whole("velocity")));

    private static JsonArray Notes(IReadOnlyList<ToolNote> notes) =>
        TwinVectors.List(notes, n => new JsonObject { ["start"] = n.Start, ["length"] = n.Length, ["pitch"] = n.Pitch, ["velocity"] = n.Velocity });
}
