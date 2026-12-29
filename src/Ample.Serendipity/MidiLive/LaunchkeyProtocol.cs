using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ample.Serendipity.Screens;

namespace Ample.Serendipity.MidiLive;

/// <summary>How a light of the Launchkey shines.</summary>
public enum LaunchkeyLight
{
    /// <summary>Steady (channel 1, and 10 in Drum mode).</summary>
    Still,

    /// <summary>Flashing between its colour and this one, on the beat of the MIDI clock.</summary>
    Flash,

    /// <summary>Pulsing, over two beats of the MIDI clock.</summary>
    Pulse,
}

/// <summary>The buttons of the Launchkey.</summary>
public enum LaunchkeyButton
{
    /// <summary>Shift.</summary>
    Shift,

    /// <summary>The upper button right of the pads.</summary>
    Scene,

    /// <summary>The lower button right of the pads (Func).</summary>
    Func,

    /// <summary>The upper button left of the pads.</summary>
    Up,

    /// <summary>The lower button left of the pads.</summary>
    Down,

    /// <summary>Play.</summary>
    Play,

    /// <summary>Stop (the bigger models).</summary>
    Stop,

    /// <summary>Record.</summary>
    Record,

    /// <summary>The upper button right of the encoders.</summary>
    BankUp,

    /// <summary>The lower button right of the encoders.</summary>
    BankDown,
}

/// <summary>What a message of the DAW port says.</summary>
public enum LaunchkeyEventKind
{
    /// <summary>A pad in DAW mode: Index 0 to 15 from the top left, Value the velocity (0: let go).</summary>
    Pad,

    /// <summary>A pad in Drum mode, as <see cref="Pad"/>.</summary>
    Drum,

    /// <summary>Pressure on a pad in DAW mode.</summary>
    Press,

    /// <summary>Pressure on a pad in Drum mode.</summary>
    DrumPress,

    /// <summary>An encoder with a position: Index 0 to 7, Value 0 to 127.</summary>
    Knob,

    /// <summary>An encoder without a position (Transport): Value is the steps, clockwise is positive.</summary>
    Turn,

    /// <summary>A button: Index is a <see cref="LaunchkeyButton"/>, Value 1 for down and 0 for up.</summary>
    Button,

    /// <summary>The pads went to another mode: Value is the mode.</summary>
    PadMode,

    /// <summary>The encoders went to another mode: Value is the mode.</summary>
    KnobMode,
}

/// <summary>One thing that was done on the Launchkey.</summary>
/// <param name="Kind">What.</param>
/// <param name="Index">Which pad, encoder or button.</param>
/// <param name="Value">The value, in the unit of the kind.</param>
public readonly record struct LaunchkeyEvent(LaunchkeyEventKind Kind, int Index, int Value);

/// <summary>What the name of a port says.</summary>
/// <param name="Role">Keyboard for the first port, Control for the DAW port.</param>
/// <param name="Mini">Whether it is a Mini (another header of the system exclusive messages).</param>
/// <param name="Device">The name of the device without its port, the same for both ports.</param>
public sealed record LaunchkeyPortName(MidiPortRole Role, bool Mini, string Device);

/// <summary>
/// The messages of a Novation Launchkey MK4 (M25, LK8): bytes out, events in. Pure: no ports, no state. Every number comes from the "Launchkey MK4 Programmer's
/// Reference Guide", version 2.0; the page is behind it (p8). The twin of web/lib/launchkey.mjs; both are held to spec-tests/twins/launchkey.json.
/// </summary>
public static partial class LaunchkeyProtocol
{
    /// <summary>The pads.</summary>
    public const int Pads = 16;

    /// <summary>The encoders.</summary>
    public const int Knobs = 8;

    /// <summary>What a Launchkey Mini 37 MK4 says for the Drum mode while it sends the pads to this port (heard on the device, 2026-12-24); the guide has 1.</summary>
    private const int PadModeOwnDrum = 15;

    /// <summary>The mode of the pads that plays drums (p10).</summary>
    public const int PadModeDrum = 1;

