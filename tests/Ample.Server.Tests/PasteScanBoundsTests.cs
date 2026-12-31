using System.Diagnostics;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Docs;
using Ample.Language;
using Xunit.Abstractions;

namespace Ample.Server.Tests;

/// <summary>
/// What the scan of a paste from another project reads there: only plain files, counted before they are read, and never through a link what the project keeps
/// private or what lies outside it (security findings 284 and 288). The other project is text and files of somebody else.
/// </summary>
public sealed class PasteScanBoundsTests : IDisposable
{
    private const string Head = "composition \"a\" { ample 4  tempo 120  master-seed 1 }\n\n";
    private const string Empty = "composition \"b\" { ample 4  tempo 120  master-seed 1 }\n";
    private const string Twice = "component demo.fx.twice version 1.0.0 {\n  id \"com.demo.twice\"\n  input source: Notes\n  output notes: Notes\n  process {\n    emit source\n  }\n}\n";

    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private static readonly SongEditContext Context = new(Spec, Parse, () => new ParseOptions());

    private readonly ITestOutputHelper log;
    private readonly string temp = Directory.CreateTempSubdirectory("ample-scanbounds-").FullName;

    public PasteScanBoundsTests(ITestOutputHelper log) => this.log = log;

    private string From => Path.Combine(temp, "one");

    private string To => Path.Combine(temp, "two");

