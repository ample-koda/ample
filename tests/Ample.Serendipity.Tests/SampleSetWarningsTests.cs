using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Z89: a sample folder that is not there is said; the built-in kit and a folder that is there are not.</summary>
public sealed class SampleSetWarningsTests
{
    [Fact]
    public void Only_a_missing_sample_folder_warns()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        SpecData spec = SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
        string project = Directory.CreateTempSubdirectory("ample-sets-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(project, "samples", "there"));
            File.WriteAllBytes(Path.Combine(project, "samples", "there", "kick.wav"), [0]);
            const string Song = """
                composition "t" { ample 1  tempo 120  master-seed 7 }

                guitar gone {
                  set samples/gone
                }

                guitar there {
                  set samples/there
                }

                drums builtin {
                  kit kit/tape
                }
                """;
            AmpleDocument doc = Parser.Parse(Song, spec, new ParseOptions { RequireProjectLine = false });
            Diagnostic warning = Assert.Single(SampleSetWarnings.For(doc, project));   // a drums kit that is missing is AMP1129 (MissingKitTests)
            Assert.Equal((Severity.Warning, 3), (warning.Severity, warning.Line));
            Assert.Contains("samples/gone", warning.Message);
        }
        finally
        {
            Directory.Delete(project, true);
        }
    }
}
