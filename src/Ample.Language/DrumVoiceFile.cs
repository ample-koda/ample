namespace Ample.Language;

/// <summary>
/// The <c>.ampledrum</c> file of a drum-voice block (plan note-tools NT9): the voice sections, as a song writes them, in a file that several songs (and later
/// <c>drums</c>) can use. These are the text rules of Extract (the voices go to a new file and the block names it) and Embed (a file's voices come into the block in
/// place of its <c>file</c> line), and the reading of a file, which is untrusted input (a size cap, only voice sections, a cap on their number).
/// Extract followed by Embed gives the same song text. Writing the file is <c>Ample.Audio.IO.NewProjectFile.Write</c>.
/// </summary>
public static class DrumVoiceFile
{
    /// <summary>The largest file that is read.</summary>
    public const int MaxBytes = 256 * 1024;

    /// <summary>The most voices a file may hold (the hard ceiling of <c>drum-voices</c>).</summary>
    public const int MaxVoices = 256;

    /// <summary>The path an extract writes to first.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The path.</returns>
    public static string DefaultPath(string block) => "drums/" + block + ".ampledrum";

    /// <summary>Whether a path may be a drum voice file: relative and ending in <c>.ampledrum</c> (the project check itself is <c>ProjectPath.Resolve</c>).</summary>
    /// <param name="path">The path.</param>
    /// <returns>True when it may.</returns>
    public static bool IsPath(string path) =>
        !string.IsNullOrWhiteSpace(path) && !StartsAtARoot(path) && path.EndsWith(".ampledrum", StringComparison.OrdinalIgnoreCase);

    // the language library reads no files (ArchitectureTests): a leading separator or a drive letter, refused on every system
    private static bool StartsAtARoot(string path) => path[0] is '/' or '\\' || (path.Length > 1 && path[1] == ':' && char.IsAsciiLetter(path[0]));

    /// <summary>
    /// Which of Extract and Embed a drum voice editor offers (one rule for the web and Serendipity; JavaScript twin: <c>drumVoiceActions</c> in
    /// web/lib/drum-voice-file.mjs): Extract when the block has voices and reads no file yet, Embed when it reads a file. The reason is shown when one is off.
    /// </summary>
    /// <param name="voices">How many voices the block writes in the song.</param>
    /// <param name="file">The file the block reads, or null or empty.</param>
    /// <returns>Whether each is offered, and why Embed is off (null when it is on).</returns>
    public static (bool Extract, bool Embed, string? EmbedOff) Actions(int voices, string? file)
    {
        bool reads = !string.IsNullOrWhiteSpace(file);
        return (voices > 0 && !reads, reads, reads ? null : "Embed in the song is off: the voices are already in the song (it copies the voices of a .ampledrum file).");
    }

    private static string[] LinesOf(string text) => (text ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

    private static int IndentOf(string line) => line.Length - line.TrimStart().Length;

    /// <summary>Moves the voices of a block to a file: they must stand together (only comments and blank lines between them).</summary>
    /// <param name="text">The song.</param>
    /// <param name="block">The block, parsed from that text.</param>
    /// <param name="path">The project path of the new file.</param>
    /// <returns>The new song and the text of the file, or an error.</returns>
    public static (string? Song, string? File, string? Error) Extract(string text, BlockNode block, string path)
    {
        ArgumentNullException.ThrowIfNull(block);
        List<SectionNode> voices = [.. block.Sections.Where(s => s.Kind == "voice").OrderBy(s => s.Line)];
        if (voices.Count == 0) return (null, null, $"{block.Name} keeps no voices in the song.");
        if (block.Parameters.Any(p => p.Name == "file")) return (null, null, $"{block.Name} already reads a file; embed it first.");
        string[] lines = LinesOf(text);
        int first = voices[0].Line, last = voices.Max(v => v.CloseLine);
        for (int i = first; i <= last; i++)
        {
            bool inVoice = voices.Any(v => i >= v.Line && i <= v.CloseLine);
            string t = lines[i].Trim();
            if (!inVoice && t.Length > 0 && !t.StartsWith('#')) return (null, null, $"the voices of {block.Name} do not stand together (line {i + 1}); put them next to each other first.");
        }

        int indent = voices[0].Column;
        string file = string.Join('\n', lines[first..(last + 1)].Select(l => l[Math.Min(indent, IndentOf(l))..])) + "\n";
        string value = System.Text.RegularExpressions.Regex.IsMatch(path, "^[A-Za-z0-9_./:@+-]+$", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1))
            ? path
            : "\"" + path.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
        string song = string.Join('\n', lines[..first].Append(new string(' ', indent) + "file " + value).Concat(lines[(last + 1)..]));
        return (song, file, null);
    }

