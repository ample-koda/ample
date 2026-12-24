using System.Text.Json.Nodes;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Screens;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The messages of a Launchkey, twin of web/lib/launchkey.mjs.</summary>
public sealed class LaunchkeyTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "launchkey";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["send"] = a => Bytes(Send(a.Word("what"), a["args"]!.AsArray())),
        ["text"] = a => Bytes(LaunchkeyProtocol.CleanText(a.Text("text"))),
        ["read"] = Read,
        ["port"] = Port,
        ["colour"] = a => LaunchkeyProtocol.NearestColour((uint)a.Whole("rgb")),
        ["drumColour"] = a => LaunchkeyProtocol.DrumColour(a.Whole("note"), a.Flag("hit")),
        ["drumLook"] = a => DrumLook.Of(a.Whole("drum")) is var look
            ? new JsonObject { ["cell"] = look.Cell, ["name"] = look.Name, ["colour"] = "#" + look.Rgb.ToString("x6", System.Globalization.CultureInfo.InvariantCulture) } : null,
        ["drumNote"] = a => LaunchkeyProtocol.DrumNote(a.Whole("index")),
        ["bitmap"] = Bitmap,
        ["answer"] = a => LaunchkeyProtocol.IsBitmapAnswer([.. a.Items("bytes", b => (byte)b.GetValue<int>())]),
        ["profile"] = Profile,
    };

    /// <summary>The name of a value as the web writes it.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The name with a small first letter.</returns>
    internal static string Small(object value) => value.ToString() is { Length: > 0 } s ? char.ToLowerInvariant(s[0]) + s[1..] : string.Empty;

    // a picture with a few pixels lit: its length, its ends and the bytes of the picture that are not 0
    private static JsonObject Bitmap(JsonObject a)
    {
        PixelCanvas canvas = new(128, 64);
        foreach (JsonNode? at in a["lit"]!.AsArray()) canvas.Set(at![0]!.GetValue<int>(), at[1]!.GetValue<int>());
        byte[] message = new byte[LaunchkeyProtocol.BitmapBytes];
        LaunchkeyProtocol.Bitmap(a.Flag("mini"), a.Whole("target"), canvas, message);
        IEnumerable<int> set = Enumerable.Range(8, message.Length - 9).Where(i => message[i] != 0);
        return new()
        {
            ["length"] = message.Length,
            ["head"] = Bytes(message[..8]),
            ["end"] = (int)message[^1],
            ["bytes"] = TwinVectors.List(set, i => new JsonArray(i, (int)message[i])),
        };
    }

    private static JsonObject Profile(JsonObject a)
    {
        LaunchkeyProfiles names = new(a.Fields("chosen"));
        string port = a.Word("port");
        JsonObject said = new() { ["choice"] = names.ChoiceFor(port), ["name"] = LaunchkeyProfiles.Recognised(port) };
        if (names.PortOf(port) is not { } part) return said;
        said["role"] = Small(part.Role);
        said["mini"] = part.Mini;
        return said;
    }

    private static JsonArray Bytes(byte[] bytes) => TwinVectors.List(bytes, b => JsonValue.Create((int)b));

    private static byte[] Send(string what, JsonArray args)
    {
        bool Flag(int i) => args[i]!.GetValue<bool>();
        int Whole(int i) => args[i]!.GetValue<int>();
        string Word(int i) => args[i]!.GetValue<string>();
        LaunchkeyLight Light(int i) => Enum.Parse<LaunchkeyLight>(Word(i), true);
        return what switch
        {
            "daw" => LaunchkeyProtocol.Daw(Flag(0)),
            "drums" => LaunchkeyProtocol.Drums(Flag(0)),
            "setPadMode" => LaunchkeyProtocol.SetPadMode(Whole(0)),
            "askPadMode" => LaunchkeyProtocol.AskPadMode(),
            "askKnobMode" => LaunchkeyProtocol.AskKnobMode(),
            "pad" => LaunchkeyProtocol.Pad(Whole(0), Whole(1), Light(2)),
            "drumPad" => LaunchkeyProtocol.DrumPad(Whole(0), Whole(1), Light(2)),
            "button" => LaunchkeyProtocol.Button(Enum.Parse<LaunchkeyButton>(Word(0), true), Whole(1)),
            "knob" => LaunchkeyProtocol.Knob(Whole(0), Whole(1)),
            "padRgb" => LaunchkeyProtocol.PadRgb(Flag(0), Whole(1), Whole(2), Whole(3), Whole(4)),
            "layout" => LaunchkeyProtocol.Layout(Flag(0), Whole(1), Whole(2)),
            "show" => LaunchkeyProtocol.Show(Flag(0), Whole(1)),
            "hide" => LaunchkeyProtocol.Hide(Flag(0), Whole(1)),
            "text" => LaunchkeyProtocol.Text(Flag(0), Whole(1), Whole(2), Word(3)),
            _ => throw new ArgumentException("no message " + what),
        };
    }

    private static JsonObject? Read(JsonObject a)
    {
        LiveMidiKind kind = a.Word("kind") switch
        {
            "on" => LiveMidiKind.NoteOn,
            "off" => LiveMidiKind.NoteOff,
            "pressure" => LiveMidiKind.PolyPressure,
            _ => LiveMidiKind.Control,
        };
        if (LaunchkeyProtocol.Read(kind, a.Whole("channel"), a.Whole("number"), a.Whole("value")) is not { } e) return null;
        JsonObject said = new() { ["type"] = Small(e.Kind), ["value"] = e.Value };
        if (e.Kind == LaunchkeyEventKind.Button) said["name"] = Small((LaunchkeyButton)e.Index);
        else if (e.Kind is not (LaunchkeyEventKind.PadMode or LaunchkeyEventKind.KnobMode)) said["index"] = e.Index;
        return said;
    }

    private static JsonObject? Port(JsonObject a) =>
        LaunchkeyProtocol.PortOf(a.Text("name")) is { } p ? new() { ["role"] = Small(p.Role), ["mini"] = p.Mini, ["device"] = p.Device } : null;
}
