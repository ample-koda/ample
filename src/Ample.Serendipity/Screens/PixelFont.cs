using System.Globalization;
using System.Text;

namespace Ample.Serendipity.Screens;

/// <summary>The sizes of the letters on a one-bit screen, by the height of a capital.</summary>
public enum PixelSize
{
    /// <summary>7 pixels.</summary>
    Small,

    /// <summary>10 pixels, with strokes of two.</summary>
    Medium,

    /// <summary>14 pixels.</summary>
    Large,

    /// <summary>28 pixels, for a number.</summary>
    Huge,
}

/// <summary>A text as the letters know it: see <see cref="PixelFont.Shape"/>.</summary>
public sealed class PixelText
{
    internal PixelText(int[] letters, int[] marks) => (Letters, Marks) = (letters, marks);

    /// <summary>Gets how many letters there are.</summary>
    public int Length => Letters.Length;

    internal int[] Letters { get; }

    /// <summary>Gets the accent of each letter, or -1.</summary>
    internal int[] Marks { get; }
}

/// <summary>
/// The letters for a one-bit screen: one drawing of 5 by 7 pixels per letter and 13 accents, and three larger sizes that are made from it. Latin letters with their accents,
/// digits and signs; anything else is left out. Below the capitals there is room for the descenders and above them for the accents, so nothing is cut off.
/// The twin of web/lib/pixel-font.mjs; both are held to spec-tests/twins/device-screens.json.
/// </summary>
public static class PixelFont
{
    /// <summary>The most letters of a text that are looked at.</summary>
    public const int MostLetters = 200;

    private const int Origin = 3, Ring = 0x30A, Dots = 0x2026;

    // code:width:rows, two hexadecimal digits a row from the top of a capital; rows 8 and 9 are below the line. 300 to 328 are the accents (their three rows are above it).
    private const string Drawings =
        "41:5:0E1111111F1111 42:5:1E11111E11111E 43:5:0E11101010110E 44:5:1E11111111111E 45:5:1F10101E10101F 46:5:1F10101E101010 47:5:0E11101711110F "
        + "48:5:1111111F111111 49:3:07020202020207 4A:5:0702020202120C 4B:5:11121418141211 4C:5:1010101010101F 4D:5:111B1515111111 4E:5:11111915131111 "
        + "4F:5:0E11111111110E 50:5:1E11111E101010 51:5:0E11111115120D 52:5:1E11111E141211 53:5:0F10100E01011E 54:5:1F040404040404 55:5:1111111111110E "
        + "56:5:11111111110A04 57:5:1111111515150A 58:5:11110A040A1111 59:5:1111110A040404 5A:5:1F01020408101F 30:5:0E11111111110E 31:5:040C040404040E "
        + "32:5:0E11010204081F 33:5:1F02040201110E 34:5:02060A121F0202 35:5:1F101E0101110E 36:5:0608101E11110E 37:5:1F010204080808 38:5:0E11110E11110E "
        + "39:5:0E11110F01020C 61:5:00000E010F110F 62:5:1010161911111E 63:5:00000E1110110E 64:5:01010D1311110F 65:5:00000E111F100E 66:4:03040E04040404 "
        + "67:5:00000F1111110F010E 68:5:10101619111111 69:1:01000101010101 6A:3:010001010101010502 6B:4:0808090A0C0A09 6C:2:02020202020201 6D:5:00001A15151515 "
        + "6E:5:00001619111111 6F:5:00000E1111110E 70:5:00001E1111111E1010 71:5:00000F1111110F0101 72:4:00000B0C080808 73:5:00000F100E011E 74:4:04040E04040403 "
        + "75:5:0000111111130D 76:5:00001111110A04 77:5:0000111115150A 78:5:0000110A040A11 79:5:0000111111110F010E 7A:5:00001F0204081F 20:3: 21:1:01010101010001 "
        + "22:3:0505 23:5:0A0A1F0A1F0A0A 24:5:040F140E051E04 25:5:18190204081303 26:5:0C12140815120D 27:1:0101 28:3:01020404040201 29:3:04020101010204 "
        + "2A:5:0004150E1504 2B:5:0004041F0404 2C:2:0000000000010102 2D:4:0000000F 2E:2:00000000000303 2F:5:01010204081010 3A:2:000303000303 "
        + "3B:2:0003030000010102 3C:4:01020408040201 3E:4:08040201020408 3D:4:00000F000F 3F:5:0E110102040004 40:5:0E11010D15150E 5B:3:07040404040407 "
        + "5C:5:10100804020101 5D:3:07010101010107 5E:5:040A11 5F:5:0000000000001F 60:2:0201 7B:3:01020204020201 7C:1:010101010101010101 7D:3:04020201020204 "
        + "7E:5:0000081502 B0:3:020502 2026:5:00000000000015 266D:4:08080A0D090A0C B7:1:00000001 B1:5:04041F0404001F "
        + "B5:5:0000111111131D1010 DF:5:0C121214121116 C6:7:3F48487E48484F E6:7:000036093F4837 D8:5:0D121515150916 F8:5:00000D12150916 152:7:3F48484E48483F "
        + "153:7:000036494F4837 142:3:02020306020202 141:5:08080A0C18080F 111:5:0207020E12120E 110:5:0E09091D09090E 20AC:5:06091C081C0906 2665:5:000A1F1F0E04 "
        + "131:1:00000101010101 237:3:000001010101010502 300:2:0201 301:2:0102 302:3:0205 303:4:050A 304:3:0007 306:3:0502 307:1:0001 308:3:0005 30A:3:020502 "
        + "30B:4:050A 30C:3:0502 327:2:000000000000000102 328:2:000000000000000201";