    public void Dispose() { try { TestLinks.DeleteTree(temp); } catch (IOException) { } }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    private static void Put(string root, string path, string content)
    {
        string full = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    private BlockPasteSource ComponentSong(string import)
    {
        string song = Head + "import \"" + import + "\"\n\ndemo.fx.twice t {\n}\n";
        ParseOptions options = Ample.Engine.Modules.ModuleService.EditorOptions(song, Spec, p => File.Exists(Path.Combine(From, p)) ? File.ReadAllText(Path.Combine(From, p)) : null);
        return new(Parser.Parse(song, Spec, options), ["t"]);
    }

    // a sequence file is read in full by BlockFiles.Of before Take counts it
    [Fact]
    public void A_sequence_file_is_counted_before_it_is_read()
    {
        Directory.CreateDirectory(From);
        Directory.CreateDirectory(To);
        Put(From, "sequences/big.ampleseq", new string('x', 40_000_000));
        string song = Head + "sequencer s at 1 for 4 {\n  file sequences/big.ampleseq\n}\n";
        BlockPasteSource source = new(Parse(song), ["s"]);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Exception? thrown = Record.Exception(() => BlockFileScan.Of(source, Spec, From, To, null, CancellationToken.None, mostBytes: 1_000_000));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        log.WriteLine($"PROBE1 thrown={thrown?.GetType().Name}: {thrown?.Message}; allocated={allocated / 1_000_000} MB for a 40 MB file and mostBytes 1 MB");
        Assert.True(allocated < 10_000_000, $"the 40 MB file was read before it was counted: {allocated / 1_000_000} MB allocated");
    }

    // a component file is bounded only when mostBytes is given (Serendipity gives none)
    [Fact]
    public void A_component_file_too_large_to_parse_is_refused_whatever_the_limit()
    {
        Directory.CreateDirectory(From);
        Directory.CreateDirectory(To);
        Put(From, "fx.amplec", Twice + string.Concat(Enumerable.Repeat("#" + new string('x', 98) + "\n", 300_000)));   // 30 MB
        Stopwatch watch = Stopwatch.StartNew();
        long before = GC.GetAllocatedBytesForCurrentThread();
        Exception? thrown = Record.Exception(() => BlockFileScan.Of(ComponentSong("fx.amplec"), Spec, From, To, null, CancellationToken.None));
        log.WriteLine($"PROBE1b thrown={thrown?.GetType().Name}: {thrown?.Message}; {watch.ElapsedMilliseconds} ms, allocated {(GC.GetAllocatedBytesForCurrentThread() - before) / 1_000_000} MB");
        Assert.IsType<IOException>(thrown);   // expected-safe: some bound refuses a 30 MB component text
    }

    // a named pipe where a component file is expected hangs the scan in Hash (no bound, no cancel)
    [UnixFact]
    public async Task A_named_pipe_in_place_of_a_component_file_is_refused_and_does_not_hang()
    {
        Directory.CreateDirectory(From);
        Directory.CreateDirectory(To);
        string fifo = Path.Combine(From, "fx.amplec");
        using (Process make = Process.Start(new ProcessStartInfo("mkfifo", fifo) { RedirectStandardInput = true })!) make.WaitForExit();
        using CancellationTokenSource cancel = new();
        // the song is read as the server reads it (ModuleService), which takes a pipe for a file that is not there; the import still stands in the song
        using Ample.Engine.Modules.ModuleService theirs = new(From, (Ample.Storage.Library.Library?)null);
        string song = Head + "import \"fx.amplec\"\n\ndemo.fx.twice t {\n}\n";
        Task<ParseOptions> read = Task.Run(() => theirs.WrittenOptions(song, Spec));
        if (await Task.WhenAny(read, Task.Delay(8000)) != read)
        {
            using FileStream free = new(fifo, FileMode.Open, FileAccess.Write);   // lets the blocked read end
            Assert.Fail("reading the song of the other project hangs on a named pipe");
        }

        BlockPasteSource piped = new(Parser.Parse(song, Spec, await read), ["t"]);
        Assert.Contains(piped.Document.ComponentImports, i => i.Target == "fx.amplec");
        Assert.False(Ample.Audio.IO.PlainFile.Is(fifo));
        Exception? ended = null;
        Task scan = Task.Run(() =>
        {
            try { BlockFileScan.Of(piped, Spec, From, To, null, cancel.Token); }
            catch (IOException ex) { ended = ex; }
        });
        cancel.CancelAfter(1000);
        bool done = await Task.WhenAny(scan, Task.Delay(8000)) == scan;
        log.WriteLine("PROBE1c finished within 8 s (cancel after 1 s): " + done);
        if (!done)
        {
            using FileStream release = new(fifo, FileMode.Open, FileAccess.Write);   // lets the blocked read end
            await Task.WhenAny(scan, Task.Delay(5000));
        }

        Assert.True(done, "the scan hangs on a named pipe and the cancel does not end it");
        // the pipe is a file that is not there for the reader of the song, so the scan has no component file to take; when it does meet it, it refuses
        Assert.True(ended is null || ended.Message.Contains("is not a plain file", StringComparison.Ordinal), ended?.Message);
    }

    // a pipe that a block names as its file: refused by its name before anything opens it (an open of a pipe waits for a writer, and no cancel reaches it)
    [UnixFact]
    public async Task A_named_pipe_that_a_block_names_is_refused_before_it_is_opened()
    {
        Directory.CreateDirectory(Path.Combine(From, "sounds"));
        Directory.CreateDirectory(To);
        string fifo = Path.Combine(From, "sounds", "hit.wav");
        using (Process make = Process.Start(new ProcessStartInfo("mkfifo", fifo) { RedirectStandardInput = true })!) make.WaitForExit();
        BlockPasteSource source = new(Parse(Head + "import-audio one {\n  file sounds/hit.wav\n}\n"), ["one"]);
        Task<Exception?> scan = Task.Run<Exception?>(() => Record.Exception(() => BlockFileScan.Of(source, Spec, From, To, null, CancellationToken.None)));
        Assert.True(await Task.WhenAny(scan, Task.Delay(8000)) == scan, "the scan waits on a named pipe");
        Assert.Contains("is not a plain file", Assert.IsType<IOException>(await scan).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_plain_file_is_one_and_a_folder_a_pipe_and_a_device_are_not()
    {
        Directory.CreateDirectory(From);
        Put(From, "a.txt", "a");
        Assert.True(Ample.Audio.IO.PlainFile.Is(Path.Combine(From, "a.txt")));
        Assert.False(Ample.Audio.IO.PlainFile.Is(From));
        Assert.False(Ample.Audio.IO.PlainFile.Is(Path.Combine(From, "not-there")));
        if (OperatingSystem.IsWindows()) return;   // test-pattern-ok: the lines below need a device and links, which only Unix has here
        Assert.False(Ample.Audio.IO.PlainFile.Is("/dev/zero"));
        File.CreateSymbolicLink(Path.Combine(From, "z"), "/dev/zero");
        Assert.False(Ample.Audio.IO.PlainFile.Is(Path.Combine(From, "z")));
        File.CreateSymbolicLink(Path.Combine(From, "l"), "a.txt");
        Assert.True(Ample.Audio.IO.PlainFile.Is(Path.Combine(From, "l")));
    }

    // a link inside the folder that is the project root itself leads into .ample
    [UnixFact]
    public void A_link_into_the_private_folder_is_not_read()
    {
        Directory.CreateDirectory(From);
        Directory.CreateDirectory(To);
        Put(From, ".ample/secret.bin", "SECRET-OF-THE-PROJECT");
        Put(From, "kick.wav", "k");
        File.CreateSymbolicLink(Path.Combine(From, "x.wav"), ".ample/secret.bin");
        string song = Head + "drums beat at 1 for 1 {\n  kit ./\n  pattern kick:x...\n}\n";
        BlockPasteSource source = new(Parse(song), ["beat"]);
        IOException refused = Assert.Throws<IOException>(() => BlockFileScan.Of(source, Spec, From, To, null, CancellationToken.None));
        Assert.Contains("x.wav is a link", refused.Message, StringComparison.Ordinal);

        // a link to a file of the project that it may give is a file as any other
        File.Delete(Path.Combine(From, "x.wav"));
        File.CreateSymbolicLink(Path.Combine(From, "x.wav"), "kick.wav");
        BlockFilePlan plan = BlockFileScan.Of(source, Spec, From, To, null, CancellationToken.None).For(["beat"]);
        Assert.Null(plan.Error);
        Assert.Contains(plan.Copies, c => c.Destination == "x.wav");
    }

    // two real files that differ only in case (a case sensitive source) collapse to one
    [UnixFact]
    public void Two_files_that_differ_only_in_capitals_are_refused_out_loud()
    {
        Directory.CreateDirectory(From);
        Directory.CreateDirectory(To);
        Put(From, "sounds/Hit.wav", "UPPER");
        Put(From, "sounds/hit.wav", "lower");
        string song = Head + "import-audio one {\n  file sounds/Hit.wav\n}\nimport-audio two {\n  file sounds/hit.wav\n}\n";
        BlockPasteSource source = new(Parse(song), ["one", "two"]);
        // before, one of the two was left out without a word; the project they go to may be on Windows, where both cannot be: said, and nothing is planned
        IOException refused = Assert.Throws<IOException>(() => BlockFileScan.Of(source, Spec, From, To, null, CancellationToken.None));
        Assert.Contains("differ only in capitals", refused.Message, StringComparison.Ordinal);
    }

    // many spellings of one file are one copy; private and steering spellings never are copied
    [Theory]
    [InlineData("./sounds/hit.wav")]
    [InlineData("sounds//hit.wav")]
    [InlineData("sounds/x/../hit.wav")]
    [InlineData("sounds\\hit.wav")]
    public void Spellings_of_one_file_are_one_copy(string spelling)
    {
        Directory.CreateDirectory(From);
        Directory.CreateDirectory(To);
        Put(From, "sounds/hit.wav", "one");
        Directory.CreateDirectory(Path.Combine(From, "sounds", "x"));
        string song = Head + "import-audio one {\n  file sounds/hit.wav\n}\nimport-audio two {\n  file " + spelling + "\n}\n";
        BlockPasteSource source = new(Parse(song), ["one", "two"]);
        BlockFilePlan plan = BlockFileScan.Of(source, Spec, From, To, null, CancellationToken.None).For(["one", "two"]);
        log.WriteLine($"PROBE3c [{spelling}] error={plan.Error} copies={string.Join(",", plan.Copies.Select(c => c.Destination))} text={plan.Source.Document.Text.Replace('\n', '|')}");
        Assert.Null(plan.Error);
        Assert.Single(plan.Copies);
    }

    [Theory]
    [InlineData(".ample/secret.wav")]
    [InlineData(".AMPLE/secret.wav")]
    [InlineData("./.ample/secret.wav")]
    [InlineData("sounds/../.ample/secret.wav")]
    [InlineData(".ample\\secret.wav")]
    [InlineData(".ample./secret.wav")]
    [InlineData(".ample /secret.wav")]
    [InlineData(".git/hit.wav")]
    [InlineData(".GIT/hit.wav")]
    [InlineData("sounds/.vscode/hit.wav")]
    [InlineData("CLAUDE.md")]
    [InlineData("sub/.claude/hit.wav")]
    public void Private_and_steering_places_never_come(string file)
    {
        Directory.CreateDirectory(From);
        Directory.CreateDirectory(To);
        string[] kept = [".ample/secret.wav", ".git/hit.wav", "sounds/.vscode/hit.wav", "CLAUDE.md", "sub/.claude/hit.wav"];
        // Windows has no folder with such a name: a dot or a space at the end is taken off, or the folder is not made
        if (!OperatingSystem.IsWindows()) kept = [.. kept, ".ample./secret.wav", ".ample /secret.wav"];
        foreach (string p in kept) Put(From, p, "SECRET");
        string song = Head + "import-audio one {\n  file " + file + "\n}\n";
        BlockPasteSource source = new(Parse(song), ["one"]);
        Exception? thrown = Record.Exception(() =>
        {
            BlockFilePlan plan = BlockFileScan.Of(source, Spec, From, To, null, CancellationToken.None).For(["one"]);
            log.WriteLine($"PROBE3d [{file}] error={plan.Error} copies={string.Join(",", plan.Copies.Select(c => c.Destination))}");
            foreach (BlockFileCopy c in plan.Copies)
            {
                bool closed = Ample.Audio.IO.ProjectPath.IsPrivate(c.Destination, anyDepth: true) || Ample.Audio.IO.SteeringFiles.Steers(c.Destination);
                Assert.False(closed, "destination " + c.Destination);
            }

            Assert.DoesNotContain(plan.Copies, c => c.Destination.Contains("secret", StringComparison.OrdinalIgnoreCase) && File.ReadAllText(c.Source) == "SECRET" && c.Destination.StartsWith('.'));
        });
        log.WriteLine($"PROBE3d [{file}] thrown={thrown?.GetType().Name}: {thrown?.Message}");
        Assert.True(thrown is null or IOException or AmpleException, thrown?.ToString());
    }

    // a FOLDER that is a link into the private folder: the files in it have plain names, and only the way to them tells
    [UnixFact]
    public void A_folder_that_is_a_link_into_the_private_folder_gives_no_files()
    {
        Directory.CreateDirectory(From);
        Directory.CreateDirectory(To);
        Put(From, ".ample/kit/kick.wav", "SECRET-OF-THE-PROJECT");
        Directory.CreateSymbolicLink(Path.Combine(From, "j"), ".ample/kit");
        string song = Head + "drums beat at 1 for 1 {\n  kit j\n  pattern kick:x...\n}\n";
        BlockPasteSource source = new(Parse(song), ["beat"]);
        Exception? thrown = Record.Exception(() =>
        {
            BlockFilePlan plan = BlockFileScan.Of(source, Spec, From, To, null, CancellationToken.None).For(["beat"]);
            Assert.DoesNotContain(plan.Copies, c => File.ReadAllText(c.Source).Contains("SECRET", StringComparison.Ordinal));
        });
        Assert.True(thrown is null or IOException or AmpleException, thrown?.ToString());
    }

    // a folder link into the private folder, and one to a folder outside the project: a junction on Windows, which needs no right to make, a symbolic link elsewhere
    [Fact]
    public void A_junction_into_the_private_folder_or_out_of_the_project_gives_no_files()
    {
        Directory.CreateDirectory(From);
        Directory.CreateDirectory(To);
        string outside = Path.Combine(temp, "outside");
        Put(From, ".ample/kit/kick.wav", "SECRET-OF-THE-PROJECT");
        Put(outside, "kick.wav", "SECRET-OF-ANOTHER-FOLDER");
        TestLinks.Folder(Path.Combine(From, "j"), Path.Combine(From, ".ample", "kit"));
        TestLinks.Folder(Path.Combine(From, "o"), outside);
        Assert.True(File.Exists(Path.Combine(From, "j", "kick.wav")) && File.Exists(Path.Combine(From, "o", "kick.wav")), "the junctions were not made");
        foreach (string kit in new[] { "j", "o" })
        {
            string song = Head + "drums beat at 1 for 1 {\n  kit " + kit + "\n  pattern kick:x...\n}\n";
            BlockPasteSource source = new(Parse(song), ["beat"]);
            Exception? thrown = Record.Exception(() =>
            {
                BlockFilePlan plan = BlockFileScan.Of(source, Spec, From, To, null, CancellationToken.None).For(["beat"]);
                Assert.DoesNotContain(plan.Copies, c => File.ReadAllText(c.Source).Contains("SECRET", StringComparison.Ordinal));
            });
            Assert.True(thrown is null or IOException or AmpleException, kit + ": " + thrown);
        }
    }

    // the folder of the other project is itself a link: a link inside it that names the real place is a file of that project, as it is for the song that plays it
    [UnixFact]
    public void A_project_opened_through_a_link_gives_the_files_its_own_links_lead_to()
    {
        string real = Path.Combine(temp, "real");
        Directory.CreateDirectory(To);
        Put(real, "sounds/hit.wav", "HIT");
        Put(real, ".ample/secret.wav", "SECRET");
        File.CreateSymbolicLink(Path.Combine(real, "sounds", "l.wav"), Path.Combine(real, "sounds", "hit.wav"));
        Directory.CreateSymbolicLink(From, real);
        BlockPasteSource source = new(Parse(Head + "import-audio one {\n  file sounds/l.wav\n}\n"), ["one"]);
        BlockFilePlan plan = BlockFileScan.Of(source, Spec, From, To, null, CancellationToken.None).For(["one"]);
        Assert.Null(plan.Error);
        Assert.Equal("sounds/l.wav", Assert.Single(plan.Copies).Destination);

        // and the private folder of such a project stays shut
        File.Delete(Path.Combine(real, "sounds", "l.wav"));
        File.CreateSymbolicLink(Path.Combine(real, "sounds", "l.wav"), Path.Combine(real, ".ample", "secret.wav"));
        Exception? thrown = Record.Exception(() =>
            Assert.Empty(BlockFileScan.Of(source, Spec, From, To, null, CancellationToken.None).For(["one"]).Copies));
        Assert.True(thrown is null or IOException or AmpleException, thrown?.ToString());
    }

    // NUL and CON name a device in every folder on many versions of Windows
    [WindowsFact("reserved names are Windows only")]
    public void A_reserved_name_in_a_project_path_is_no_plain_file()
    {
        Directory.CreateDirectory(From);
        foreach (string name in new[] { "NUL", "CON", "NUL.wav" }) Assert.False(Ample.Audio.IO.PlainFile.Is(Path.Combine(From, name)), name);
    }
}
