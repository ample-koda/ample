using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Instruments;
using Ample.Audio.IO;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// Security finding 64: a link (a junction on Windows, a symbolic link elsewhere) inside a project that leads out of it must not let a block read a file
/// outside the project, through any of the engine's file reads, however the path is written. A link that stays inside the project, and the links of an
/// assistant stage into the project it copies (<see cref="EngineFiles.AllowLinks"/>), still work.
/// </summary>
public sealed class EngineLinkEscapeTests : IDisposable
{
    private readonly string work = Directory.CreateTempSubdirectory("ample-link-escape-").FullName;
    private readonly string project, outside;
    private readonly bool linked;

    public EngineLinkEscapeTests()
    {
        project = Path.Combine(work, "project");
        outside = Path.Combine(work, "outside");
        Directory.CreateDirectory(project);
        Files(outside);
        Files(Path.Combine(project, "real"));
        linked = Link(Path.Combine(project, "linked"), outside) && Link(Path.Combine(project, "inner"), Path.Combine(project, "real"));
    }

    /// <summary>The spellings of one path through the link (CLAUDE.md security rule 12).</summary>
    public static TheoryData<string> Spellings => new() { "linked/{0}", "./linked/{0}", "LINKED/{0}", "linked\\{0}", "real/../linked/{0}", "linked/./{0}", "linked//{0}" };

    [Theory]
    [MemberData(nameof(Spellings))]
    public void A_link_out_of_the_project_is_refused_by_every_file_read_of_the_engine(string spelling)
    {
        if (!linked) return;   // no junction or link could be made here (reported by the next test)
        string P(string file) => string.Format(System.Globalization.CultureInfo.InvariantCulture, spelling, file);
        if (spelling.StartsWith("LINKED", StringComparison.Ordinal) && !Directory.Exists(Path.Combine(project, "LINKED")))
        {
            // a case-sensitive file system: LINKED is another folder, which does not exist, and not the link; no link is crossed and nothing outside can be read through it
            Assert.False(File.Exists(Path.Combine(project, P("a.wav"))));
            Assert.False(File.Exists(EngineFiles.Resolve(project, P("a.wav"))));
            return;
        }

        Assert.Equal("AMP5203", Code(() => EngineFiles.Resolve(project, P("a.wav"))));
        Refused(() => ImportAudioRenderer.FileOf(project, Block("import-audio", "file", P("a.wav"))));
        Refused(() => ImportAudioRenderer.FileOf(project, Block("sampler", "file", P("a.wav"))));
        Refused(() => BuiltInRenderers.MidiFile(project, Block("midi", "file", P("a.mid"))));
        Refused(() => BuiltInRenderers.LyricsFile(project, Block("lyrics", "file", P("words.txt"))));
        Refused(() => SampleSet.ResolveFolder(project, null, P("kit")));
        Refused(() => SoundFontAsset.Resolve(project, null, P("font.sf2")));
        Assert.Empty(SequencerFiles.Of(project, null, Block("sequencer", "file", P("beat.ampleseq"))));
        Assert.DoesNotContain(BlockFiles.Of(project, null, new AmpleDocument(), Block("voice-clone", "file", P("a.wav"))), Through);
        Assert.DoesNotContain(BlockFiles.Of(project, null, new AmpleDocument(), Block("import-audio", "file", P("a.wav"))), Through);
        Assert.Equal("AMP5203", Code(() => Render("midi", "file", P("a.mid"))));
        Assert.Equal("AMP5203", Code(() => Render("sequencer", "file", P("beat.ampleseq"))));

        // a tracker: its file, and a sample that its text names (a spelling that is no clean path is refused before the link is looked at)
        Assert.Empty(TrackerFiles.Of(project, null, Block("tracker", "file", P("tune.ampletracker"))));
        Assert.Matches("^AMP520[13]$", Code(() => Render("tracker", "file", P("tune.ampletracker"))));
        BlockNode text = Block("tracker", "source", $"tracker 1\nformat it\nsample 1 \"a\" file \"{P("a.wav").Replace("\\", "\\\\", StringComparison.Ordinal)}\" rate 44100\n");
        Assert.DoesNotContain(BlockFiles.Of(project, null, new AmpleDocument(), text), Through);
        Assert.Null(TrackerFiles.SampleSource(project, string.Empty)(P("a.wav")));
    }