    // the letters that would close up when their strokes are made twice as wide
    private const string WideDrawings =
        "4D:8:C3E7FFDBC3C3C3 57:8:C3C3C3DBFFE742 6D:8:0000F6DBDBDBDB 77:8:0000C3C3DBFF66 25:8:C3C60C183063C3 23:7:24247E247E2424 40:8:3C66033B6B6B3E "
        + "4E:7:6363737B6F6763 2A:6:000C2D1E2D0C 2026:8:0000000000DBDB C6:8:3F6C6C7F6C6C6F E6:8:0000761B7FD877 152:8:7FD8D8DFD8D87F 153:8:000076DBDFD877";

    // signs that look like one of the letters
    private static readonly string Same = "\u2019'\u2018'\u201C\"\u201D\"\u201E\"\u00AB\"\u00BB\"\u2013-\u2014-" + (char)0x2212 + "-\u2010-\u2011-\u2022\u00B7"
        + "\u00D7x\u03BC\u00B5\u266F#\u2764\u2665\u00A0 \u2009 \u202F \u3000 ";

    private static readonly Dictionary<int, int> Index = [];
    private static readonly Face[] Faces = Make();
    private static readonly int Ellipsis = Index[Dots];

    /// <summary>The rows of a line, with room for accents and descenders.</summary>
    /// <param name="size">The size.</param>
    /// <returns>The rows.</returns>
    public static int LineHeight(PixelSize size) => Faces[(int)size].Height;

    /// <summary>The rows above a capital, for its accent.</summary>
    /// <param name="size">The size.</param>
    /// <returns>The rows.</returns>
    public static int Above(PixelSize size) => Faces[(int)size].Origin;

    /// <summary>The rows of a capital.</summary>
    /// <param name="size">The size.</param>
    /// <returns>The rows.</returns>
    public static int Capital(PixelSize size) => Faces[(int)size].Capital;

    /// <summary>
    /// The letters of a text from outside: at most <see cref="MostLetters"/>. White space is one space. Left out are control characters, marks that turn the
    /// direction, a whole escape sequence of a terminal, and signs there is no drawing of: a box in their place reads as the digit 0. A text of only such signs is empty
    /// (<see cref="IsReadable"/>).
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The letters.</returns>
    public static PixelText Shape(string? text)
    {
        List<int> letters = [], marks = [];
        int taken = 0, escape = 0;   // escape: 1 behind the sign ESC, 2 in a sequence up to its last letter, 3 in one up to its end sign
        bool lost = false;
        foreach (Rune whole in (text ?? string.Empty).EnumerateRunes())
        {
            if (++taken > MostLetters * 4 || letters.Count >= MostLetters) break;
            if (whole.Value is 0x1B or 0x9B)
            {
                escape = whole.Value == 0x9B ? 2 : 1;
                continue;
            }

            if (escape > 0)
            {
                escape = escape switch
                {
                    1 => whole.Value == '[' ? 2 : whole.Value == ']' ? 3 : 0,
                    2 => whole.Value is >= 0x40 and <= 0x7E ? 0 : 2,
                    _ => whole.Value == 7 ? 0 : 3,
                };
                continue;
            }

            string signs = whole.Value == 0xFFFE ? whole.ToString() : whole.ToString().Normalize(NormalizationForm.FormD);   // that one cannot be normalized
            foreach (Rune sign in signs.EnumerateRunes()) Add(sign.Value);
        }

        while (letters.Count > 0 && letters[^1] == Index[' '])
        {
            letters.RemoveAt(letters.Count - 1);
            marks.RemoveAt(marks.Count - 1);
        }

        return new([.. letters.Take(MostLetters)], [.. marks.Take(MostLetters)]);

        void Add(int code)
        {
            if (code is >= 0x300 and <= 0x36F)
            {
                if (letters.Count == 0 || marks[^1] >= 0 || lost || !Index.TryGetValue(code, out int mark)) return;
                marks[^1] = mark;
                if (code < 0x327 && letters[^1] == Index['i']) letters[^1] = Index[0x131];   // an accent takes the place of the dot
                if (code < 0x327 && letters[^1] == Index['j']) letters[^1] = Index[0x237];
                return;
            }

            if (code is 9 or 10 or 13) code = ' ';
            if (code < 0x20 || code is >= 0x7F and <= 0x9F or >= 0x200B and <= 0x200F or >= 0x2028 and <= 0x202E or >= 0x2060 and <= 0x206F or >= 0xFE00 and <= 0xFE0F or 0xFEFF) return;
            int alike = code <= 0xFFFF ? Same.IndexOf((char)code, StringComparison.Ordinal) : -1;
            if (alike >= 0 && alike % 2 == 0) code = Same[alike + 1];
            lost = !Index.TryGetValue(code, out int letter);   // an accent on it goes with it
            if (lost) return;
            if (code == ' ' && (letters.Count == 0 || letters[^1] == letter)) return;
            letters.Add(letter);
            marks.Add(-1);
        }
    }

