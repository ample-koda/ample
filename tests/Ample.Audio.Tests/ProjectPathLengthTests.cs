using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Audio.Tests;

/// <summary>A project path of tens of thousands of parts made the path check quadratic; a path past the limit is refused before the disk is asked (security finding 249).</summary>
public sealed class ProjectPathLengthTests
{
    [Fact]
    public void A_path_past_the_limit_is_refused_before_any_part_is_looked_up()
    {
        string root = Path.GetTempPath();
        string longPath = string.Join('/', Enumerable.Repeat("a", 15_000));

        AmpleException plain = Assert.Throws<AmpleException>(() => ProjectPath.Resolve(root, longPath));
        AmpleException onDisk = Assert.Throws<AmpleException>(() => ProjectPath.Resolve(new PhysicalFileSystem(), root, longPath));

        Assert.Equal("AMP5202", plain.DiagnosticCode);
        Assert.Equal("AMP5202", onDisk.DiagnosticCode);
    }

    [Fact]
    public void A_path_at_the_limit_still_resolves()
    {
        string root = Path.GetTempPath();
        string name = new('b', 100);
        string path = string.Join('/', Enumerable.Repeat(name, 45))[..ProjectPath.MaxPathLength].TrimEnd('/');

        // the cut can leave a part that is shorter, never an error of the length rule
        Assert.StartsWith(Path.GetFullPath(root), ProjectPath.Resolve(root, path), StringComparison.OrdinalIgnoreCase);
    }
}
