using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Instruments;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// A block may not read the private folder of its project (.ample: takes, history, settings, backups) as a file it names, however the path is
/// written. <see cref="EngineFiles.Resolve"/> asks <see cref="ProjectPath.IsPrivate(string)"/>, the one rule for it.
/// </summary>
public sealed class EnginePrivateFolderTests : IDisposable
{
    private readonly string work = Directory.CreateTempSubdirectory("ample-private-").FullName;
    private readonly string project;

    public EnginePrivateFolderTests()
    {
        project = Path.Combine(work, "project");
        Files(Path.Combine(project, ".ample"));
        Files(Path.Combine(project, "real"));
        Directory.CreateDirectory(Path.Combine(project, "sub"));
    }

    /// <summary>The spellings of a path into the private folder (CLAUDE.md security rule: try every spelling).</summary>
    public static TheoryData<string> Spellings => new()
    {
        ".ample/{0}", "./.ample/{0}", "sub/../.ample/{0}", ".AMPLE/{0}", ".Ample/{0}", ".ample\\{0}", "sub\\..\\.ample\\{0}", ".\\.AMPLE\\{0}",
        ".ample//{0}", ".ample/./{0}", "real/../.ample/{0}", "./sub/./../.ample/{0}",
    };

    [Theory]
    [MemberData(nameof(Spellings))]
    public void The_private_folder_is_refused_by_every_file_read_of_the_engine(string spelling)
    {
        string P(string file) => string.Format(System.Globalization.CultureInfo.InvariantCulture, spelling, file);
        Assert.Equal("AMP5202", Code(() => EngineFiles.Resolve(project, P("a.wav"))));
        Refused(() => ImportAudioRenderer.FileOf(project, Block("import-audio", "file", P("a.wav"))));
        Refused(() => ImportAudioRenderer.FileOf(project, Block("sampler", "file", P("a.wav"))));
        Refused(() => BuiltInRenderers.MidiFile(project, Block("midi", "file", P("a.mid"))));
        Refused(() => BuiltInRenderers.LyricsFile(project, Block("lyrics", "file", P("words.txt"))));
        Refused(() => SampleSet.ResolveFolder(project, null, P("kit")));
        Refused(() => SoundFontAsset.Resolve(project, null, P("font.sf2")));
        Assert.DoesNotContain(BlockFiles.Of(project, null, new AmpleDocument(), Block("voice-clone", "file", P("a.wav"))), Private);
        Assert.DoesNotContain(BlockFiles.Of(project, null, new AmpleDocument(), Block("import-audio", "file", P("a.wav"))), Private);
    }

    [Theory]
    [InlineData(".ample")]
    [InlineData(".ample/")]
    [InlineData("./.ample")]
    [InlineData("AMPLE~1/a.wav")]
    public void The_private_folder_itself_and_its_short_name_are_refused(string path) =>
        Assert.Equal("AMP5202", Code(() => EngineFiles.Resolve(project, path)));

    [Theory]
    [InlineData("%2eample/a.wav")]
    [InlineData(".%61mple/a.wav")]
    [InlineData("%2Eample%2Fa.wav")]
    public void An_encoded_name_is_a_folder_of_its_own_and_not_the_private_folder(string path)
    {
        // nothing decodes these: they name a folder called like that, which is not .ample
        string full = EngineFiles.Resolve(project, path);
        Assert.False(Private(full), full);
    }

    [Theory]
    [InlineData("real/a.wav")]
    [InlineData("my.ample/a.wav")]
    [InlineData(".ample-kit/a.wav")]
    [InlineData("sub/../real/a.wav")]
    public void Other_folders_still_resolve(string path) =>
        Assert.Equal(Path.GetFullPath(Path.Combine(project, path)), EngineFiles.Resolve(project, path));

    [Fact]
    public void Only_the_backup_form_reaches_the_private_folder_and_it_keeps_the_other_checks()
    {
        Assert.Equal(Path.GetFullPath(Path.Combine(project, ".ample", "a.wav")), EngineFiles.ResolveWithPrivate(project, ".ample/a.wav"));
        Assert.Equal("AMP5201", Code(() => EngineFiles.ResolveWithPrivate(project, "../outside/a.wav")));
        Assert.Equal("AMP5202", Code(() => EngineFiles.ResolveWithPrivate(project, "C:/x/a.wav")));
        Assert.Equal("AMP5202", Code(() => EngineFiles.ResolveWithPrivate(project, "AMPLE~1/a.wav")));
    }

