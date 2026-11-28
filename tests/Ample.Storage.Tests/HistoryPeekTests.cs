using Ample.Storage.History;

namespace Ample.Storage.Tests;

/// <summary>An encrypted project's history is not peeked, as its journal is not.</summary>
public sealed class HistoryPeekTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ample-peek-").FullName;

    public void Dispose() => Directory.Delete(root, true);

    [Fact]
    public void An_encrypted_project_gives_no_points()
    {
        Directory.CreateDirectory(Path.Combine(root, ".ample"));
        File.WriteAllText(Path.Combine(root, ".ample", "history.db"), "not read");   // would fail to open if it were read
        File.WriteAllText(Ample.Storage.Security.ProjectEncryption.FileOf(root), "{}");
        Assert.Empty(HistoryPeek.Newest(root));
        Assert.Null(HistoryPeek.One(root, "abc", string.Empty));
    }
}
