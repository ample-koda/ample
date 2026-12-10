using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The written value of variant-module is text of the song (it can come from a shared project): it must never open a module outside the project.</summary>
public sealed class VariantModulePathTests
{
    [Fact]
    public void A_variant_module_name_cannot_leave_the_project()
    {
        string parent = Directory.CreateTempSubdirectory("ample-variant-").FullName;
        try
        {
            string root = Path.Combine(parent, "project");
            Directory.CreateDirectory(Path.Combine(root, "modules"));
            File.WriteAllText(Path.Combine(root, "modules", "lead-midi.module"), "x");
            File.WriteAllText(Path.Combine(parent, "outside.module"), "x");   // one folder above the project: "..\..\outside" from modules reaches it
            string rootFull = Path.GetFullPath(root);

            string? normal = SongDocument.VariantModulePath(root, "lead-midi");
            Assert.NotNull(normal);
            Assert.Equal(Path.Combine(rootFull, "modules", "lead-midi.module"), Path.GetFullPath(normal));

            string[] hostile =
            [
                @"..\..\outside", "../../outside", @"..\..\.\outside", @"modules\..\..\outside", Path.Combine(parent, "outside"),
                Path.Combine(parent, "outside").Replace('\\', '/'), @"C:\Windows\x", @"\\server\share\x", "/etc/x", "", "   ",
            ];
            foreach (string module in hostile)
            {
                string? path = SongDocument.VariantModulePath(root, module);
                Assert.True(path is null || Path.GetFullPath(path).StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase), $"'{module}' gave '{path}'");
            }

            Assert.Null(SongDocument.VariantModulePath(root, @"..\..\outside"));
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }
}
