using System.Diagnostics;
using System.IO;
using Xunit.Abstractions;

namespace Ample.Serendipity.Tests;

/// <summary>What reading a song costs at a knob move. Runs only with AMPLE_PARSE_SONG.</summary>
public sealed class FuseKnobParseMeasureTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Parse_time()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_PARSE_SONG") is not { Length: > 0 } song) return;
        string folder = Path.Combine(Path.GetTempPath(), "ample-parse-" + Guid.NewGuid().ToString("N"));
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Ample.sln"))) root = root.Parent;
        using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), root!.FullName);
        string text = await File.ReadAllTextAsync(song);
        for (int i = 0; i < 6; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch watch = Stopwatch.StartNew();
            int blocks = session.ParseForPlay(text).Blocks.Count;
            output.WriteLine($"parse {i}: {watch.Elapsed.TotalMilliseconds:0} ms, {blocks} blocks, {(GC.GetAllocatedBytesForCurrentThread() - before) >> 20} MB allocated");
        }
    }
}