    /// <summary>The mode of the pads that belongs to the DAW (p10).</summary>
    public const int PadModeDaw = 2;

    /// <summary>The Mixer mode of the encoders (p11).</summary>
    public const int KnobModeMixer = 1;

    /// <summary>The Plugin mode of the encoders (p11).</summary>
    public const int KnobModePlugin = 2;

    /// <summary>The Sends mode of the encoders (p11).</summary>
    public const int KnobModeSends = 4;

    /// <summary>The Transport mode of the encoders (p11).</summary>
    public const int KnobModeTransport = 5;

    /// <summary>The display that is shown while nothing else is (p17).</summary>
    public const int ScreenStill = 0x20;

    /// <summary>The display that comes up for a moment (p17).</summary>
    public const int ScreenMoment = 0x21;

    /// <summary>The display of the first encoder; the others follow it (p17).</summary>
    public const int ScreenKnob = 0x15;

    /// <summary>The pixels of a row of the display (p20).</summary>
    public const int ScreenWidth = 128;

    /// <summary>The rows of the display (p20).</summary>
    public const int ScreenHeight = 64;

    /// <summary>The bytes of a message with a picture: 8 before it, 64 rows of 19, and the end (p20).</summary>
    public const int BitmapBytes = 8 + (ScreenHeight * 19) + 1;

    /// <summary>The most characters of one text (the guide gives no limit).</summary>
    public const int MostText = 32;

    // the pads from the top left to the bottom right: their notes in DAW mode (p11) and in Drum mode (p12)
    private static readonly byte[] DawPads = [96, 97, 98, 99, 100, 101, 102, 103, 112, 113, 114, 115, 116, 117, 118, 119];
    private static readonly byte[] DrumPads = [40, 41, 42, 43, 48, 49, 50, 51, 36, 37, 38, 39, 44, 45, 46, 47];

    // The palette as the guide draws it (p15). The drawing is lightened: its darkest is 61h, so a colour is brought to the same scale before it is compared.
    private static readonly int[] Palette =
    [
        .. ("616161 B3B3B3 DDDDDD FFFFFF FFB3B3 FF6161 DD6161 B36161 FFF3D5 FFB361 DD8C61 B37661 FFEEA1 FFFF61 DDDD61 B3B361 "
            + "DDFFA1 C2FF61 A1DD61 81B361 C2FFB3 61FF61 61DD61 61B361 C2FFC2 61FF8C 61DD76 61B36B C2FFCC 61FFCC 61DDA1 61B381 "
            + "C2FFF3 61FFE9 61DDC2 61B396 C2F3FF 61EEFF 61C7DD 61A1B3 C2DDFF 61C7FF 61A1DD 6181B3 A18CFF 6161FF 6161DD 6161B3 "
            + "CCB3FF A161FF 8161DD 7661B3 FFB3FF FF61FF DD61DD B361B3 FFB3D5 FF61C2 DD61A1 B3618C FF7661 E9B361 DDC261 A1A161 "
            + "61B361 61B38C 618CD5 6161FF 61B3B3 8C61F3 CCB3C2 8C7681 FF6161 F3FFA1 EEFC61 CCFF61 76DD61 61FFCC 61E9FF 61A1FF "
            + "8C61FF CC61FC EE8CDD A17661 FFA161 DDF961 D5FF8C 61FF61 B3FFA1 CCFCD5 B3FFF6 CCE4FF A1C2F6 D5C2F9 F98CFF FF61CC "
            + "FFC261 F3EE61 E4FF61 DDCC61 B3A161 61BA76 76C28C 8181A1 818CCC CCAA81 DD6161 F9B3A1 F9BA76 FFF38C E9F9A1 D5EE76 "
            + "8181A1 F9F9D5 DDFCE4 E9E9FF E4D5FF B3B3B3 D5D5D5 F9FFFF E96161 AA6161 81F661 61B361 F3EE61 B3A161 EEC261 C27661")
            .Split(' ').Select(c => int.Parse(c, NumberStyles.HexNumber, CultureInfo.InvariantCulture)),
    ];