    /// <summary>Whether a screen can show something of a text.</summary>
    /// <param name="text">The text.</param>
    /// <returns>False when nothing of it has a drawing.</returns>
    public static bool IsReadable(string? text) => Shape(text).Letters.Length > 0;

    /// <summary>How wide a text is.</summary>
    /// <param name="text">The text.</param>
    /// <param name="size">The size.</param>
    /// <returns>The pixels, without the space behind the last letter.</returns>
    public static int Width(PixelText text, PixelSize size)
    {
        ArgumentNullException.ThrowIfNull(text);
        Face face = Faces[(int)size];
        int width = 0;
        foreach (int letter in text.Letters) width += face.Letters[letter].Width + face.Gap;
        return Math.Max(0, width - face.Gap);
    }

    /// <summary>Draws a text; one that is too wide is shortened and ends in three dots. Allocates nothing.</summary>
    /// <param name="canvas">The canvas.</param>
    /// <param name="x">The left.</param>
    /// <param name="y">The top of a capital: accents are above it (<see cref="Above"/>).</param>
    /// <param name="text">The text.</param>
    /// <param name="size">The size.</param>
    /// <param name="most">The most pixels it may take.</param>
    /// <param name="on">Lit.</param>
    /// <returns>The pixels it took.</returns>
    public static int Draw(PixelCanvas canvas, int x, int y, PixelText text, PixelSize size, int most = int.MaxValue, bool on = true)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(text);
        Face face = Faces[(int)size];
        bool cut = Width(text, size) > most;
        int room = cut ? most - face.Letters[Ellipsis].Width : int.MaxValue, at = 0;
        if (room < 0) return 0;
        for (int i = 0; i < text.Letters.Length; i++)
        {
            Letter letter = face.Letters[text.Letters[i]];
            if (cut && at + letter.Width + face.Gap > room) break;
            PutLetter(canvas, x + at, y, face, letter, text.Marks[i], on, int.MinValue, int.MaxValue);
            at += letter.Width + face.Gap;
        }