    /// <summary>Copies the voices of a file into a block in place of its <c>file</c> line (the file itself stays).</summary>
    /// <param name="text">The song.</param>
    /// <param name="block">The block, parsed from that text.</param>
    /// <param name="fileText">The text of the file.</param>
    /// <returns>The new song, or an error.</returns>
    public static (string? Song, string? Error) Embed(string text, BlockNode block, string fileText)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Parameters.LastOrDefault(p => p.Name == "file") is not { } file) return (null, $"{block.Name} reads no file.");
        (IReadOnlyList<SectionNode> read, IReadOnlyList<string> problems) = Read(fileText);
        if (problems.Count > 0) return (null, problems[0]);
        HashSet<string> own = new(block.Sections.Where(s => s.Kind == "voice" && s.Label is not null).Select(s => s.Label!), StringComparer.OrdinalIgnoreCase);
        if (read.FirstOrDefault(v => own.Contains(v.Label!)) is { } twice) return (null, $"{block.Name} has a voice {twice.Label} of its own; the file has one too.");
        string[] lines = LinesOf(text);
        string pad = new(' ', IndentOf(lines[file.Line]));
        IEnumerable<string> body = LinesOf(fileText.TrimEnd('\n', '\r')).Select(l => l.Length == 0 ? string.Empty : pad + l);
        return (string.Join('\n', lines[..file.Line].Concat(body).Concat(lines[(file.EndLine + 1)..])), null);
    }

    /// <summary>Reads a drum voice file: its voice sections, or what is wrong with it.</summary>
    /// <param name="fileText">The text.</param>
    /// <returns>The voices and the problems.</returns>
    public static (IReadOnlyList<SectionNode> Voices, IReadOnlyList<string> Problems) Read(string fileText)
    {
        List<SectionNode> voices = [];
        List<string> problems = [];
        if ((fileText ?? string.Empty).Length > MaxBytes) return (voices, [$"the file is larger than {MaxBytes / 1024} KB"]);
        string[] lines = LinesOf(fileText!);
        for (int i = 0; i < lines.Length; i++)
        {
            string t = lines[i].Trim();
            if (t.Length == 0 || t.StartsWith('#')) continue;
            if (Sections.StartOf(t) != "voice") { problems.Add($"line {i + 1}: a drum voice file holds only voice sections (voice kick {{ preset 808-kick }})"); break; }
            List<SectionProblem> found = [];
            (SectionNode node, int end) = Sections.Read(lines, i, IndentOf(lines[i]), found);
            if (found.Count > 0) { problems.Add($"line {found[0].Line + 1}: {found[0].Message}"); break; }
            if (node.Label is null) { problems.Add($"line {i + 1}: a voice has a name (voice kick {{ ... }})"); break; }
            if (voices.Any(v => string.Equals(v.Label, node.Label, StringComparison.OrdinalIgnoreCase))) { problems.Add($"line {i + 1}: the voice {node.Label} is written twice"); break; }
            voices.Add(node);
            if (voices.Count > MaxVoices) { problems.Add($"the file holds more than {MaxVoices} voices"); break; }
            i = end;
        }

        return (voices, problems);
    }
}
