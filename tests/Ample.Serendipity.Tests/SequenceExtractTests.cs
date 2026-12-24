using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The file that a sequence kept in the song is moved out to: its name, and that it is written only inside the project and never over another file.</summary>
public sealed class SequenceExtractTests
{
    private const string Seq = "sequencer 1\nchannel kick drum sample=samples/kick.wav\n\npattern v bars=1\n  kick x...\n";

    [Fact]
    public void A_free_name_is_never_a_file_that_exists()
    {
        HashSet<string> taken = ["sequences/a.ampleseq", "sequences/a-2.ampleseq"];
        Assert.Equal("sequences/a-3.ampleseq", SequenceExtract.FreeName("sequences/a.ampleseq", taken.Contains));
        Assert.Equal("sequences/b.ampleseq", SequenceExtract.FreeName("sequences/b.ampleseq", taken.Contains));
        Assert.Equal("sequences/x-2", SequenceExtract.FreeName("sequences/x", p => p == "sequences/x"));
        Assert.Null(SequenceExtract.FreeName("a.seq", _ => true));
        Assert.Equal("sequences/my-block.ampleseq", SequenceExtract.DefaultPath("my-block"));
    }

    [Theory]
    [InlineData("sequences/a.ampleseq", true)]
    [InlineData("a.SEQ", true)]
    [InlineData("a.txt", false)]
    [InlineData("", false)]
    [InlineData("C:/x.ampleseq", false)]
    [InlineData("/x.ampleseq", false)]
    public void Only_a_relative_sequence_file_name_is_accepted(string path, bool expected) => Assert.Equal(expected, SequenceExtract.IsSequencePath(path));

    [Fact]
    public void A_new_file_is_written_never_over_another_and_the_second_one_gets_a_free_name()
    {
        string root = Directory.CreateTempSubdirectory("ample-extract-").FullName;
        try
        {
            Assert.Equal("sequences/a.ampleseq", SequenceExtract.WriteNewFile(root, "sequences/a.ampleseq", Seq, out string? error));
            Assert.Null(error);
            Assert.Equal(Seq.TrimEnd() + "\n", File.ReadAllText(Path.Combine(root, "sequences", "a.ampleseq")));
            File.WriteAllText(Path.Combine(root, "sequences", "a.ampleseq"), "keep me");
            Assert.Equal("sequences/a-2.ampleseq", SequenceExtract.WriteNewFile(root, "sequences/a.ampleseq", Seq, out _));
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
            Assert.Null(SequenceExtract.WriteNewFile(root, wanted, Seq, out string? error));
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
            TestLinks.Folder(Path.Combine(root, "sequences"), away);   // a junction on Windows, a symbolic link elsewhere (#2523)
            Assert.Null(SequenceExtract.WriteNewFile(root, "sequences/a.ampleseq", Seq, out string? error));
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