        if (!cut) return Math.Max(0, at - face.Gap);
        Paint(canvas, x + at, y, face.Letters[Ellipsis], on);
        return at + face.Letters[Ellipsis].Width;
    }

    /// <summary>Draws the part of a text that is in a window; nothing falls beside it. Allocates nothing.</summary>
    /// <param name="canvas">The canvas.</param>
    /// <param name="x">The left of the window.</param>
    /// <param name="y">The top of a capital.</param>
    /// <param name="text">The text.</param>
    /// <param name="size">The size.</param>
    /// <param name="room">The pixels of the window.</param>
    /// <param name="offset">How far the text went to the left.</param>
    public static void DrawPart(PixelCanvas canvas, int x, int y, PixelText text, PixelSize size, int room, int offset)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(text);
        Face face = Faces[(int)size];
        int at = x - offset, right = x + room, beside = 4 * face.Gap;   // an accent can stick out of a narrow letter
        for (int i = 0; i < text.Letters.Length && at < right + beside; i++)
        {
            Letter letter = face.Letters[text.Letters[i]];
            if (at + letter.Width + beside > x) PutLetter(canvas, at, y, face, letter, text.Marks[i], true, x, right);
            at += letter.Width + face.Gap;
        }
    }

    // a letter and its accent; the columns outside left and right are left out
    private static void PutLetter(PixelCanvas canvas, int x, int y, Face face, Letter letter, int accent, bool on, int left, int right)
    {
        Paint(canvas, x, y, letter, on, left, right);
        if (accent < 0) return;
        Letter mark = face.Letters[accent];
        int up = mark.Below ? 0 : -face.Origin + (letter.Tall ? 0 : mark.Ring ? face.LowRing : face.LowMark);
        Paint(canvas, x + ((letter.Width - mark.Width) / 2), y + up, mark, on, left, right);
    }

    private static void Paint(PixelCanvas canvas, int x, int y, Letter letter, bool on, int left = int.MinValue, int right = int.MaxValue)
    {
        for (int row = 0; row < letter.Rows.Length; row++)
        {
            uint bits = letter.Rows[row];
            for (int column = letter.Width - 1; bits != 0; column--, bits >>= 1)
            {
                if ((bits & 1) != 0 && x + column >= left && x + column < right) canvas.Set(x + column, y + row, on);
            }
        }
    }

    private static Face[] Make()
    {
        List<Letter> small = [];
        List<int> codes = [];
        foreach ((int code, int width, uint[] rows) in Read(Drawings))
        {
            Index[code] = small.Count;
            codes.Add(code);
            small.Add(new(width, rows, rows[0] != 0, code == Ring, code >= 0x327 && code <= 0x328));
        }

        Dictionary<int, (int Width, uint[] Rows)> wide = Read(WideDrawings).ToDictionary(d => d.Code, d => (d.Width, d.Rows));
        Letter[] medium = [.. small.Select((letter, i) => Taller(letter, codes[i], wide.TryGetValue(codes[i], out (int Width, uint[] Rows) own) ? own : null))];
        Letter[] large = [.. small.Select(Double)], huge = [.. large.Select(Double)];
        return
        [
            new([.. small], Origin, 7, 1, 2, 1), new(medium, Origin, 10, 1, 3, 2), new(large, Origin * 2, 14, 2, 4, 2), new(huge, Origin * 4, 28, 4, 8, 4),
        ];
    }

    private static IEnumerable<(int Code, int Width, uint[] Rows)> Read(string drawings)
    {
        foreach (string one in drawings.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] part = one.Split(':');
            uint[] rows = new uint[9];
            for (int i = 0; i * 2 < part[2].Length; i++) rows[i] = uint.Parse(part[2].AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            yield return (int.Parse(part[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture), int.Parse(part[1], CultureInfo.InvariantCulture), rows);
        }
    }

    // three of the seven rows twice (rows with a bar once), and every stroke one pixel wider
    private static Letter Taller(Letter letter, int code, (int Width, uint[] Rows)? own)
    {
        uint[] from = own?.Rows ?? letter.Rows, rows = new uint[12];
        bool accent = code is >= 0x300 and <= 0x36F, capital = code != '5' && code is (>= '0' and <= '9') or (>= 'A' and <= 'Z') or 0xC6 or 0xD8 or 0x152 or 0x141 or 0x110;
        int to = 0;
        for (int row = 0; row < from.Length; row++)
        {
            uint bits = own is null ? from[row] | (from[row] << 1) : from[row];
            rows[to++] = bits;
            if (!accent && (row is 1 or 5 || row == (capital ? 2 : 3))) rows[to++] = bits;
        }

        if (letter.Below) (rows[10], rows[11], rows[7], rows[8]) = (rows[7], rows[8], 0, 0);
        return letter with { Width = own?.Width ?? letter.Width + 1, Rows = rows };
    }

    // twice as large with smooth corners (the rule of EPX, also called Scale2x)
    private static Letter Double(Letter letter)
    {
        uint[] rows = new uint[letter.Rows.Length * 2];
        for (int y = 0; y < letter.Rows.Length; y++)
        {
            for (int x = 0; x < letter.Width; x++)
            {
                bool p = On(x, y), a = On(x, y - 1), b = On(x + 1, y), c = On(x - 1, y), d = On(x, y + 1);
                bool one = c == a && c != d && a != b ? a : p, two = a == b && a != c && b != d ? b : p;
                bool three = d == c && d != b && c != a ? c : p, four = b == d && b != a && d != c ? d : p;
                int shift = (letter.Width - 1 - x) * 2;
                rows[y * 2] |= ((one ? 2u : 0) | (two ? 1u : 0)) << shift;
                rows[(y * 2) + 1] |= ((three ? 2u : 0) | (four ? 1u : 0)) << shift;
            }
        }

        return letter with { Width = letter.Width * 2, Rows = rows };

        bool On(int x, int y) => x >= 0 && x < letter.Width && y >= 0 && y < letter.Rows.Length && ((letter.Rows[y] >> (letter.Width - 1 - x)) & 1) != 0;
    }

    private sealed record Letter(int Width, uint[] Rows, bool Tall, bool Ring, bool Below);

    private sealed record Face(Letter[] Letters, int Origin, int Capital, int Gap, int LowMark, int LowRing)
    {
        // the accent, seven rows (ten, fourteen) and what hangs below the line
        public int Height => Origin + Letters[0].Rows.Length;
    }
}