    private static readonly Dictionary<string, string> Alike = new(StringComparer.Ordinal)
    {
        // the four signs of the display itself (p19)
        ["□"] = "\u001B",
        ["■"] = "\u001C",
        ["♭"] = "\u001D",
        ["♥"] = "\u001E",
        ["❤"] = "\u001E",
        ["♯"] = "#",
        ["–"] = "-",
        ["—"] = "-",
        [((char)0x2212).ToString()] = "-",
        ["·"] = "-",
        ["•"] = "-",
        ["’"] = "'",
        ["‘"] = "'",
        ["“"] = "\"",
        ["”"] = "\"",
        ["…"] = "...",
        ["×"] = "x",
        ["±"] = "+/-",
        ["µ"] = "u",
        ["μ"] = "u",
        ["ø"] = "o",
        ["Ø"] = "O",
        ["æ"] = "ae",
        ["Æ"] = "AE",
        ["œ"] = "oe",
        ["Œ"] = "OE",
        ["ß"] = "ss",
        ["ł"] = "l",
        ["Ł"] = "L",
        ["đ"] = "d",
        ["Đ"] = "D",
        ["\t"] = " ",
        ["\u00A0"] = " ",
        ["\uFE0F"] = string.Empty,
    };

    /// <summary>DAW mode on or off (p8).</summary>
    /// <param name="on">On.</param>
    /// <returns>The message.</returns>
    public static byte[] Daw(bool on) => [0x9F, 0x0C, on ? (byte)0x7F : (byte)0x00];

    /// <summary>The Drum mode of the pads comes to the DAW port, or goes back to the first port (p12).</summary>
    /// <param name="on">To the DAW port.</param>
    /// <returns>The message.</returns>
    public static byte[] Drums(bool on) => [0xB6, 0x54, on ? (byte)0x01 : (byte)0x00];

    /// <summary>Puts the pads in a mode, as the person does with Shift and a pad (p10).</summary>
    /// <param name="mode"><see cref="PadModeDrum"/> or <see cref="PadModeDaw"/>.</param>
    /// <returns>The message.</returns>
    public static byte[] SetPadMode(int mode) => [0xB6, 0x1D, (byte)mode];

    /// <summary>Asks for the mode of the pads: a query is the same message on channel 8 (p21).</summary>
    /// <returns>The message.</returns>
    public static byte[] AskPadMode() => [0xB7, 0x1D, 0x00];

    /// <summary>Asks for the mode of the encoders (p21).</summary>
    /// <returns>The message.</returns>
    public static byte[] AskKnobMode() => [0xB7, 0x1E, 0x00];

    // The scales as the device lists them (user guide of the Mini 37, version 3, p34), with the names of the language. The guides print no numbers: they are the places in that list
    private static readonly string?[] DeviceScales =
    [
        "major", "minor", "dorian", "mixolydian", "lydian", "phrygian", "locrian", "whole-tone", "diminished-hw", "diminished-wh", "blues", "pentatonic-minor", "pentatonic-major",
        "harmonic-minor", null, null, null, "melodic-minor",
    ];

    /// <summary>The number of a scale on the device, or null for one that it does not have.</summary>
    /// <param name="id">The scale as the song text has it.</param>
    /// <returns>The number.</returns>
    public static int? ScaleNumber(string id) => Array.IndexOf(DeviceScales, id) is >= 0 and int at ? at : null;

    /// <summary>The root of the scale of the keys (feature controls, p21). It does not turn the scale on: that is the button of the person.</summary>
    /// <param name="root">The root, 0 for C.</param>
    /// <returns>The message.</returns>
    public static byte[] ScaleRoot(int root) => [0xB6, 0x3D, (byte)Math.Clamp(root, 0, 11)];

    /// <summary>The scale of the keys (feature controls, p21).</summary>
    /// <param name="number">A number of <see cref="ScaleNumber"/>.</param>
    /// <returns>The message.</returns>
    public static byte[] ScaleType(int number) => [0xB6, 0x3E, Byte(number)];

