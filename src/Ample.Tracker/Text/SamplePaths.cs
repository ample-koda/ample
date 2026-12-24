using System.Text;

namespace Ample.Tracker.Text;

/// <summary>What a path in a tracker text may be, and the paths that an import makes.</summary>
internal static class SamplePaths
{
    /// <summary>What is wrong with a path; empty when it may be used.</summary>
    internal static string Wrong(string path)
    {
        if (path.Length == 0) return "The path of a file is empty.";
        if (path.Length > 1000) return "The path of a file is too long.";
        if (path[0] == '/' || path.Contains('\\') || path.Contains(':'))
        {
            return $"{path}: a path is relative to this text, with / between the folders, and has no drive.";
        }

        foreach (string part in path.Split('/'))
        {
            if (part == ".." || part == "." || part.Length == 0) return $"{path}: a path stays inside the folder of this text, without . or .. in it.";
            for (int i = 0; i < part.Length; i++)
            {
                if (part[i] < ' ') return "The path of a file has a character that no file name can have.";
            }
        }

        return "";
    }

    /// <summary>A name that every system can have for a file: a to z, digits and hyphens.</summary>
    internal static string Safe(string name)
    {
        StringBuilder safe = new();
        string low = name.ToLowerInvariant();
        bool gap = false;
        for (int i = 0; i < low.Length && safe.Length < 40; i++)
        {
            char c = low[i];
            bool good = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9');
            if (good && gap && safe.Length > 0) safe.Append('-');
            if (good) safe.Append(c);
            gap = !good;
        }

        string text = safe.ToString();
        return text.Length == 0 ? "sample" : text.Length > 40 ? text.Substring(0, 40) : text;
    }

    /// <summary>The path of a sample in a folder: its number with zeros to the width of the count, and its name.</summary>
    internal static string Of(string folder, int number, int count, string name)
    {
        int width = Math.Max(2, Foundations.Num.Text(count).Length);
        return $"{(folder.Length > 0 ? folder + "/" : "")}{Foundations.Num.Text(number).PadLeft(width, '0')}-{Safe(name)}.wav";
    }
}
