using Ample.Audio.Engine;
using Ample.Core.Abstractions;

namespace Ample.Server.Tests;

/// <summary>The files of a paste that waits for its text: a file that cannot be written refuses the edit in words, and the paste keeps waiting.</summary>
public sealed class PendingPasteFilesTests : IDisposable
{
    private readonly string temp = Directory.CreateTempSubdirectory("ample-pending-paste-").FullName;

    public void Dispose() => Directory.Delete(temp, recursive: true);

    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch;

    private string Root => Path.Combine(temp, "project");

    private string Written(string name = "hit.wav") => Path.Combine(Root, "samples", name);

    // a paste that brings one sound along, named after the text so that each paste has its own file
    private string Hold(PendingPasteFiles pending, string text, string? document = "song:song.amplet", int? version = 3, DateTimeOffset? at = null, string name = "hit.wav")
    {
        Directory.CreateDirectory(Root);
        string source = Path.Combine(temp, name);
        byte[] sound = System.Text.Encoding.UTF8.GetBytes("sound of " + name);
        File.WriteAllBytes(source, sound);
        string sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(sound));
        return pending.Hold(new(document, version, text), [new BlockFileCopy(source, "samples/" + name, sound.Length, sha)], [], at ?? Start);
    }

    private void Take(PendingPasteFiles pending, string? paste, string text, string document = "song:song.amplet", int version = 3, DateTimeOffset? at = null) =>
        pending.Write(paste, new(document, version, text), Root, at ?? Start, CancellationToken.None);

    private string RefusedTake(PendingPasteFiles pending, string? paste, string text, string document = "song:song.amplet", int version = 3, DateTimeOffset? at = null)
    {
        AmpleException refused = Assert.Throws<AmpleException>(() => Take(pending, paste, text, document, version, at));
        Assert.Equal("AMP5286", refused.DiagnosticCode);
        Assert.StartsWith("Nothing was pasted: ", refused.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(Root, "samples")), "a refused edit wrote a file");
        return refused.Message;
    }

    [Fact]
    public void A_file_that_may_not_be_written_or_read_says_that_nothing_was_pasted_and_a_second_try_works()
    {
        string root = Root, source = Path.Combine(temp, "hit.wav");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(source);   // a folder where the file should be: the system says "access denied", also for an administrator
        byte[] sound = "sound"u8.ToArray();
        string sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(sound));
        PendingPasteFiles pending = new();
        string paste = pending.Hold(new("song:song.amplet", 3, "text"), [new BlockFileCopy(source, "samples/hit.wav", sound.Length, sha)], [], Start);

        RefusedTake(pending, paste, "text");

        Directory.Delete(source);
        File.WriteAllBytes(source, sound);
        Take(pending, paste, "text");
        Assert.Equal(sound, File.ReadAllBytes(Written()));
    }

    // eight pastes wait at most: the ninth pushes the first out. Before, the text of the first then came into the song without its files and nobody was told
    [Fact]
    public void A_paste_that_was_pushed_out_by_later_ones_is_refused_in_words()
    {
        PendingPasteFiles pending = new();
        string first = Hold(pending, "text 0", name: "hit0.wav");
        string last = first;
        for (int i = 1; i <= 8; i++) last = Hold(pending, $"text {i}", name: $"hit{i}.wav");

        Assert.Contains("no longer waits here", RefusedTake(pending, first, "text 0"), StringComparison.Ordinal);
        Take(pending, last, "text 8");
        Assert.True(File.Exists(Written("hit8.wav")));
    }

    [Fact]
    public void A_paste_that_waited_longer_than_ten_minutes_is_refused_in_words()
    {
        PendingPasteFiles pending = new();
        string paste = Hold(pending, "text");
        Assert.Contains("no longer waits here", RefusedTake(pending, paste, "text", at: Start.AddMinutes(11)), StringComparison.Ordinal);

        string again = Hold(pending, "text", at: Start.AddMinutes(11));
        Take(pending, again, "text", at: Start.AddMinutes(20));   // nine minutes: it still waits
        Assert.True(File.Exists(Written()));
    }

    [Theory]
    [InlineData("another version", "changed after the paste was worked out")]
    [InlineData("another document", "made for another document")]
    [InlineData("a module of that name", "made for another document")]
    [InlineData("another text", "not the text that the paste gave")]
    public void A_paste_is_taken_only_by_what_it_was_made_for_and_keeps_waiting_for_that(string what, string says)
    {
        PendingPasteFiles pending = new();
        string paste = Hold(pending, "text");
        string document = what switch { "another document" => "song:other.amplet", "a module of that name" => "module:song.amplet", _ => "song:song.amplet" };
        Assert.Contains(says, RefusedTake(pending, paste, what == "another text" ? "text and more" : "text", document, what == "another version" ? 4 : 3), StringComparison.Ordinal);

        Take(pending, paste, "text");
        Assert.True(File.Exists(Written()));
    }

    [Fact]
    public void The_text_of_a_waiting_paste_without_its_id_is_refused_and_any_other_text_is_an_edit_as_before()
    {
        PendingPasteFiles pending = new();
        string paste = Hold(pending, "te\nxt");
        Assert.Contains("without the id of that paste", RefusedTake(pending, null, "te\nxt"), StringComparison.Ordinal);
        Assert.Contains("without the id of that paste", RefusedTake(pending, null, "te\r\nxt"), StringComparison.Ordinal);   // the same text with the line ends of Windows

        Take(pending, null, "something typed");
        Assert.False(Directory.Exists(Path.Combine(Root, "samples")));

        Take(pending, paste, "te\nxt");
        Assert.True(File.Exists(Written()));
        Take(pending, null, "te\nxt");   // Undo and Redo bring the text back later: the paste is done, so it is an edit as any other
    }

    // two tabs paste the same blocks onto the same version: both get the same text, and each paste is its own. The second finds the document changed
    [Fact]
    public void Two_pastes_with_the_same_text_are_two_pastes()
    {
        PendingPasteFiles pending = new();
        string one = Hold(pending, "text"), two = Hold(pending, "text");
        Assert.NotEqual(one, two);
        Take(pending, one, "text");
        Assert.True(File.Exists(Written()));
        File.Delete(Written());
        Directory.Delete(Path.Combine(Root, "samples"));

        Assert.Contains("changed after the paste was worked out", RefusedTake(pending, two, "text", version: 4), StringComparison.Ordinal);
        Assert.Contains("no longer waits here", RefusedTake(pending, one, "text"), StringComparison.Ordinal);   // taken once: its id is spent
    }

    // a caller of the API that does not say what it pastes into: the id and the text still bind the paste
    [Fact]
    public void A_paste_that_named_no_document_is_bound_by_its_id_and_its_text()
    {
        PendingPasteFiles pending = new();
        string paste = Hold(pending, "text", document: null, version: null);
        Assert.Contains("not the text that the paste gave", RefusedTake(pending, paste, "other"), StringComparison.Ordinal);
        Take(pending, paste, "text", "module:any", 12);
        Assert.True(File.Exists(Written()));
    }

    // the text did not come into the document after the files were written (a module whose source no longer reads): no file stays behind without its text
    [Fact]
    public void A_paste_that_is_put_back_takes_its_files_away_and_waits_for_a_second_try()
    {
        PendingPasteFiles pending = new();
        string paste = Hold(pending, "text");
        PendingPasteFiles.TakenPaste? taken = pending.Write(paste, new("song:song.amplet", 3, "text"), Root, Start, CancellationToken.None);
        Assert.NotNull(taken);
        Assert.True(File.Exists(Written()));

        pending.PutBack(taken);
        Assert.False(File.Exists(Written()));
        Take(pending, paste, "text");
        Assert.True(File.Exists(Written()));
        pending.PutBack(null);   // an edit that was no paste
        Assert.True(File.Exists(Written()));
    }
}
