using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Module navigation of the Playlist (L1.5): a module instance opens its module file.</summary>
public sealed class PlaylistModuleEditorTests
{
    private const string Song = """
        composition "t" { ample 1  tempo 120  master-seed 7 }

        use drumkit as kit {
        }

        bus mix {
          from kit.audio -> audio1
        }
        """;

    private static SpecData Spec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    [Fact]
    public void A_module_instance_offers_its_module_file()
    {
        AmpleDocument doc = Parser.Parse(Song, Spec(), new ParseOptions { RequireProjectLine = false });
        Assert.Equal("modules/drumkit.module", PlaylistEditors.ModuleFile(doc, "kit"));
        Assert.Equal("module", Assert.Single(PlaylistEditors.For(doc, "kit")).Kind);
        Assert.Null(PlaylistEditors.ModuleFile(doc, "mix"));
    }
}
