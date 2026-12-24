// After OpenMPT soundlib/MIDIMacros.cpp and MIDIMacroParser.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Playing;

/// <summary>A MIDI macro as numbers: 0 to 15 is a hex digit, anything above is the code of a letter that stands for a value. Made once, so
/// that nothing reads text while the song plays.</summary>
internal static class Macro
{
    /// <summary>The most bytes that a macro can give.</summary>
    internal const int MostBytes = 32;

    private const string Letters = "cnvuxyabophmzs";

    /// <summary>Reads the text of a macro; letters without a meaning are left out, as OpenMPT does.</summary>
    internal static int[] Compile(string text)
    {
        List<int> found = [];
        foreach (char letter in text)
        {
            if (letter is >= '0' and <= '9') found.Add(letter - '0');
            else if (letter is >= 'A' and <= 'F') found.Add(letter - 'A' + 10);
            else if (Letters.Contains(letter, StringComparison.Ordinal)) found.Add(letter);
        }

        return [.. found];
    }

    /// <summary>The bytes of a MIDI message by its first byte.</summary>
    internal static int LengthOf(int status)
    {
        int kind = status & 0xF0;
        if (kind == 0xC0 || kind == 0xD0 || status == 0xF1 || status == 0xF3) return 2;
        return kind == 0xF0 && status != 0xF2 ? 1 : 3;
    }
}
