using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Perform is built only where its sources are (Ample.Serendipity.csproj: EXPERIMENTAL needs Performance/PerformanceWindow.cs). The tests build the Studio with
/// Experimental=true, so Perform is on exactly when the folder is there; a copy of the sources without it must not claim Perform (its settings would show).
/// </summary>
public sealed class PerformGateTests
{
    [Fact]
    public void Perform_is_on_only_where_its_sources_are()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "src", "Ample.Serendipity", "Ample.Serendipity.csproj"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        bool sources = File.Exists(Path.Combine(dir, "src", "Ample.Serendipity", "Performance", "PerformanceWindow.cs"));
        Assert.Equal(Experimental.Perform, sources);   // Perform is a constant of the build: it goes first
    }
}