    /// <summary>The light of a pad in DAW mode (p11, p14).</summary>
    /// <param name="index">The pad, 0 to 15 from the top left.</param>
    /// <param name="colour">The palette number; 0 is off.</param>
    /// <param name="light">How it shines.</param>
    /// <returns>The message.</returns>
    public static byte[] Pad(int index, int colour, LaunchkeyLight light = LaunchkeyLight.Still) => [(byte)(0x90 + (int)light), At(DawPads, index), Byte(colour)];

    /// <summary>The light of a pad in Drum mode (p12, p14).</summary>
    /// <param name="index">The pad, 0 to 15 from the top left.</param>
    /// <param name="colour">The palette number; 0 is off.</param>
    /// <param name="light">How it shines.</param>
    /// <returns>The message.</returns>
    public static byte[] DrumPad(int index, int colour, LaunchkeyLight light = LaunchkeyLight.Still) => [(byte)(0x99 + (int)light), At(DrumPads, index), Byte(colour)];

    /// <summary>The light of a button: one colour, so a brightness, as a controller on channel 4 (p14).</summary>
    /// <param name="button">The button.</param>
    /// <param name="brightness">0 to 127.</param>
    /// <returns>The message.</returns>
    public static byte[] Button(LaunchkeyButton button, int brightness) => [0xB3, ControllerOf(button), Byte(brightness)];

    /// <summary>The position of an encoder: it goes on from there (p12).</summary>
    /// <param name="index">The encoder, 0 to 7.</param>
    /// <param name="value">0 to 127.</param>
    /// <returns>The message.</returns>
    public static byte[] Knob(int index, int value) => [0xBF, (byte)(21 + Math.Clamp(index, 0, Knobs - 1)), Byte(value)];

    /// <summary>A pad in a colour of its own (p16).</summary>
    /// <param name="mini">A Mini.</param>
    /// <param name="index">The pad, 0 to 15.</param>
    /// <param name="r">Red, 0 to 127.</param>
    /// <param name="g">Green.</param>
    /// <param name="b">Blue.</param>
    /// <returns>The message.</returns>
    public static byte[] PadRgb(bool mini, int index, int r, int g, int b) => SysEx(mini, 0x01, 0x43, At(DawPads, index), Byte(r), Byte(g), Byte(b));

    /// <summary>The arrangement of a display: 1 is two lines, 2 is three, 4 is the one the device begins with (p18).</summary>
    /// <param name="mini">A Mini.</param>
    /// <param name="target">The display.</param>
    /// <param name="arrangement">1 to 30.</param>
    /// <param name="itself">Whether it comes up by itself when the control moves (bit 6) or is touched (bit 5).</param>
    /// <returns>The message.</returns>
    public static byte[] Layout(bool mini, int target, int arrangement, bool itself = true) =>
        SysEx(mini, 0x04, Byte(target), (byte)((itself ? 0x60 : 0x00) | Math.Clamp(arrangement, 1, 30)));

    /// <summary>
    /// A picture for a display (p20): 64 rows of 19 bytes, 7 pixels in a byte with the leftmost in the highest bit, so the last 5 bits of a row are unused. The guide prints
    /// 7Fh as the last byte. Every other system exclusive message in it ends in F7h and a driver takes no other end, so F7h is sent. Proven on
    /// a Launchkey Mini 37 MK4 (Windows 11, 2026-12-23): it draws it. No answer to it was heard there.
    /// </summary>
    /// <param name="mini">A Mini.</param>
    /// <param name="target">20h, the display that stays, or 21h, the one for a moment.</param>
    /// <param name="canvas">The picture, 128 by 64.</param>
    /// <param name="message">The message, <see cref="BitmapBytes"/> long; it is filled.</param>
    public static void Bitmap(bool mini, int target, PixelCanvas canvas, byte[] message)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(message);
        if (canvas.Width != ScreenWidth || canvas.Height != ScreenHeight) throw new ArgumentException("The display is 128 by 64 pixels.", nameof(canvas));
        if (message.Length != BitmapBytes) throw new ArgumentException("The message has another length.", nameof(message));
        ReadOnlySpan<byte> head = [0xF0, 0x00, 0x20, 0x29, 0x02, mini ? (byte)0x13 : (byte)0x14, 0x09, target == ScreenMoment ? (byte)ScreenMoment : (byte)ScreenStill];
        head.CopyTo(message);
        ReadOnlySpan<byte> cells = canvas.Cells;
        int at = head.Length;
        for (int y = 0; y < ScreenHeight; y++)
        {
            for (int x = 0; x < ScreenWidth; x += 7)
            {
                int bits = 0;
                for (int i = 0; i < 7; i++) bits = (bits << 1) | (x + i < ScreenWidth ? cells[(y * ScreenWidth) + x + i] : 0);
                message[at++] = (byte)bits;
            }
        }

