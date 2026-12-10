using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Server.Tests;

/// <summary>
/// One table for every caller of the private-folder rule (<see cref="ProjectPath.IsPrivate(string, bool)"/>, CLAUDE.md security rule 11): an export
/// refuses a private folder at any depth (the .ample of a project inside the project too), an engine read the project's own .ample.
/// </summary>
public sealed class PrivateFolderCallersTests : IDisposable
{
    private readonly string project = Directory.CreateTempSubdirectory("ample-private-callers-").FullName;

    /// <summary>The path, whether an export refuses it, whether an engine read refuses it.</summary>
    public static TheoryData<string, bool, bool> Table => new()
    {
        { ".ample/x.txt", true, true },
        { "./.ample/x.txt", true, true },
        { "sub/../.ample/x.txt", true, true },
        { ".AMPLE/x.txt", true, true },
        { ".ample\\x.txt", true, true },
        { ".ample./x.txt", true, true },
        { "AMPLE~1/x.txt", true, true },
        { "sub/.ample/x.txt", true, false },
        { "sub\\.Ample\\x.txt", true, false },
        { "sub/deeper/../.AMPLE/x.txt", true, false },
        { "sub/.ample./x.txt", true, true },     // the engine refuses a name that ends in a dot anyway (AMP5202)
        { "sub/AMPLE~1/x.txt", true, true },     // and the short name of .ample at any depth
        { "my.ample/x.txt", false, false },
        { ".ample-kit/x.txt", false, false },
        { "sub/x.txt", false, false },
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void Every_caller_decides_with_the_one_rule(string path, bool export, bool engine)
    {
        string file = Path.GetFullPath(Path.Combine(project, path.Replace('\\', '/')));   // test set-up only: the file exists, so a refusal is the rule's
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "x");

        Assert.Equal(export, ProjectPath.IsPrivate(path, anyDepth: true));
        if (export) Assert.Equal("AMP5285", Code(() => ProjectExports.Source(project, path)));
        else Assert.Equal(Path.GetFullPath(Path.Combine(project, path)), ProjectExports.Source(project, path));

        Assert.Equal(engine, Code(() => EngineFiles.Resolve(project, path)) != "no error");
    }

    public void Dispose()
    {
        try { Directory.Delete(project, true); }
        catch (IOException) { }
    }

    private static string Code(Func<string> read)
    {
        try
        {
            _ = read();
            return "no error";
        }
        catch (AmpleException ex)
        {
            return ex.DiagnosticCode;
        }
    }
}
