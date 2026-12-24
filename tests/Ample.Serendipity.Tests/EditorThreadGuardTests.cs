using System.IO;
using System.Text.RegularExpressions;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The text of a song lives in its editor, which belongs to the UI thread: a <c>Task.Run</c> that read it threw inside a task nobody awaited, and Pulse exact,
/// dynamic and quick never started from the window (#2221 onward, fixed 2026-12-13). The text is read before the work leaves the UI thread.
/// </summary>
public sealed partial class EditorThreadGuardTests
{
    // a read that is a plain string, not an editor (checked by hand): file and the read
    private static readonly HashSet<string> Known = new(StringComparer.Ordinal)
    {
        "SongDocument.ListenVoice.cs one.Text",   // a tuple of strings, made on that thread
        "PulseProject.cs job.Text",   // Job is a record of strings, made on the UI thread
    };

    [GeneratedRegex(@"Task\.Run\(|Task\.Factory\.StartNew\(|ThreadPool\.(?:Unsafe)?QueueUserWorkItem\(")]
    private static partial Regex PoolWork();

    [GeneratedRegex(@"\b[A-Za-z_]\w*\??\.(?:Text|Document|SourceEditor)\b(?!\s*\()")]
    private static partial Regex EditorRead();

    [GeneratedRegex(@"(^|\s)//[^\n]*", RegexOptions.Multiline)]
    private static partial Regex LineComment();

    /// <summary>The reads of an editor's text or document inside work sent to the pool: the whole call up to its matching parenthesis, comments left out.</summary>
    /// <param name="source">C# source.</param>
    /// <returns>The line of each call and the read.</returns>
    internal static List<(int Line, string Read)> Scan(string source)
    {
        string text = LineComment().Replace(source, "$1");
        List<(int, string)> found = [];
        foreach (Match start in PoolWork().Matches(text))
        {
            int i = start.Index + start.Length, depth = 1;
            while (i < text.Length && depth > 0)
            {
                depth += text[i] == '(' ? 1 : text[i] == ')' ? -1 : 0;
                i++;
            }

            int line = text[..start.Index].Count(c => c == '\n') + 1;
            foreach (Match read in EditorRead().Matches(text[start.Index..i])) found.Add((line, read.Value));
        }

        return found;
    }

    [Fact]
    public void The_scan_sees_a_block_lambda_the_other_pool_calls_and_any_name_but_not_a_comment()
    {
        const string Block = "_ = Task.Run(() =>\n{\n    int n = 1;\n    string t = current.Text;\n    return t;\n});\n";
        Assert.Equal(new List<(int, string)> { (1, "current.Text") }, Scan(Block));
        Assert.Equal(new List<(int, string)> { (1, "song.Document") }, Scan("Task.Factory.StartNew(() => Use(song.Document));"));
        Assert.Equal(new List<(int, string)> { (2, "editor.Text") }, Scan("int a = 0;\nThreadPool.QueueUserWorkItem(_ => Use(editor.Text));"));
        Assert.Empty(Scan("_ = Task.Run(() => Use(text)); // not song.Text\n"));
        Assert.Empty(Scan("_ = Task.Run(() => want.Text());"));   // a method call that builds a string
    }

    [Fact]
    public void No_work_sent_to_the_pool_reads_the_text_of_a_song_editor()
    {
        string root = Path.Combine(RepoRoot(), "src", "Ample.Serendipity");
        List<string> found = [];
        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
            foreach ((int line, string read) in Scan(File.ReadAllText(file)))
            {
                if (!Known.Contains(Path.GetFileName(file) + " " + read)) found.Add(Path.GetFileName(file) + ":" + line + " " + read);
            }
        }

        Assert.Empty(found);
    }

    private static string RepoRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }
}
