using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>A choke written as <c>choke { self }</c> has no value: AMP1128 says so and its fix writes <c>self on</c>.</summary>
public sealed class ChokeSelfFixTests
{
    private const string Song = "composition \"c\" { ample 1  tempo 120  master-seed 1 }\n\nsampler p at 1 for 1 {\n  zone 1 { file samples/a.wav }\n  choke { self }\n}\n\n"
        + "master out {\n  from p.audio -> audio\n}\n";

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, EngineRig.Spec);
    }

    [Fact]
    public void A_choke_self_without_a_value_gets_its_own_code_and_a_fix_that_writes_self_on()
    {
        Ample.Language.Diagnostic d = Assert.Single(Parse(Song).Diagnostics, x => x.Code == "AMP1128");
        Assert.Contains("self on", d.Message, StringComparison.Ordinal);
        Fix fix = d.Fix!;
        string[] lines = Song.Split('\n');
        string line = lines[fix.Line - 1];
        string fixedLine = line[..(fix.Col - 1)] + fix.Text + line[(fix.EndCol - 1)..];
        Assert.Equal("  choke { self on }", fixedLine);
        lines[fix.Line - 1] = fixedLine;
        Assert.DoesNotContain(Parse(string.Join('\n', lines)).Diagnostics, x => x.Severity == Severity.Error);
    }

    [Fact]
    public void Other_options_without_a_value_keep_the_general_message()
    {
        Assert.Contains(Parse(Song.Replace("choke { self }", "choke { fade }", StringComparison.Ordinal)).Diagnostics, x => x.Code == "AMP1125");
        Assert.DoesNotContain(Parse(Song.Replace("choke { self }", "choke { self on }", StringComparison.Ordinal)).Diagnostics, x => x.Code is "AMP1125" or "AMP1128");
    }
}
