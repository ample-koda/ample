using System.Text;
using System.Text.RegularExpressions;
using Ample.Core.Abstractions;

namespace Ample.Core.Tests;

/// <summary>
/// Every <c>new AmpleException(code, ...)</c> in src has a runtime code (AMP5xxx). With any other code the constructor throws its own
/// ArgumentException and the real message is lost (a wrong midi-clip note said "Runtime diagnostic codes must use the AMP5xxx form").
/// </summary>
public sealed partial class RuntimeCodeScanTests
{
    private const string Throw = "new AmpleException(";

    // codes that are not written in the call: the SQLite triggers of the stores raise AMP52xx and the catch finds them with IndexOf("AMP52")
    private static readonly HashSet<string> Derived = ["ex.Message.Substring(at, 7)"];

    [Fact]
    public void Every_runtime_throw_has_an_AMP5xxx_code()
    {
        string root = RepoRoot();
        List<string> wrong = [];
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel.Contains("/bin/", StringComparison.Ordinal) || rel.Contains("/obj/", StringComparison.Ordinal)) continue;
            string text = File.ReadAllText(file);
            for (int at = text.IndexOf(Throw, StringComparison.Ordinal); at >= 0; at = text.IndexOf(Throw, at + 1, StringComparison.Ordinal))
            {
                string code = FirstArgument(text, at + Throw.Length);
                if (!Allowed(code, text)) wrong.Add($"{rel}:{LineOf(text, at)} {code}");
            }
        }

        Assert.Empty(wrong);
    }

    [Theory]
    [InlineData("\"AMP5508\"", true)]
    [InlineData("\"AMP2012\"", false)]
    [InlineData("\"AMP6030\"", false)]
    [InlineData("Code", true)]
    [InlineData("Other", false)]
    [InlineData("x.StartsWith(\"AMP2221\", StringComparison.Ordinal) ? \"AMP5728\" : \"AMP5729\"", true)]
    [InlineData("x.StartsWith(\"AMP5728\", StringComparison.Ordinal) ? \"AMP2221\" : \"AMP5729\"", false)]
    [InlineData("AmpleException.RuntimeCodeOr(e.Code, \"AMP5702\")", true)]
    [InlineData("AmpleException.RuntimeCodeOr(e.Code, \"AMP2012\")", false)]
    [InlineData("e.Code", false)]
    [InlineData("ex.Message.Substring(at, 7)", true)]
    public void The_scan_tells_a_runtime_code_from_another(string code, bool allowed) =>
        Assert.Equal(allowed, Allowed(code, "private const string Code = \"AMP5399\";\nprivate const string Other = \"AMP2200\";\n"));

    [Fact]
    public void The_scan_reads_the_first_argument_of_a_call_over_lines() =>
        Assert.Equal("a ? \"AMP5270\" : \"AMP5271\"", FirstArgument("new AmpleException(\n  a ? \"AMP5270\" : \"AMP5271\", $\"x, {y(1, 2)}\")", Throw.Length));

    private static bool Allowed(string code, string file)
    {
        if (Derived.Contains(code)) return true;
        Match literal = Literal().Match(code);
        if (literal.Success) return AmpleException.IsRuntimeCode(literal.Groups[1].Value);
        Match fallback = Fallback().Match(code);
        if (fallback.Success) return AmpleException.IsRuntimeCode(fallback.Groups[1].Value);
        if (Identifier().IsMatch(code))
        {
            Match constant = new Regex("const string " + Regex.Escape(code) + "\\s*=\\s*\"([^\"]*)\"").Match(file);
            return constant.Success && AmpleException.IsRuntimeCode(constant.Groups[1].Value);
        }

        // a choice: both results are codes that are allowed (the condition may name any code)
        int question = TopLevel(code, '?');
        if (question < 0) return false;
        string results = code[(question + 1)..];
        int colon = TopLevel(results, ':');
        return colon >= 0 && Allowed(results[..colon].Trim(), file) && Allowed(results[(colon + 1)..].Trim(), file);
    }

    // the text of the first argument, from the opening parenthesis to the first comma outside brackets and strings
    private static string FirstArgument(string text, int start)
    {
        StringBuilder s = new();
        int depth = 0;
        for (int i = start; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '"')
            {
                int end = i + 1;
                while (end < text.Length && text[end] != '"') end += text[end] == '\\' ? 2 : 1;
                s.Append(text, i, end - i + 1);
                i = end;
                continue;
            }

            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}')
            {
                if (depth == 0) break;
                depth--;
            }
            else if (c == ',' && depth == 0) break;
            s.Append(c);
        }

        return Regex.Replace(s.ToString(), "\\s+", " ").Trim();
    }

    private static int TopLevel(string text, char wanted)
    {
        int depth = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '"')
            {
                i++;
                while (i < text.Length && text[i] != '"') i += text[i] == '\\' ? 2 : 1;
            }
            else if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}') depth--;
            else if (c == wanted && depth == 0) return i;
        }

        return -1;
    }

    private static int LineOf(string text, int at) => text.AsSpan(0, at).Count('\n') + 1;

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Ample.sln"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("Ample.sln not found above the test folder");
    }

    [GeneratedRegex("^\"([^\"]*)\"$")]
    private static partial Regex Literal();

    [GeneratedRegex("^AmpleException\\.RuntimeCodeOr\\(.*, \"([^\"]*)\"\\)$")]
    private static partial Regex Fallback();

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex Identifier();
}
