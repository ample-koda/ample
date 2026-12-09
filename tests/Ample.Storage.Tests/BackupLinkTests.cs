using Ample.Audio.IO;
using Ample.Storage.Backup;

namespace Ample.Core.Tests;

/// <summary>A backup or an export takes what is in the project: a link that leads out of it is left out (security finding 80).</summary>
[Trait("Category", "Backup")]
public sealed class BackupLinkTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-backuplink-").FullName;

    public void Dispose()
    {
        // the links go first, so that deleting the folder never walks through one
        foreach (string link in new[] { "proj/out", "proj/inside", "proj/songs/loop" })
        {
            string full = Path.Combine(folder, link);
            try
            {
                if (Directory.Exists(full)) Directory.Delete(full, false);
            }
            catch (DirectoryNotFoundException)
            {
                // gone with an outer link (Linux)
            }
        }

        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    [Fact]
    public void A_junction_that_leads_out_of_the_project_is_not_listed_and_a_loop_ends()
    {
        if (!OperatingSystem.IsWindows()) return;
        string root = Path.Combine(folder, "proj"), outside = Path.Combine(folder, "outside");
        Directory.CreateDirectory(Path.Combine(root, "songs"));
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(root, "songs", "a.amplet"), "a");
        File.WriteAllText(Path.Combine(outside, "private.txt"), "private");
        Assert.True(Junction.TryCreate(Path.Combine(root, "out"), outside));
        Assert.True(Junction.TryCreate(Path.Combine(root, "inside"), Path.Combine(root, "songs")));
        Assert.True(Junction.TryCreate(Path.Combine(root, "songs", "loop"), root));

        List<string> listed = [.. BackupStore.ProjectFiles(root, true).Select(f => f.Rel)];

        Assert.Equal(["inside/a.amplet", "songs/a.amplet"], listed);
        Assert.Equal(["inside/loop", "out", "songs/loop"], BackupStore.LinksLeftOut(root));   // the loop is reached both ways
    }
}
