namespace Ample.Plugins.Tests;

/// <summary>#3425: every host object the VST3 glue gives to a plugin answers only its own interfaces (one function, QueryFor), never "yes" to any interface.</summary>
public sealed class Vst3HostObjectsTests
{
    [Fact]
    public void No_host_object_of_the_VST3_glue_answers_every_interface()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "src", "Ample.Plugins.Glue", "Vst3Backend.cs"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        string source = File.ReadAllText(Path.Combine(dir, "src", "Ample.Plugins.Glue", "Vst3Backend.cs"));
        Assert.DoesNotContain("QueryHost", source, StringComparison.Ordinal);
        // each place that puts a query function into a table names one of the functions that go through QueryFor
        string[] allowed = ["QueryStream", "QueryEvents", "QueryParams", "QueryQueue", "QueryHandler", "QueryFrame"];
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(source, @"byte\*, nint\*, int>\)&(\w+)"))
        {
            Assert.Contains(m.Groups[1].Value, allowed);
        }

        foreach (string name in allowed)
        {
            Assert.Contains($"private static int {name}(nint self, byte* iid, nint* obj) => QueryFor(", source, StringComparison.Ordinal);
        }
    }
}
