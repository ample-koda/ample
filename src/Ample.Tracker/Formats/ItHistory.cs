using Ample.Tracker.Foundations;

namespace Ample.Tracker.Formats;

/// <summary>The edit history of an IT file: when a session was, and how long. In the model it is a line of text.</summary>
internal static class ItHistory
{
    /// <summary>The date, the time and the length in ticks of 18.2 a second; empty when the line is not one.</summary>
    internal static List<long> Numbers(string line)
    {
        List<long> parts = [];
        string number = "", all = line + " ";
        for (int i = 0; i < all.Length; i++)
        {
            char c = all[i];
            if (c is >= '0' and <= '9' && number.Length < 12)
            {
                number += c;
                continue;
            }

            if (number.Length == 0) return [];
            parts.Add(Num.Int(number, 0));
            number = "";
        }

        if (parts.Count != 8 || line.Length < 20) return [];
        long date = (parts[0] - 1980) * 512 + parts[1] * 32 + parts[2], time = parts[3] * 2048 + parts[4] * 32 + parts[5] / 2;
        long run = (long)Math.Floor((parts[6] + parts[7] / 100.0) * 18.2 + 0.5);
        return date < 0 || date > 65535 || time > 65535 || run > 0xFFFFFFFF ? [] : [date, time, run];
    }

    /// <summary>The line as it comes back from a file; empty when it cannot be written.</summary>
    internal static string Back(string line)
    {
        List<long> n = Numbers(line);
        return n.Count == 0 ? "" : ItReader.Session((int)n[0], (int)n[1], n[2]);
    }
}
