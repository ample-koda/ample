using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Docs;
using Ample.Language;

namespace Ample.Server.Tests;

/// <summary>The files of blocks that are pasted from another project: what is there already, what is copied, what gets another name, and that a paste writes all of them or none.</summary>
public sealed class BlockFileScanTests : IDisposable
{
    private const string Head = "composition \"a\" { ample 4  tempo 120  master-seed 1 }\n\n";
    private const string Empty = "composition \"b\" { ample 4  tempo 120  master-seed 1 }\n";

    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private static readonly SongEditContext Context = new(Spec, Parse, () => new ParseOptions());

    private readonly string temp = Directory.CreateTempSubdirectory("ample-block-files-").FullName;

    private string From => Path.Combine(temp, "one");

    private string To => Path.Combine(temp, "two");

    public BlockFileScanTests()
    {
        Directory.CreateDirectory(From);
        Directory.CreateDirectory(To);
    }

    public void Dispose() => Directory.Delete(temp, recursive: true);

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    private static void Put(string root, string path, string content)
    {
        string full = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    private BlockPasteResult Paste(string song, params string[] blocks)
    {
        (BlockPasteWork? work, string? error) = BlockPasteWork.FromProject(Empty, Context, new(Parse(song), blocks), From, To, null, CancellationToken.None);
        return work?.Plan(work.Usual) ?? BlockPasteResult.Refuse(error);
    }

    private static string Hit(string file) => Head + "import-audio hit {\n  file " + file + "   # " + file + "\n}\n";

    [Fact]
    public void A_file_that_is_not_there_is_copied_to_the_same_place()
    {
        Put(From, "sounds/hit.wav", "one");
        BlockPasteResult result = Paste(Hit("sounds/hit.wav"), "hit");
        Assert.Null(result.Plan.Error);
        BlockFileCopy copy = Assert.Single(result.Copies);
        Assert.Equal(("sounds/hit.wav", 3L), (copy.Destination, copy.Size));
        BlockFileScan.Write(result.Copies, To, CancellationToken.None);
        Assert.Equal("one", File.ReadAllText(Path.Combine(To, "sounds", "hit.wav")));
        Assert.Equal(["Copied into this project: 1 file (1 KB)."], result.Plan.Notes.Select(n => n.Text));
    }

    [Fact]
    public void The_same_file_is_used_where_it_is_and_another_file_with_that_name_stays_as_it_is()
    {
        Put(From, "sounds/hit.wav", "one");
        Put(To, "sounds/hit.wav", "one");
        BlockPasteResult same = Paste(Hit("sounds/hit.wav"), "hit");
        Assert.Empty(same.Copies);
        Assert.Contains("file sounds/hit.wav", same.Plan.Text, StringComparison.Ordinal);

        Put(To, "sounds/hit.wav", "other");
        Put(To, "sounds/hit-2.wav", "third");
        BlockPasteResult taken = Paste(Hit("sounds/hit.wav"), "hit");
        Assert.Equal("sounds/hit-3.wav", Assert.Single(taken.Copies).Destination);
        Assert.Contains("file sounds/hit-3.wav", taken.Plan.Text, StringComparison.Ordinal);
        Assert.Contains(taken.Plan.Notes, n => n.Text == "sounds/hit.wav is in this project with other content. The copy goes to sounds/hit-3.wav.");
        BlockFileScan.Write(taken.Copies, To, CancellationToken.None);
        Assert.Equal("other", File.ReadAllText(Path.Combine(To, "sounds", "hit.wav")));
    }

    [Fact]
    public void A_folder_of_samples_that_has_other_sounds_gets_another_name_as_a_whole()
    {
        string song = Head + "drums beat at 1 for 1 {\n  kit samples/dusty\n  pattern kick:x...\n}\n";
        Put(From, "samples/dusty/kick.wav", "k");
        Put(From, "samples/dusty/snare.wav", "s");
        Put(To, "samples/dusty/kick.wav", "k");
        Put(To, "samples/dusty/cowbell.wav", "c");
        BlockPasteResult result = Paste(song, "beat");
        Assert.Equal(["samples/dusty-2/kick.wav", "samples/dusty-2/snare.wav"], result.Copies.Select(c => c.Destination).Order(StringComparer.Ordinal));
        Assert.Contains("kit samples/dusty-2\n", result.Plan.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_samples_of_the_voice_map_come_along_and_the_installed_sound_font_is_no_file_of_the_project()
    {
        Put(From, "samples/extra/clap.wav", "c");
        Put(To, "samples/extra/clap.wav", "other");
        BlockPasteResult drums = Paste(Head + "drums beat at 1 for 1 {\n  map clap:samples/extra/clap\n  pattern clap:x...\n}\n", "beat");
        Assert.Equal("samples/extra-2/clap.wav", Assert.Single(drums.Copies).Destination);
        Assert.Contains("map clap:samples/extra-2/clap\n", drums.Plan.Text, StringComparison.Ordinal);
        BlockPasteResult gm = Paste(Head + "gm keys at 1 for 1 {\n  file " + Ample.Audio.Instruments.SoundFontAsset.TemplateDefault + "\n}\n", "keys");
        Assert.DoesNotContain(gm.Plan.Notes, n => n.Kind == "file");
    }

    [Fact]
    public void Every_file_that_is_used_as_it_is_is_looked_at_again_also_the_copy_of_an_earlier_paste_and_a_folder_of_samples()
    {
        void Refused(BlockPasteResult result) => Assert.Throws<IOException>(() => BlockFileScan.WriteAndCheck(result.Copies, result.Uses, To, CancellationToken.None));

        // the same file at the same place
        Put(From, "samples/hit.wav", "one");
        Put(To, "samples/hit.wav", "one");
        BlockPasteResult same = Paste(Hit("samples/hit.wav"), "hit");
        Assert.Empty(same.Copies);
        Assert.Equal("samples/hit.wav", Assert.Single(same.Uses).Destination);
        Assert.Empty(BlockFileScan.WriteAndCheck(same.Copies, same.Uses, To, CancellationToken.None));
        Put(To, "samples/hit.wav", "two");
        Refused(same);

        // the copy that an earlier paste made under a free name
        BlockPasteResult first = Paste(Hit("samples/hit.wav"), "hit");
        BlockFileScan.WriteAndCheck(first.Copies, first.Uses, To, CancellationToken.None);
        BlockPasteResult again = Paste(Hit("samples/hit.wav"), "hit");
        Assert.Empty(again.Copies);
        Assert.Equal("samples/hit-2.wav", Assert.Single(again.Uses).Destination);
        Put(To, "samples/hit-2.wav", "six");
        Refused(again);

        // a folder that is played as a whole gets another sound; what was written for it goes again
        string song = Head + "drums kit {\n  kit samples/kit\n  pattern kick x...x...\n}\n";
        foreach (string root in new[] { From, To }) Put(root, "samples/kit/kick.wav", "k");
        Put(From, "samples/kit/snare.wav", "s");
        BlockPasteResult folder = Paste(song, "kit");
        Assert.Equal("samples/kit/snare.wav", Assert.Single(folder.Copies).Destination);
        Put(To, "samples/kit/clap.wav", "c");
        Refused(folder);
        Assert.False(File.Exists(Path.Combine(To, "samples", "kit", "snare.wav")));
    }

    [Fact]
    public void When_a_file_cannot_be_written_the_ones_before_it_go_again()
    {
        Put(From, "a/one.wav", "1");
        Put(From, "b/two.wav", "2");
        string song = Head + "import-audio one {\n  file a/one.wav\n}\n\nimport-audio two {\n  file b/two.wav\n}\n";
        BlockPasteResult result = Paste(song, "one", "two");
        Assert.Equal(2, result.Copies.Count);
        Put(From, "b/two.wav", "changed");   // after the paste was worked out
        Assert.Throws<IOException>(() => BlockFileScan.Write(result.Copies, To, CancellationToken.None));
        Assert.Empty(Directory.EnumerateFileSystemEntries(To));
    }

    [Theory]
    [InlineData("../x.wav")]
    [InlineData("a/../../x.wav")]
    [InlineData(".ample/x.wav")]
    [InlineData("a/.AMPLE/x.wav")]
    [InlineData("C:/x.wav")]
    public void A_place_outside_the_project_is_never_written(string place)
    {
        Put(From, "x.wav", "1");
        BlockFileCopy copy = new(Path.Combine(From, "x.wav"), place, 1, "none");
        Exception thrown = Assert.ThrowsAny<Exception>(() => BlockFileScan.Write([copy], To, CancellationToken.None));
        Assert.True(thrown is IOException or AmpleException, thrown.ToString());
        Assert.Empty(Directory.EnumerateFileSystemEntries(To));
        Assert.Equal(["one", "two"], Directory.EnumerateFileSystemEntries(temp).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Text_from_outside_asks_only_whether_a_path_is_inside_and_there()
    {
        Put(To, "sounds/hit.wav", "one");
        Assert.Equal(BlockFileState.There, PastedFiles.StateOf(To, "sounds/hit.wav", set: false));
        Assert.Equal(BlockFileState.Missing, PastedFiles.StateOf(To, "sounds/none.wav", set: false));
        foreach (string path in new[] { "../one/x.wav", "C:/x.wav", "//host/x.wav", ".ample/x.wav", "sounds/../.AMPLE/x.wav" })
        {
            Assert.Equal(BlockFileState.Refused, PastedFiles.StateOf(To, path, set: false));
        }
    }

    private const string Twice = "component demo.fx.twice version 1.0.0 {\n  id \"com.demo.twice\"\n  input source: Notes\n  output notes: Notes\n  process {\n    emit source\n  }\n}\n";

    // the song of the other project with a component of fx.amplec, which imports base.amplec, which imports more.amplec
    private BlockPasteSource Chain()
    {
        Put(From, "fx.amplec", "import \"parts/base.amplec\"\n" + Twice);
        Put(From, "parts/base.amplec", "import \"parts/more.amplec\"\n" + Twice.Replace("twice", "base", StringComparison.Ordinal));
        Put(From, "parts/more.amplec", Twice.Replace("twice", "more", StringComparison.Ordinal));
        string song = Head + "import \"fx.amplec\"\n\ndemo.fx.twice t {\n}\n";
        ParseOptions options = Ample.Engine.Modules.ModuleService.EditorOptions(song, Spec, p => File.ReadAllText(Path.Combine(From, p)));
        AmpleDocument doc = Parser.Parse(song, Spec, options);
        Assert.NotEmpty(doc.ImportedComponents);
        return new(doc, ["t"]);
    }

    [Fact]
    public void Component_files_and_what_they_import_come_along()
    {
        BlockFilePlan plan = BlockFileScan.Of(Chain(), Spec, From, To, null, CancellationToken.None).For(["t"]);
        Assert.Null(plan.Error);
        Assert.Equal(["fx.amplec", "parts/base.amplec", "parts/more.amplec"], plan.Copies.Select(c => c.Destination).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("fx.amplec")]
    [InlineData("parts/more.amplec")]
    public void The_bytes_of_component_files_count_in_the_same_total_also_nested(string big)
    {
        BlockPasteSource source = Chain();
        File.AppendAllText(Path.Combine(From, big), "#" + new string('x', 4_000) + "\n");
        IOException refused = Assert.Throws<IOException>(() => BlockFileScan.Of(source, Spec, From, To, null, CancellationToken.None, mostBytes: 2_000));
        Assert.Contains("MB of files", refused.Message, StringComparison.Ordinal);
    }

    // the engine reads an import from the project folder, not from the folder of the file that imports it: the copy takes the same file
    [Fact]
    public void A_nested_import_is_read_from_the_project_folder_as_the_engine_reads_it()
    {
        BlockPasteSource source = Chain();
        Put(From, "parts/base.amplec", "import \"more.amplec\"\n" + Twice.Replace("twice", "base", StringComparison.Ordinal));
        Put(From, "more.amplec", Twice.Replace("twice", "more", StringComparison.Ordinal));
        BlockFilePlan plan = BlockFileScan.Of(source, Spec, From, To, null, CancellationToken.None).For(["t"]);
        Assert.Contains("more.amplec", plan.Copies.Select(c => c.Destination));
        Assert.DoesNotContain("parts/more.amplec", plan.Copies.Select(c => c.Destination));

        List<string> read = [];
        string song = source.Document.Text;
        Parser.Parse(song, Spec, Ample.Engine.Modules.ModuleService.EditorOptions(song, Spec, p =>
        {
            read.Add(p);
            return File.ReadAllText(Path.Combine(From, p));
        }));
        Assert.Contains("more.amplec", read);
    }
}
