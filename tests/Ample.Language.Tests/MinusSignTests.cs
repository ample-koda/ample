namespace Ample.Language.Tests;

/// <summary>Owner rule: UI text writes the hyphen-minus "-", never the minus sign U+2212, in the Studio, web and Remix (hints, summaries, hovers, popups, buttons).</summary>
public sealed class MinusSignTests
{
    private const char MinusSign = (char)0x2212;
    private static readonly string[] Roots = ["src", "web"];

    [Fact]
    public void Drum_hints_and_gutter_marks_write_the_hyphen_minus()
    {
        string song = "composition \"x\" { ample 2  tempo 120  master-seed 1 }\ndrums d {\n  kit ample-circuit\n"
            + "  pattern kick:x.......x.......@l-2,t-3 snare:....x.......x...\n}\n";
        Assert.Equal("beats 1, 3 · level -2 · tune -3", DrumLineActions.Hints(song.Split('\n'), 3)[0].Text);
        string expanded = LineActions.Apply(song, LineActions.At(song, 3).Single(a => a.Id == "drums.expand"));
        Assert.Equal("-", Assert.Single(LineActions.GutterAt(expanded, 3)).Glyph);
    }

    [Fact]
    public void No_source_file_of_the_studio_web_or_remix_holds_the_minus_sign()
    {
        string root = RepoRoot();
        string escape = (char)92 + "u2212";
        string[] kinds = [".cs", ".xaml", ".js", ".mjs", ".html", ".css"];
        string[] skip = ["web/vendor/", "/bin/", "/obj/", "/node_modules/"];
        string[] hits = [.. Roots
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(root, d), "*", SearchOption.AllDirectories))
            .Where(f => kinds.Contains(Path.GetExtension(f), StringComparer.Ordinal))
            .Select(f => Path.GetRelativePath(root, f).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(f => !skip.Any(s => ("/" + f).Contains(s, StringComparison.Ordinal) || f.StartsWith(s, StringComparison.Ordinal)))
            .Where(f => File.ReadAllText(Path.Combine(root, f)) is var s && (s.Contains(MinusSign, StringComparison.Ordinal) || s.Contains(escape, StringComparison.Ordinal)))];
        Assert.Empty(hits);
    }

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Ample.sln"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("Ample.sln not found above the test folder");
    }
}
