using System.IO;
namespace Ample.Serendipity.Tests;

/// <summary>I1: a sequence kept in the song, and the lanes of a sequencer block (the same cases as the web tests).</summary>
public sealed class EmbeddedSequenceTests
{
    private const string Seq = "sequencer 1\nchannel kick drum sample=samples/kick.wav\n\npattern v bars=1\n  kick x...\n";

    private const string WithFile =
        "composition \"x\" { ample 1  tempo 100  master-seed 1 }\nsequencer sq at 1 for 4 {\n  file sequences/a.ampleseq\n  lanes lane1=kick\n}\nlayout sq 10 20\n";

    [Fact]
    public void A_sequence_is_moved_into_the_song_and_read_back_as_the_text_of_the_file()
    {
        string embedded = EmbeddedSequence.Embed(WithFile, 1, Seq);
        Assert.Contains("  sequence {\n    sequencer 1\n    channel kick drum", embedded, StringComparison.Ordinal);
        Assert.DoesNotContain("file sequences", embedded, StringComparison.Ordinal);
        Assert.Contains("  lanes lane1=kick\n}\nlayout sq 10 20", embedded, StringComparison.Ordinal);   // what else the block and the song have stays
        Assert.Equal(Seq.TrimEnd(), EmbeddedSequence.Read(embedded, 1));
    }

    [Fact]
    public void The_sequence_in_the_song_can_be_changed_and_extracted_to_a_file_name()
    {
        string embedded = EmbeddedSequence.Embed(WithFile, 1, Seq);
        string changed = EmbeddedSequence.With(embedded, 1, Seq + "channel hat drum sample=samples/hat.wav\n");
        Assert.Contains("    channel hat drum", changed, StringComparison.Ordinal);
        Assert.Equal(2, changed.Split("sequence {").Length);   // replaced, not added a second time
        string extracted = EmbeddedSequence.Extract(changed, 1, "sequences/my beat.ampleseq");
        Assert.Contains("  file \"sequences/my beat.ampleseq\"\n  lanes lane1=kick", extracted, StringComparison.Ordinal);
        Assert.Null(EmbeddedSequence.Read(extracted, 1));
        Assert.Equal(WithFile, EmbeddedSequence.Extract(WithFile, 1, "x"));   // nothing to extract
    }

    [Fact]
    public void A_block_without_a_file_or_a_sequence_gets_the_sequence_at_its_end_and_the_next_block_is_left_alone()
    {
        const string text = "sequencer a {\n  lanes lane1=kick\n}\nsequencer b {\n  file x.ampleseq\n}\n";
        string added = EmbeddedSequence.With(text, 0, Seq);
        Assert.Contains("  lanes lane1=kick\n  sequence {\n    sequencer 1", added, StringComparison.Ordinal);
        Assert.Contains("}\nsequencer b {\n  file x.ampleseq\n}", added, StringComparison.Ordinal);
        Assert.Null(EmbeddedSequence.Read(added, 3));
        EmbeddedSequence.Part part = EmbeddedSequence.Find(added, 0);
        Assert.True(part.Open > 0 && part.Close > part.Open && part.BlockEnd > part.Close);
    }

    [Fact]
    public void Lanes_are_read_toggled_and_written_the_way_the_web_does()
    {
        string[] channels = ["kick", "snare", "hat"];
        Assert.Equal(["kick", "snare"], SequenceLanes.Parse("lane1=kick+snare lane2=hat", channels)[1]);
        Assert.Equal(channels, SequenceLanes.Parse("\"lane1=all\"", channels)[1]);   // all expands for reading
        Assert.Equal(["all"], SequenceLanes.ParseRaw("lane1=all")[1]);               // and stays the word for other edits
        Assert.Empty(SequenceLanes.Parse("lane9=kick lane0=kick lanes=kick", channels));   // outside 1 to 8 is not a lane

        Dictionary<int, List<string>> toggled = SequenceLanes.Toggle("lane1=kick lane2=all", channels, 1, "hat");
        Assert.Equal("lane1=kick+hat lane2=all", SequenceLanes.Format(toggled));
        Assert.Equal("lane2=all", SequenceLanes.Format(SequenceLanes.Toggle("lane1=kick lane2=all", channels, 1, "kick")));   // an empty lane is not written
        Assert.Equal("lane1=snare+hat lane2=hat", SequenceLanes.Format(SequenceLanes.Renamed(SequenceLanes.ParseRaw("lane1=kick+hat lane2=hat"), "kick", "snare")));
        Assert.Equal("lane1=hat", SequenceLanes.Format(SequenceLanes.Without(SequenceLanes.ParseRaw("lane1=kick+hat lane2=kick"), "kick")));
        Assert.Equal(string.Empty, SequenceLanes.Format(new Dictionary<int, List<string>>()));
    }

