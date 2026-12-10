using System.IO;
using System.Text.RegularExpressions;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The web knobs keep a table of the values with decimals (studio-math.js FINE); it names the same ones as <see cref="Fine"/>.</summary>
public sealed class KeepsDecimalsTableTests
{
    [Fact]
    public void Every_value_of_the_web_table_keeps_its_decimals_in_the_native_knobs()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Ample.sln"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        string script = File.ReadAllText(Path.Combine(root, "web", "lib", "studio-math.js"));
        string table = Regex.Match(script, @"const FINE = \{(.*?)\};", RegexOptions.Singleline).Groups[1].Value;
        List<(string Type, string Name)> pairs =
        [
            .. Regex.Matches(table, @"(\w+): \[(.*?)\]").SelectMany(m =>
                Regex.Matches(m.Groups[2].Value, @"'(\w+)'").Select(n => (m.Groups[1].Value, n.Groups[1].Value))),
        ];
        Assert.NotEmpty(pairs);
        Assert.All(pairs, p => Assert.True(EffectPanels.Decimals(p.Type, p.Name, "ms", 1, null) == 1, p.Type + "." + p.Name));
    }
}
