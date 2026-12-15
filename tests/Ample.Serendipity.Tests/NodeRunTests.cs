using System.Diagnostics;
using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The helper that runs node for the parity tests: it gives the output, and a script that never ends is stopped at the limit instead of holding the run.</summary>
public sealed class NodeRunTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-noderun-" + Guid.NewGuid().ToString("N")[..8]);

    public NodeRunTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); }
        catch (IOException) { /* left for the next clean-up */ }
    }

    private string Script(string text)
    {
        string file = Path.Combine(folder, Guid.NewGuid().ToString("N")[..8] + ".mjs");
        File.WriteAllText(file, text);
        return file;
    }

    [Fact]
    public void The_output_of_a_script_that_ends_is_given()
    {
        Assert.Equal("[1,2,3]", NodeRun.Output(Script("console.log(JSON.stringify([1, 2, 3]));")).Trim());
    }

    [Fact]
    public void A_script_that_never_ends_is_stopped_at_the_limit_and_the_test_fails_with_that_reason()
    {
        string file = Script("console.log('started'); setInterval(() => {}, 1000);");
        Stopwatch clock = Stopwatch.StartNew();
        TimeoutException ex = Assert.Throws<TimeoutException>(() => NodeRun.Output(file, TimeSpan.FromSeconds(2)));
        Assert.Contains("did not finish", ex.Message, StringComparison.Ordinal);
        // test-pattern-ok: a liveness bound: a 2 s limit on an endless script; 20 s only shows the script was stopped
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), "the limit was not kept: " + clock.Elapsed);
    }

    [Fact]
    public void A_script_that_ends_with_an_error_fails_with_what_node_said()
    {
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => NodeRun.Output(Script("throw new Error('wrong-number');")));
        Assert.Contains("wrong-number", ex.Message, StringComparison.Ordinal);
    }
}
