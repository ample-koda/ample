using System.Text;

namespace Ample.Tracker.Foundations;

public sealed partial record OplPatch
{
    public static partial IReadOnlyList<OplField> Fields => OplPatches.Fields;

    public partial bool FourOperators => OplPatches.FourOperators(this);

    public partial int Get(string field) => OplPatches.Get(this, field);

    public partial OplPatch With(string field, int value) => OplPatches.With(this, field, value);

    public static partial bool TryParse(ReadOnlySpan<byte> data, out OplPatch? patch, out string name)
    {
        NamedPatch? found = OplPatches.Parse(data.ToArray());
        patch = found?.Patch;
        name = found?.Name ?? "";
        return found is not null;
    }

    public partial string ToHex() => OplPatches.ToHex(this);
}

/// <summary>A patch from a file, with its name.</summary>
internal sealed class NamedPatch
{
    /// <summary>Makes it.</summary>
    internal NamedPatch(OplPatch patch, string name)
    {
        Patch = patch;
        Name = name;
    }

    /// <summary>The patch.</summary>
    internal OplPatch Patch { get; }

    /// <summary>The name; empty when there is none.</summary>
    internal string Name { get; }
}

/// <summary>The named values of FM patches, and the files and texts that hold one.</summary>
internal static class OplPatches
{
    // Per field: the byte (for the modulator; the carrier is the next one), the lowest bit, the number of bits.
    private static readonly int[] Layout =
    [
        0, 0, 4, 2, 0, 6, 4, 4, 4, 4, 0, 4, 6, 4, 4, 6, 0, 4, 8, 0, 3, 2, 6, 2, 0, 7, 1, 0, 6, 1, 0, 5, 1, 0, 4, 1,
    ];

    private static readonly string[] Words =
        ["multiplier", "level", "attack", "decay", "sustain", "release", "wave", "key-scale", "tremolo", "vibrato", "sustained", "scale-rate"];

    private static readonly string[] Helps =
    [
        "frequency factor: 0 is a half, 11 is 10, 13 is 12, 14 and 15 are 15", "how much quieter, in steps of 0.75 dB; 63 is nearly silent",
        "speed of the attack; 0 never starts", "speed of the decay; 0 stays", "how much quieter the held level is, in steps of 3 dB",
        "speed of the release; 0 goes on", "wave: sine, half sine, rectified, quarter, double sine, double rectified, square, sawtooth",
        "less level for higher notes", "volume that moves 3.7 times a second", "pitch that moves 6.1 times a second",
        "1 holds the level until the key goes up, 0 goes on to the release at once", "a faster envelope for higher notes",
    ];

    /// <summary>Every field, in the order of the editor.</summary>
    internal static readonly OplField[] Fields = MakeFields();

    private static OplField[] MakeFields()
    {
        OplField[] fields = new OplField[52];
        int n = 0;
        for (int pair = 0; pair < 2; pair++)
        {
            string behind = pair == 0 ? "" : "2";
            for (int side = 0; side < 2; side++)
            {
                for (int i = 0; i < 12; i++)
                {
                    string part = side == 0 ? "modulator" : "carrier";
                    fields[n++] = new OplField($"{part}{behind}-{Words[i]}", (1 << Layout[i * 3 + 2]) - 1, Helps[i]);
                }
            }

            fields[n++] = new OplField($"feedback{behind}", 7, "how much of the modulator goes back into itself");
            fields[n++] = new OplField($"additive{behind}", 1, "1 adds the two operators, 0 lets the first one bend the second");
        }

        return fields;
    }

    /// <summary>Whether a patch has four operators.</summary>
    internal static bool FourOperators(OplPatch patch) => patch.Bytes.Length >= 24;

    // The place of a field: byte times 64, lowest bit times 8, number of bits.
    private static int Find(string field)
    {
        for (int i = 0; i < Fields.Length; i++)
        {
            if (Fields[i].Name != field) continue;
            int pair = i / 26, rest = i % 26;
            if (rest == 24) return (pair * 12 + 10) * 64 + 8 + 3;
            if (rest == 25) return (pair * 12 + 10) * 64 + 1;
            int side = rest / 12, at = (rest % 12) * 3;
            return (pair * 12 + Layout[at] + side) * 64 + Layout[at + 1] * 8 + Layout[at + 2];
        }

        throw new ArgumentException($"There is no FM value named {field}.");
    }

    /// <summary>A named value.</summary>
    internal static int Get(OplPatch patch, string field)
    {
        int place = Find(field), at = place / 64;
        return at >= patch.Bytes.Length ? 0 : (patch.Bytes[at] >> ((place / 8) % 8)) & ((1 << (place % 8)) - 1);
    }

    /// <summary>The patch with another value.</summary>
    internal static OplPatch With(OplPatch patch, string field, int value)
    {
        int place = Find(field), at = place / 64, shift = (place / 8) % 8, mask = (1 << (place % 8)) - 1;
        if (value < 0 || value > mask) throw new ArgumentException($"{field} is 0 to {mask}, not {value}.");
        byte[] bytes = new byte[at >= 12 ? 24 : Math.Max(12, patch.Bytes.Length)];
        for (int i = 0; i < patch.Bytes.Length; i++) bytes[i] = patch.Bytes[i];
        bytes[at] = (byte)((bytes[at] & ~(mask << shift)) | (value << shift));
        return new OplPatch([.. bytes]);
    }

    /// <summary>The bytes in hex, with spaces.</summary>
    internal static string ToHex(OplPatch patch)
    {
        StringBuilder text = new();
        for (int i = 0; i < patch.Bytes.Length; i++)
        {
            if (i > 0) text.Append(' ');
            text.Append(Num.ToHex(patch.Bytes[i], 2));
        }

        return text.ToString();
    }

    /// <summary>A patch from an .sbi or .s3i file or from hex text; null when it is none of them.</summary>
    internal static NamedPatch? Parse(byte[] data)
    {
        if (data.Length >= 47 && Starts(data, 0, "SBI")) return new NamedPatch(Piece(data, 36), Letters(data, 4, 32));
        if (data.Length >= 80 && data[0] >= 2 && data[0] <= 7 && Starts(data, 76, "SCRI")) return new NamedPatch(Piece(data, 16), Letters(data, 48, 28));
        if (data.Length > 200) return null;
        string hex = "";
        for (int i = 0; i < data.Length; i++)
        {
            char c = (char)data[i];
            if (c == ' ' || c == ',' || c == '\n' || c == '\r' || c == '\t') continue;
            hex += c;
        }

        if (hex.Length != 24 && hex.Length != 48 && hex.Length != 22) return null;
        byte[] bytes = new byte[hex.Length == 48 ? 24 : 12];
        for (int i = 0; i * 2 < hex.Length; i++)
        {
            long value = Num.Hex(hex.Substring(i * 2, 2));
            if (value < 0) return null;
            bytes[i] = (byte)value;
        }

        return new NamedPatch(new OplPatch([.. bytes]), "");
    }

    private static bool Starts(byte[] data, int at, string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (data[at + i] != text[i]) return false;
        }

        return true;
    }

    private static OplPatch Piece(byte[] data, int at)
    {
        byte[] bytes = new byte[12];
        for (int i = 0; i < 11; i++) bytes[i] = data[at + i];
        return new OplPatch([.. bytes]);
    }

    private static string Letters(byte[] data, int at, int length)
    {
        string text = "";
        for (int i = 0; i < length && data[at + i] != 0; i++)
        {
            char c = (char)data[at + i];
            text += c >= ' ' && c <= '~' ? c : ' ';
        }

        return text.Trim();
    }
}
