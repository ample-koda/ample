using System.IO;
using System.Text.RegularExpressions;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The guard of the stand-in lesson (CLAUDE.md, 2026-12-13): Pulse answers a take that is not built yet with silence (<c>PulseProject.SilentPrefix</c>), so every
/// method of the Fuse host that asks for a take must say what it does with a stand-in. A new reader fails here until it is put in the table.
/// </summary>
public sealed class StandInReadersTests
{
    // what each reader does with a stand-in; "IsStandIn" readers must call FuseChainHost.IsStandIn in their body
    private static readonly Dictionary<string, string> Readers = new(StringComparer.Ordinal)
    {
        ["BottomAsync"] = "IsStandIn",   // the source of a chain plays the stand-in and is swapped when the take lands
        ["AnalysesAsync"] = "IsStandIn",   // a normalize waits for the landing (NormalizeLater), any other measured block is refused
        ["MeasureWhenLanded"] = "IsStandIn",   // asks again on every landing, measures only a real take
        ["VocoderOfAsync"] = "IsStandIn",   // the vocoder's two takes: a stand-in plays the dry part until both land (VocoderWhenLanded), #2564
        ["VocoderWhenLanded"] = "IsStandIn",   // asks again on every landing of either take, measures only real takes
        ["TimeBottomAsync"] = "IsStandIn",   // a trim or a chop measures the whole take of its sound first: a stand-in is refused, with the reason
        ["TargetFramesAsync"] = "cache only",   // reads the cache (LookAsync), which never gives a stand-in
        ["UnderCutAsync"] = "cache only",   // only asks whether the take is in the cache: not there keeps the live chain
        ["LookAsync"] = "cache only",   // the one place that reads the cache; a stand-in is never in it
        ["BuildLogged"] = "passes on",   // the one place that asks; its callers decide
    };

    private static readonly Regex Asks = new(@"\b(BuildLogged|BuildBlockAsync|CachedBlockAsync|LookAsync)\(", RegexOptions.CultureInvariant);
    private static readonly Regex Method = new(@"^    (?:private|internal|public|protected)\b.*?\s(\w+)(?:<[\w, ]+>)?\(", RegexOptions.CultureInvariant);

    [Fact]
    public void Every_method_of_the_Fuse_host_that_asks_for_a_take_says_what_it_does_with_a_stand_in()
    {
        string dir = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(dir, "src", "Ample.Serendipity"))) dir = Path.GetDirectoryName(dir)!;
        // the host is one class over several files: a helper in another file is asked too
        string[] files = Directory.GetFiles(Path.Combine(dir, "src", "Ample.Serendipity"), "FuseChainHost*.cs");

        Dictionary<string, string> bodies = new(StringComparer.Ordinal);
        foreach (string file in files)
        {
            string? current = null;
            foreach (string line in File.ReadAllLines(file))
            {
                if (Method.Match(line) is { Success: true } m) current = m.Groups[1].Value;
                if (current is not null) bodies[current] = bodies.GetValueOrDefault(current, string.Empty) + line + "\n";
            }
        }

        string[] askers = bodies.Where(b => b.Value.Split('\n').Any(l => Asks.IsMatch(l) && !l.TrimStart().StartsWith("//", StringComparison.Ordinal)))
            .Select(b => b.Key).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(Readers.Keys.Order(StringComparer.Ordinal), askers);
        foreach ((string name, string rule) in Readers.Where(r => r.Value == "IsStandIn"))
        {
            Assert.True(bodies[name].Contains("IsStandIn(", StringComparison.Ordinal), name + " asks for a take and no longer checks for the stand-in");
        }
    }
}