    public static IEnumerable<object[]> Shared()
    {
        using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(FindRoot(), "spec-tests", "embedded-seq", "cases.json")));
        foreach (System.Text.Json.JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray()) yield return [c.GetProperty("id").GetString()!];
    }

    private static string FindRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "spec-tests", "embedded-seq", "cases.json"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("spec-tests not found");
    }

    // the cases of spec-tests/embedded-seq/cases.json were made by the web module: the same text must come out here (a parity test against the web output)
    [Theory]
    [MemberData(nameof(Shared))]
    public void The_text_edits_give_what_the_web_module_gives(string id)
    {
        using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(FindRoot(), "spec-tests", "embedded-seq", "cases.json")));
        System.Text.Json.JsonElement c = doc.RootElement.GetProperty("cases").EnumerateArray().First(x => x.GetProperty("id").GetString() == id);
        string song = c.GetProperty("song").GetString()!, sequence = c.GetProperty("sequence").GetString()!, path = c.GetProperty("path").GetString()!;
        int line = c.GetProperty("line").GetInt32();
        string embedded = EmbeddedSequence.Embed(song, line, sequence);
        Assert.Equal(c.GetProperty("embedded").GetString(), embedded);
        Assert.Equal(c.GetProperty("readBack").GetString(), EmbeddedSequence.Read(embedded, line));
        Assert.Equal(c.GetProperty("extracted").GetString(), EmbeddedSequence.Extract(embedded, line, path));
        Assert.Equal(c.GetProperty("replaced").GetString(), EmbeddedSequence.With(embedded, line, Seq + "channel hat drum sample=samples/hat.wav\n"));
    }

    [Theory]
    [MemberData(nameof(Shared))]
    public void Extract_then_embed_gives_the_same_song_text_byte_for_byte(string id)
    {
        using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(FindRoot(), "spec-tests", "embedded-seq", "cases.json")));
        System.Text.Json.JsonElement c = doc.RootElement.GetProperty("cases").EnumerateArray().First(x => x.GetProperty("id").GetString() == id);
        int line = c.GetProperty("line").GetInt32();
        string embedded = c.GetProperty("embedded").GetString()!;
        string fileText = EmbeddedSequence.Read(embedded, line)! + "\n";   // what the extract writes to the file
        string extracted = EmbeddedSequence.Extract(embedded, line, c.GetProperty("path").GetString()!);
        Assert.Equal(embedded, EmbeddedSequence.Embed(extracted, line, fileText));
    }

    [Fact]
    public void A_free_name_is_never_a_file_that_exists()
    {
        HashSet<string> taken = ["sequences/a.ampleseq", "sequences/a-2.ampleseq"];
        Assert.Equal("sequences/a-3.ampleseq", EmbeddedSequence.FreeName("sequences/a.ampleseq", taken.Contains));
        Assert.Equal("sequences/b.ampleseq", EmbeddedSequence.FreeName("sequences/b.ampleseq", taken.Contains));
        Assert.Equal("sequences/x-2", EmbeddedSequence.FreeName("sequences/x", p => p == "sequences/x"));
        Assert.Null(EmbeddedSequence.FreeName("a.seq", _ => true));
        Assert.Equal("sequences/my-block.ampleseq", EmbeddedSequence.DefaultPath("my-block"));
    }

    [Theory]
    [InlineData("sequences/a.ampleseq", true)]
    [InlineData("a.SEQ", true)]
    [InlineData("a.txt", false)]
    [InlineData("", false)]
    [InlineData("C:/x.ampleseq", false)]
    [InlineData("/x.ampleseq", false)]
    public void Only_a_relative_sequence_file_name_is_accepted(string path, bool expected) => Assert.Equal(expected, EmbeddedSequence.IsSequencePath(path));

    [Fact]
    public void A_new_file_is_written_never_over_another_and_the_second_one_gets_a_free_name()
    {
        string root = Directory.CreateTempSubdirectory("ample-extract-").FullName;
        try
        {
            Assert.Equal("sequences/a.ampleseq", EmbeddedSequence.WriteNewFile(root, "sequences/a.ampleseq", Seq, out string? error));
            Assert.Null(error);
            Assert.Equal(Seq.TrimEnd() + "\n", File.ReadAllText(Path.Combine(root, "sequences", "a.ampleseq")));
            File.WriteAllText(Path.Combine(root, "sequences", "a.ampleseq"), "keep me");
            Assert.Equal("sequences/a-2.ampleseq", EmbeddedSequence.WriteNewFile(root, "sequences/a.ampleseq", Seq, out _));
            Assert.Equal("keep me", File.ReadAllText(Path.Combine(root, "sequences", "a.ampleseq")));
            Assert.Empty(Directory.GetFiles(Path.Combine(root, "sequences"), "*.tmp"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData("../x.ampleseq")]
    [InlineData("a/../../x.ampleseq")]
    [InlineData(".ample/x.ampleseq")]
    [InlineData("./.AMPLE/x.ampleseq")]
    [InlineData("x.txt")]
    public void A_path_that_leaves_the_project_or_is_private_or_not_a_sequence_writes_nothing(string wanted)
    {
        string parent = Directory.CreateTempSubdirectory("ample-extract-").FullName, root = Path.Combine(parent, "project");
        Directory.CreateDirectory(root);
        try
        {
            Assert.Null(EmbeddedSequence.WriteNewFile(root, wanted, Seq, out string? error));
            Assert.NotNull(error);
            Assert.Empty(Directory.GetFiles(parent, "*", SearchOption.AllDirectories));
        }
        finally
        {
            Directory.Delete(parent, true);
        }
    }

    [Fact]
    public void A_folder_that_is_a_link_out_of_the_project_is_refused()
    {
        string parent = Directory.CreateTempSubdirectory("ample-extract-").FullName, root = Path.Combine(parent, "project"), away = Path.Combine(parent, "away");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(away);
        try
        {
            if (!Ample.Audio.IO.Junction.TryCreate(Path.Combine(root, "sequences"), away)) return;   // no junction possible here: nothing to check
            Assert.Null(EmbeddedSequence.WriteNewFile(root, "sequences/a.ampleseq", Seq, out string? error));
            Assert.NotNull(error);
            Assert.Empty(Directory.GetFileSystemEntries(away));
            Directory.Delete(Path.Combine(root, "sequences"));
        }
        finally
        {
            Directory.Delete(parent, true);
        }
    }

}
