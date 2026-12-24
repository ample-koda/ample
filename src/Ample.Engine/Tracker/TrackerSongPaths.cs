using System.Text;
using Ample.Audio.Tracker;

namespace Ample.Engine.Tracker;

/// <summary>The files that a tracker text names, when the text moves: a file names them from its own folder, a song from the project.</summary>
public static class TrackerSongPaths
{
    /// <summary>The text with the files it names written from the project.</summary>
    /// <param name="text">The tracker text.</param>
    /// <param name="file">The path of its file in the project.</param>
    /// <param name="exists">Whether the project has a file at a path.</param>
    /// <returns>The text; a file that is not next to the text keeps the words it has.</returns>
    public static string ToProject(string text, string file, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(exists);
        string folder = TrackerPaths.Folder(file);
        return folder.Length == 0 ? text : Change(text, path => TrackerPaths.Beside(folder, path) is { } full && exists(full) ? full : path);
    }

    /// <summary>The text with the files that lie in the folder of its new file, or below it, written from that folder, so the file can be read without its song.</summary>
    /// <param name="text">The tracker text, with its files written from the project.</param>
    /// <param name="file">The path of the new file in the project.</param>
    /// <returns>The text; a file from elsewhere keeps the words it has.</returns>
    public static string ToFile(string text, string file)
    {
        string folder = TrackerPaths.Folder(file);
        return folder.Length == 0 ? text : Change(text, path => path.StartsWith(folder + "/", StringComparison.Ordinal) ? path[(folder.Length + 1)..] : path);
    }

    /// <summary>The text with every path behind the word <c>file</c> of a sample or a plugin changed.</summary>
    /// <param name="text">The tracker text.</param>
    /// <param name="change">Gives the new path.</param>
    /// <returns>The text.</returns>
    public static string Change(string text, Func<string, string> change)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(change);
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string trimmed = lines[i].TrimStart();
            if (trimmed.StartsWith("sample ", StringComparison.Ordinal) || trimmed.StartsWith("plugin ", StringComparison.Ordinal)) lines[i] = Line(lines[i], change);
        }

        return string.Join('\n', lines);
    }

    // the words of a line one by one, so a name with the word file in it is only a name
    private static string Line(string line, Func<string, string> change)
    {
        StringBuilder all = new();
        bool path = false;
        for (int at = 0; at < line.Length;)
        {
            if (char.IsWhiteSpace(line[at]))
            {
                all.Append(line[at++]);
                continue;
            }

            if (line[at] == '#' && at > 0) return all.Append(line, at, line.Length - at).ToString();
            int end = at + 1;
            bool quoted = line[at] == '"';
            if (quoted)
            {
                while (end < line.Length && line[end] != '"') end += line[end] == '\\' ? 2 : 1;
                end = Math.Min(line.Length, end + 1);
            }
            else
            {
                while (end < line.Length && !char.IsWhiteSpace(line[end])) end++;
            }

            string word = line[at..end];
            if (path)
            {
                string written = quoted ? word.Trim('"') : word, next = change(written);
                word = next == written ? word : "\"" + next + "\"";
            }

            path = !quoted && !path && word == "file";
            all.Append(word);
            at = end;
        }

        return all.ToString();
    }
}
