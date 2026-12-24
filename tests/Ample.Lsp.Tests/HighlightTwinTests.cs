using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Ample.Language.Highlighting;

namespace Ample.Lsp.Tests;

/// <summary>
/// The two lexers of the highlighters (AmpleHighlighter in C#, web/codemirror/ample-lexer.mjs) compared piece by piece: the line, the start and the length in UTF-16
/// units, the kind and the order. On the written cases, on every song and component of the repository, and on songs with edits no one would record.
/// </summary>
public sealed class HighlightTwinTests
{
    private static readonly string[] Folders = ["spec-tests", "web/remix/demos", "docs", "demo-projects", "content", "tools", "music", "made"];

    private static readonly string[] Inserts =
        ["\"", "#", "/*", "*/", "{", "}", "(", ")", "[", "]", ";", "->", "-", ".", "..", "@", "|>", " (", "\t", "\r", "\u00e9", "\ud83c\udfb9", "9", "x", "blob \"a\" {", "let ", "from ", " disabled"];

    public static TheoryData<string> Cases()
    {
        using JsonDocument json = ReadCases();
        return [.. json.RootElement.GetProperty("cases").EnumerateArray().Select(c => c.GetProperty("name").GetString()!)];
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_written_case_has_exactly_its_pieces(string name)
    {
        using JsonDocument json = ReadCases();
        JsonElement one = json.RootElement.GetProperty("cases").EnumerateArray().Single(c => c.GetProperty("name").GetString() == name);
        JsonElement before = one.TryGetProperty("before", out JsonElement own) ? own : json.RootElement.GetProperty("block");
        string line = one.GetProperty("line").GetString()!;
        List<HighlightPiece> pieces = [];
        HighlightState state = default;
        foreach (JsonElement above in before.EnumerateArray()) state = AmpleHighlighter.TokenizeLine(above.GetString()!, state, pieces);
        AmpleHighlighter.TokenizeLine(line, state, pieces);

        List<(int, int, string)> expected = [];
        int at = 0;
        foreach (string piece in one.GetProperty("pieces").GetString()!.Split(' '))
        {
            int colon = piece.IndexOf(':', StringComparison.Ordinal);
            string text = piece[(colon + 1)..];
            int start = line.Replace(' ', '_').IndexOf(text, at, StringComparison.Ordinal);
            Assert.True(start >= 0, $"{text} does not follow in {line}");
            expected.Add((start, text.Length, piece[..colon]));
            at = start + text.Length;
        }

        Assert.Equal(expected, pieces.Select(p => (p.Start, p.Length, HighlightTable.Look(p.Kind).Id)));
    }

    [Fact]
    public void Every_song_has_the_same_spans_in_the_web_lexer()
    {
        List<string> files = [.. Folders.Select(f => Path.Combine(Root.Dir, f)).Where(Directory.Exists)
            .SelectMany(f => Directory.EnumerateFiles(f, "*.ample?", SearchOption.AllDirectories)).Order(StringComparer.Ordinal)];
        Assert.True(files.Count > 200, $"{files.Count} files");
        Compare(files.Select(f => (Path.GetRelativePath(Root.Dir, f), File.ReadAllText(f).ReplaceLineEndings("\n"))));
    }

    [Fact]
    public void Songs_with_random_edits_have_the_same_spans_in_the_web_lexer()
    {
        string[] songs = [.. Directory.GetFiles(Path.Combine(Root.Dir, "spec-tests/highlighting/songs")).Order(StringComparer.Ordinal).Select(f => File.ReadAllText(f).ReplaceLineEndings("\n"))];
        Random random = new(3039);
        List<(string, string)> texts = [];
        for (int i = 0; i < 1500; i++)
        {
            StringBuilder text = new(songs[random.Next(songs.Length)]);
            for (int edit = random.Next(1, 12); edit > 0; edit--)
            {
                int at = random.Next(text.Length);
                if (random.Next(3) == 0) text.Remove(at, Math.Min(random.Next(1, 9), text.Length - at));
                else text.Insert(at, Inserts[random.Next(Inserts.Length)]);
            }

            texts.Add(($"edit {i}", text.ToString()));
        }

        Compare(texts);
    }

    private static JsonDocument ReadCases() => JsonDocument.Parse(File.ReadAllText(Path.Combine(Root.Dir, "spec-tests/highlighting/cases.json")));

    private static void Compare(IEnumerable<(string Name, string Text)> all)
    {
        List<(string Name, string Text)> texts = [.. all];
        string file = Path.Combine(Path.GetTempPath(), $"ample-spans-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(file, JsonSerializer.Serialize(texts.Select(t => t.Text)));
            string[] web = JsonSerializer.Deserialize<string[]>(Node(Path.Combine(Root.Dir, "tools/highlight-spans.mjs"), file))!;
            Assert.Equal(texts.Count, web.Length);
            for (int i = 0; i < web.Length; i++)
            {
                string mine = HighlightSpans.Of(texts[i].Text);
                if (mine == web[i]) continue;
                string[] a = mine.Split('\n'), b = web[i].Split('\n');
                int row = Enumerable.Range(0, Math.Min(a.Length, b.Length)).FirstOrDefault(r => a[r] != b[r], Math.Min(a.Length, b.Length) - 1);
                int line = int.TryParse(a[row].Split(':')[0], CultureInfo.InvariantCulture, out int number) ? number : 0;
                Assert.Fail($"{texts[i].Name}, row {row + 1}:\n  C#   {a[row]}\n  web  {b[row]}\n  text {texts[i].Text.Split('\n').ElementAtOrDefault(line - 1)}");
            }
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static string Node(string script, string argument)
    {
        ProcessStartInfo start = new("node") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Encoding.UTF8 };
        start.ArgumentList.Add(script);
        start.ArgumentList.Add(argument);
        using Process node = Process.Start(start) ?? throw new IOException("node did not start.");
        Task<string> output = node.StandardOutput.ReadToEndAsync(), error = node.StandardError.ReadToEndAsync();
        if (!node.WaitForExit(120_000))
        {
            node.Kill(entireProcessTree: true);
            throw new TimeoutException("node did not finish in 120 seconds and was stopped.");
        }

        node.WaitForExit();   // the streams are complete now
        Assert.True(node.ExitCode == 0, error.GetAwaiter().GetResult());
        return output.GetAwaiter().GetResult();
    }
}

/// <summary>The spans of the C# lexer as text; the twin of formatSpans in tools/highlight-spans.mjs.</summary>
internal static class HighlightSpans
{
    /// <summary>A row for each line that has pieces: "line: start+length kind, start+length kind".</summary>
    /// <param name="text">The text, with LF line ends.</param>
    /// <returns>The rows.</returns>
    public static string Of(string text)
    {
        StringBuilder result = new();
        List<HighlightPiece> pieces = [];
        HighlightState state = default;
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            state = AmpleHighlighter.TokenizeLine(lines[i], state, pieces);
            if (pieces.Count == 0) continue;
            result.Append(CultureInfo.InvariantCulture, $"{i + 1}: {string.Join(", ", pieces.Select(p => $"{p.Start}+{p.Length} {HighlightTable.Look(p.Kind).Id}"))}\n");
        }

        return result.ToString();
    }
}