        message[at] = 0xF7;
    }

    /// <summary>Whether a message is the answer to a picture: the device takes the next one (p20). The guide prints 7Fh as its last byte; a Launchkey Mini 37 sends none (F0002029021309F7).</summary>
    /// <param name="message">The message.</param>
    /// <returns>True for the answer.</returns>
    public static bool IsBitmapAnswer(ReadOnlySpan<byte> message)
    {
        ReadOnlySpan<byte> bare = message.Length > 0 && message[^1] == 0xF7 ? message[..^1] : message;
        return bare.Length is 7 or 8 && bare[..5].SequenceEqual((ReadOnlySpan<byte>)[0xF0, 0x00, 0x20, 0x29, 0x02]) && bare[5] is 0x13 or 0x14 && bare[6] == 0x09
            && (bare.Length == 7 || bare[7] == 0x7F);
    }

    /// <summary>Brings a display up (p18).</summary>
    /// <param name="mini">A Mini.</param>
    /// <param name="target">The display.</param>
    /// <returns>The message.</returns>
    public static byte[] Show(bool mini, int target) => SysEx(mini, 0x04, Byte(target), 0x7F);

    /// <summary>Takes a display away (p18).</summary>
    /// <param name="mini">A Mini.</param>
    /// <param name="target">The display.</param>
    /// <returns>The message.</returns>
    public static byte[] Hide(bool mini, int target) => SysEx(mini, 0x04, Byte(target), 0x00);

    /// <summary>One line of a display (p19), with only the characters it knows.</summary>
    /// <param name="mini">A Mini.</param>
    /// <param name="target">The display.</param>
    /// <param name="field">The line, 0 to 8.</param>
    /// <param name="text">The text.</param>
    /// <returns>The message.</returns>
    public static byte[] Text(bool mini, int target, int field, string? text) => SysEx(mini, [0x06, Byte(target), (byte)Math.Clamp(field, 0, 8), .. CleanText(text)]);

    /// <summary>A text as the display knows it: ASCII 20h to 7Eh and four signs (p19). Accents are left out, any other character becomes "?".</summary>
    /// <param name="text">The text.</param>
    /// <returns>At most <see cref="MostText"/> bytes.</returns>
    public static byte[] CleanText(string? text)
    {
        // half a surrogate pair and U+FFFE cannot be normalized
        string whole = string.Concat((text ?? string.Empty).EnumerateRunes().Select(r => r.Value == 0xFFFE ? "?" : r.ToString()));
        List<byte> clean = [];
        foreach (Rune sign in whole.Normalize(NormalizationForm.FormD).EnumerateRunes())
        {
            if (sign.Value is >= 0x300 and <= 0x36F) continue;   // the accent of the letter before it
            if (sign.Value is >= 0x20 and <= 0x7E) clean.Add((byte)sign.Value);
            else foreach (char c in Alike.GetValueOrDefault(sign.ToString(), "?")) clean.Add((byte)c);
            if (clean.Count >= MostText) break;
        }

        return [.. clean.Take(MostText)];
    }

    /// <summary>Reads a message of the DAW port. Allocates nothing.</summary>
    /// <param name="kind">What the message is.</param>
    /// <param name="channel">Its channel, 1 to 16.</param>
    /// <param name="number">The note or the controller.</param>
    /// <param name="value">The value.</param>
    /// <returns>What it says, or null when the guide does not know it.</returns>
    public static LaunchkeyEvent? Read(LiveMidiKind kind, int channel, int number, int value)
    {
        bool note = kind is LiveMidiKind.NoteOn or LiveMidiKind.NoteOff;
        if (note || kind == LiveMidiKind.PolyPressure)
        {
            // Drum mode: the guide writes "channel 10" and "9Ah" (which is channel 11) in one sentence (p12): both are taken
            bool drums = channel is 10 or 11;
            int index = number is >= 0 and <= 127 ? Array.IndexOf(drums ? DrumPads : DawPads, (byte)number) : -1;
            if (index < 0 || !(drums || channel == 1)) return null;
            if (note) return new(drums ? LaunchkeyEventKind.Drum : LaunchkeyEventKind.Pad, index, kind == LiveMidiKind.NoteOn ? value : 0);
            return new(drums ? LaunchkeyEventKind.DrumPress : LaunchkeyEventKind.Press, index, value);
        }

        if (kind != LiveMidiKind.Control) return null;
        switch (channel, number)
        {
            case (7, 0x1D): return new(LaunchkeyEventKind.PadMode, 0, value == PadModeOwnDrum ? PadModeDrum : value);
            case (7, 0x1E): return new(LaunchkeyEventKind.KnobMode, 0, value);
            case (16, >= FirstKnob and <= 28): return new(LaunchkeyEventKind.Knob, number - FirstKnob, value);
            case (16, >= FirstTurn and <= 92): return new(LaunchkeyEventKind.Turn, number - FirstTurn, value - 64);   // 64 is no movement (p13)
        }

        // the buttons are "Control Change events" without a channel (p8); on channel 16 they are in the other mode (p6), Shift is a feature control of channel 7 (p22)
        if (ButtonOf(number) is not { } button || !(channel is 1 or 16 || (channel == 7 && button == LaunchkeyButton.Shift))) return null;
        return new(LaunchkeyEventKind.Button, (int)button, value > 0 ? 1 : 0);
    }

    /// <summary>The controller of the first encoder when it sends its place, and when it sends steps; on channel 16.</summary>
    public const int FirstKnob = 21, FirstTurn = 85;

    /// <summary>Whether a message of the second port is a pad, an encoder or a button that a person can map; not an answer of the device, a touch or Shift.</summary>
    /// <param name="message">The message.</param>
    /// <returns>True when it is.</returns>
    public static bool CanLearn(LiveMidiMessage message) => Read(message.Kind, message.Channel, message.Number, message.Value) is { } e
        && (e.Kind is LaunchkeyEventKind.Pad or LaunchkeyEventKind.Drum or LaunchkeyEventKind.Knob or LaunchkeyEventKind.Turn
            || (e.Kind == LaunchkeyEventKind.Button && e.Index != (int)LaunchkeyButton.Shift));

    /// <summary>The note of a pad in Drum mode (p12).</summary>
    /// <param name="index">The pad, 0 to 15.</param>
    /// <returns>The note, 36 to 51.</returns>
    public static int DrumNote(int index) => At(DrumPads, index);

    /// <summary>
    /// The part of a port name, or null when it is no Launchkey MK4. Windows names the second port MIDIIN2 (...) and MIDIOUT2 (...); other systems write DAW in it.
    /// </summary>
    /// <param name="name">The name of the port.</param>
    /// <returns>What it says.</returns>
    public static LaunchkeyPortName? PortOf(string? name)
    {
        string text = name ?? string.Empty;
        return text.Contains("launchkey", StringComparison.OrdinalIgnoreCase) && Mk4().IsMatch(text) ? PartOf(text) : null;
    }

    /// <summary>What a port name says, whatever the device is called: for a port the person gave a profile to.</summary>
    /// <param name="name">The name of the port.</param>
    /// <returns>Its part, whether it says Mini, and the name of the device.</returns>
    public static LaunchkeyPortName PartOf(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        bool control = SecondPort().IsMatch(name) || DawWord().IsMatch(name);
        string inner = Wrapped().Match(name) is { Success: true } m ? m.Groups[1].Value : name;
        string device = Spaces().Replace(PortWords().Replace(inner, " "), " ").Trim();
        return new(control ? MidiPortRole.Control : MidiPortRole.Keyboard, MiniWord().IsMatch(name), device);
    }

    /// <summary>The palette number that looks most like a colour; never 0, which is off.</summary>
    /// <param name="rgb">The colour, 0xRRGGBB.</param>
    /// <returns>1 to 127.</returns>
    public static int NearestColour(uint rgb)
    {
        int Scale(int shift) => 0x61 + (int)(((rgb >> shift) & 0xFF) * 158 / 255);
        int red = Scale(16), green = Scale(8), blue = Scale(0), best = 1, least = int.MaxValue;
        for (int i = 1; i < 128; i++)
        {
            int r = red - (Palette[i] >> 16), g = green - ((Palette[i] >> 8) & 0xFF), b = blue - (Palette[i] & 0xFF);
            int far = (2 * r * r) + (4 * g * g) + (3 * b * b);
            if (far >= least) continue;
            least = far;
            best = i;
        }

        return best;
    }

    /// <summary>The colour of a pad in Drum mode (<see cref="DrumLook"/>): the full colour while it is hit, the same colour two steps darker otherwise (p15).</summary>
    /// <param name="drum">The drum the pad plays (General MIDI).</param>
    /// <param name="hit">Whether it is hit now.</param>
    /// <returns>The palette number.</returns>
    public static int DrumColour(int drum, bool hit) => hit ? DrumLook.Of(drum).Lit : DrumLook.Of(drum).Dim;

    // the buttons (p9). The figures of the Mini give the two encoder bank buttons two numbers (55 and 56 decimal, 33h and 34h hexadecimal): both are taken
    private static LaunchkeyButton? ButtonOf(int controller) => controller switch
    {
        63 => LaunchkeyButton.Shift,
        104 => LaunchkeyButton.Scene,
        105 => LaunchkeyButton.Func,
        106 or 102 => LaunchkeyButton.Up,   // while Shift is held a Launchkey Mini 37 sends 102 and 103 (heard from a device)
        107 or 103 => LaunchkeyButton.Down,
        115 => LaunchkeyButton.Play,
        116 => LaunchkeyButton.Stop,
        117 => LaunchkeyButton.Record,
        51 or 55 => LaunchkeyButton.BankUp,
        52 or 56 => LaunchkeyButton.BankDown,
        _ => null,
    };

    private static byte ControllerOf(LaunchkeyButton button) => button switch
    {
        LaunchkeyButton.Shift => 63,
        LaunchkeyButton.Scene => 104,
        LaunchkeyButton.Func => 105,
        LaunchkeyButton.Up => 106,
        LaunchkeyButton.Down => 107,
        LaunchkeyButton.Play => 115,
        LaunchkeyButton.Stop => 116,
        LaunchkeyButton.Record => 117,
        _ => throw new ArgumentOutOfRangeException(nameof(button), button, "This button has no light."),
    };

    // p5: the header of every system exclusive message, by model
    private static byte[] SysEx(bool mini, params byte[] data) => [0xF0, 0x00, 0x20, 0x29, 0x02, mini ? (byte)0x13 : (byte)0x14, .. data, 0xF7];

    private static byte Byte(int value) => (byte)Math.Clamp(value, 0, 127);

    private static byte At(byte[] pads, int index) => pads[Math.Clamp(index, 0, Pads - 1)];

    [GeneratedRegex(@"\bmk4\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Mk4();

    [GeneratedRegex(@"\bmini\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MiniWord();

    [GeneratedRegex(@"\bDAW\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DawWord();

    [GeneratedRegex(@"^MIDI(IN|OUT)2\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecondPort();

    [GeneratedRegex(@"^MIDI(?:IN|OUT)[0-9]+\s*\((.*?)\)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Wrapped();

    [GeneratedRegex(@"[()]|\b(MIDI|DAW|in|out)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PortWords();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();
}