    [Fact]
    public void A_link_inside_the_project_that_leads_into_the_private_folder_is_refused()
    {
        string inner = Path.Combine(project, "inner"), deeper = Path.Combine(project, "sub", "deeper");
        TestLinks.Folder(inner, Path.Combine(project, ".ample"));   // a junction on Windows, a symbolic link elsewhere: the test runs everywhere (#2523)
        TestLinks.Folder(deeper, inner);   // a link to the link
        Assert.Equal("AMP5202", Code(() => EngineFiles.Resolve(project, "inner/a.wav")));
        // another case is the link only on a file system that ignores case (Windows); elsewhere INNER is a folder that is not there, and nothing is read
        if (Directory.Exists(Path.Combine(project, "INNER"))) Assert.Equal("AMP5202", Code(() => EngineFiles.Resolve(project, "./INNER/kit/kick.wav")));
        else Assert.False(File.Exists(EngineFiles.Resolve(project, "./INNER/kit/kick.wav")));
        Assert.Equal("AMP5202", Code(() => EngineFiles.Resolve(project, "sub\\deeper\\a.wav")));
        Assert.Equal("AMP5202", Code(() => EngineFiles.Resolve(project, "inner")));
        Assert.Equal("AMP5202", Code(() => { _ = ImportAudioRenderer.FileOf(project, Block("import-audio", "file", "inner/a.wav")); }));
        Assert.Null(BuiltInRenderers.LyricsFile(project, Block("lyrics", "file", "sub/deeper/words.txt")));   // the file is there: null is the refusal
        Assert.Equal(Path.Combine(project, "real", "a.wav"), EngineFiles.Resolve(project, "real/a.wav"));
    }

    public void Dispose()
    {
        foreach (string link in new[] { Path.Combine(project, "sub", "deeper"), Path.Combine(project, "inner") })
        {
            try { if (Directory.Exists(link)) Directory.Delete(link, false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        try { Directory.Delete(work, true); }
        catch (IOException) { }
    }

    private static void Files(string folder)
    {
        Directory.CreateDirectory(Path.Combine(folder, "kit"));
        byte[] wav = Wav.Encode(new short[441], 44100);
        File.WriteAllBytes(Path.Combine(folder, "a.wav"), wav);
        File.WriteAllBytes(Path.Combine(folder, "kit", "kick.wav"), wav);
        File.WriteAllBytes(Path.Combine(folder, "a.mid"), Encoding.ASCII.GetBytes("MThd not a real file"));
        File.WriteAllBytes(Path.Combine(folder, "font.sf2"), Encoding.ASCII.GetBytes("RIFF not a real font"));
        File.WriteAllText(Path.Combine(folder, "words.txt"), "secret words");
    }

    private static BlockNode Block(string type, string name, string value)
    {
        BlockNode block = new() { Type = type, Name = "b" };
        block.Parameters.Add(new Parameter(name, value, 0));
        return block;
    }

    private bool Private(string file) => Path.GetFullPath(file).StartsWith(Path.Combine(project, ".ample"), StringComparison.OrdinalIgnoreCase)
        && (Path.GetFullPath(file).Length == Path.Combine(project, ".ample").Length || Path.GetFullPath(file)[Path.Combine(project, ".ample").Length] is '\\' or '/');

    private void Refused(Func<string?> read)
    {
        string? got;
        try
        {
            got = read();
        }
        catch (AmpleException ex)
        {
            Assert.Equal("AMP5202", ex.DiagnosticCode);
            return;
        }

        Assert.True(got is null || !Private(got), $"read the private folder: {got}");
    }

    private static string Code(Action read)
    {
        try
        {
            read();
            return "no error";
        }
        catch (AmpleException ex)
        {
            return ex.DiagnosticCode;
        }
    }

    private static string Code(Func<string> read) => Code(() => { _ = read(); });
}