    [Fact]
    public void A_link_that_stays_inside_the_project_and_a_registered_stage_link_still_resolve()
    {
        Assert.True(linked || !OperatingSystem.IsWindows(), "a junction could not be made on Windows");
        if (!linked) return;
        Assert.Equal(Path.Combine(project, "inner", "a.wav"), ImportAudioRenderer.FileOf(project, Block("import-audio", "file", "inner/a.wav")));
        Assert.Equal(Path.Combine(project, "real", "a.wav"), ImportAudioRenderer.FileOf(project, Block("import-audio", "file", "real/a.wav")));
        try
        {
            EngineFiles.AllowLinks(project, outside);
            Assert.Equal(Path.Combine(project, "linked", "a.wav"), ImportAudioRenderer.FileOf(project, Block("import-audio", "file", "linked/a.wav")));
            // another project with the same kind of link has no such right
            string other = Path.Combine(work, "other");
            Directory.CreateDirectory(other);
            Assert.True(Link(Path.Combine(other, "linked"), outside));
            Assert.Equal("AMP5203", Code(() => EngineFiles.Resolve(other, "linked/a.wav")));
        }
        finally
        {
            EngineFiles.ForgetLinks(project);
        }

        Assert.Equal("AMP5203", Code(() => EngineFiles.Resolve(project, "linked/a.wav")));
    }

    [Theory]
    [InlineData("../outside/a.wav", "AMP5201")]
    [InlineData("C:/x/a.wav", "AMP5202")]
    [InlineData("/x/a.wav", "AMP5201")]
    [InlineData("AMPLE~1/a.wav", "AMP5202")]
    public void The_other_ways_out_stay_refused(string path, string code) => Assert.Equal(code, Code(() => EngineFiles.Resolve(project, path)));

    public void Dispose()
    {
        foreach (string link in new[] { Path.Combine(project, "linked"), Path.Combine(project, "inner"), Path.Combine(work, "other", "linked") })
        {
            try { if (Directory.Exists(link)) Directory.Delete(link, false); }
            catch (IOException) { }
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
        File.WriteAllText(Path.Combine(folder, "beat.ampleseq"), "not a sequence");
        File.WriteAllText(Path.Combine(folder, "tune.ampletracker"), "tracker 1\nformat it\n");
    }

    private static bool Link(string link, string target)
    {
        if (OperatingSystem.IsWindows()) return Junction.TryCreate(link, target);
        try
        {
            Directory.CreateSymbolicLink(link, target);   // not run here: a symbolic link on Linux (say so in the register)
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    private static BlockNode Block(string type, string name, string value)
    {
        BlockNode block = new() { Type = type, Name = "b" };
        block.Parameters.Add(new Parameter(name, value, 0));
        return block;
    }

    private void Render(string type, string name, string value)
    {
        IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == type);
        RenderRequest request = new(Block(type, name, value), EngineRig.Spec.Templates[type], 44100, 88200, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]>(), 7, project);
        renderer.RenderAsync(request, CancellationToken.None).AsTask().GetAwaiter().GetResult();
    }

    private bool Through(string file) => Path.GetFullPath(file).StartsWith(Path.Combine(project, "linked"), StringComparison.OrdinalIgnoreCase);

    private void Refused(Func<string?> read)
    {
        string? got;
        try
        {
            got = read();
        }
        catch (AmpleException ex)
        {
            Assert.Equal("AMP5203", ex.DiagnosticCode);
            return;
        }

        Assert.True(got is null || !Through(got), $"read through the link: {got}");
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
