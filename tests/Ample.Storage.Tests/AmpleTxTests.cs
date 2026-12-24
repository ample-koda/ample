using System.Text;
using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Storage.Package;

namespace Ample.Core.Tests;

public sealed class AmpleTxTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-tx-" + Guid.NewGuid().ToString("N"));

    public AmpleTxTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, true);

    private string Write(IReadOnlyList<TxSource> sources, string kind = "full")
    {
        string path = Path.Combine(folder, "package.ampletx");
        TxWriter.Write(path, kind, new JsonObject { ["project"] = "test" }, sources);
        return path;
    }

    /// <summary>A package whose second entry says its body is "minus N bytes": the reader jumped back to the "#end" of the first one and read the second head again, for ever.</summary>
    private static string LoopingPackage(string bodyBytes)
    {
        string Head(string size) => "#entry {\"path\":\"b\",\"role\":\"source\",\"encoding\":\"binary\",\"sha256\":\"x\",\"size\":0,\"bodyBytes\":" + size + "}\n";
        int back = 0;
        for (int i = 0; i < 10 && bodyBytes.Length == 0; i++)
        {
            int next = Head("-" + back.ToString(System.Globalization.CultureInfo.InvariantCulture)).Length + "#end\n".Length;
            if (next == back) break;
            back = next;
        }

        string size = bodyBytes.Length > 0 ? bodyBytes : "-" + back.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string first = "#entry {\"path\":\"a\",\"role\":\"source\",\"encoding\":\"binary\",\"sha256\":\"x\",\"size\":0,\"bodyBytes\":0}\n";
        return "#AMPLETX 1\n#kind full\n#manifest {}\n" + first + "#end\n" + Head(size) + "#end\n#endpackage\n";
    }

    [Theory]
    [InlineData("")]            // jumps back to the "#end" of the first entry: an endless loop before the fix
    [InlineData("-1")]          // any jump back
    [InlineData("9999999999")]  // far past the end of the file
    public async Task An_entry_that_says_its_body_is_before_the_start_or_past_the_end_is_refused_at_once(string bodyBytes)
    {
        string path = Path.Combine(folder, "loop.ampletx");
        File.WriteAllText(path, LoopingPackage(bodyBytes));
        Task<AmpleException> open = Task.Run(() => Assert.Throws<AmpleException>(() => TxPackage.Open(path)));
        Task finished = await Task.WhenAny(open, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.True(finished == open, "the package reader does not end");
        Assert.Equal("AMP5421", (await open).DiagnosticCode);
    }

    [Fact]
    public void Text_and_binary_files_come_back_exactly_and_the_head_says_what_it_is()
    {
        byte[] binary = [.. Enumerable.Range(0, 5000).Select(i => (byte)(i * 7 % 251))];
        string path = Write([
            new TxSource("song.amplet", AmpleTx.Roles.Song, "text/plain", "song.amplet", "song.amplet", Text: "composition \"x\" { ample 1  tempo 90 }\n# a line\n"),
            new TxSource("notes.txt", AmpleTx.Roles.Source, "text/plain", "notes.txt", "notes.txt", Text: "no final newline"),
            new TxSource("crlf.txt", AmpleTx.Roles.Source, "text/plain", "crlf.txt", "crlf.txt", Text: "one\r\ntwo\r\n"),
            new TxSource("sound.wav", AmpleTx.Roles.Source, "audio/wav", "sound.wav", "samples/sound.wav", Bytes: binary),
        ]);
        string[] head = File.ReadLines(path).Take(3).ToArray();
        Assert.Equal("#AMPLETX 1", head[0]);
        Assert.Equal("#kind full", head[1]);
        Assert.StartsWith("#manifest ", head[2], StringComparison.Ordinal);
        TxPackage package = TxPackage.Open(path);
        Assert.Equal("full", package.Kind);
        Assert.Equal(4, package.Entries.Count);
        Assert.Equal("composition \"x\" { ample 1  tempo 90 }\n# a line\n", package.ReadText(package.Find("song.amplet")!));
        Assert.Equal("no final newline", package.ReadText(package.Find("notes.txt")!));
        Assert.Equal("one\r\ntwo\r\n", package.ReadText(package.Find("crlf.txt")!));   // a text with carriage returns is kept byte for byte (as Base64)
        Assert.Equal("base64", package.Find("crlf.txt")!.Encoding);
        Assert.Equal(binary, package.ReadBytes(package.Find("sound.wav")!));
        Assert.Equal("samples/sound.wav", package.Find("sound.wav")!.OriginalPath);
    }

    [Fact]
    public void A_damaged_file_is_noticed_by_its_hash()
    {
        string path = Write([new TxSource("a.bin", AmpleTx.Roles.Source, "application/octet-stream", "a.bin", "a.bin", Bytes: [.. Enumerable.Range(0, 3000).Select(i => (byte)i)])]);
        string text = File.ReadAllText(path);
        int at = text.IndexOf("\nAAEC", StringComparison.Ordinal) + 5;
        File.WriteAllText(path, text[..at] + (text[at] == 'A' ? 'B' : 'A') + text[(at + 1)..]);
        TxPackage package = TxPackage.Open(path);
        AmpleException ex = Assert.Throws<AmpleException>(() => package.ReadBytes(package.Find("a.bin")!));
        Assert.Equal("AMP5423", ex.DiagnosticCode);
    }

    [Fact]
    public void The_same_content_gives_the_same_package_and_two_files_cannot_share_a_path()
    {
        TxSource[] sources = [new TxSource("b.txt", AmpleTx.Roles.Source, "text/plain", "b", "b", Text: "x\n"), new TxSource("a.txt", AmpleTx.Roles.Source, "text/plain", "a", "a", Text: "y\n")];
        string first = Path.Combine(folder, "1.ampletx"), second = Path.Combine(folder, "2.ampletx");
        string shaA = TxWriter.Write(first, "full", new JsonObject(), sources);
        string shaB = TxWriter.Write(second, "full", new JsonObject(), [.. sources.AsEnumerable().Reverse()]);
        Assert.Equal(shaA, shaB);
        Assert.Throws<AmpleException>(() => TxWriter.Write(Path.Combine(folder, "3.ampletx"), "full", new JsonObject(), [sources[0], sources[0]]));
    }

    [Fact]
    public void A_package_in_a_zip_opens_like_the_plain_one_and_a_newer_format_is_refused()
    {
        string path = Write([new TxSource("song.amplet", AmpleTx.Roles.Song, "text/plain", "song.amplet", "song.amplet", Text: "hello\n")]);
        string zip = TxPackage.Compress(path);
        string plain = TxPackage.Unwrap(zip, Path.Combine(folder, "unzipped"));
        Assert.Equal(TxPackage.Open(path).FileSha256(), TxPackage.Open(plain).FileSha256());
        string newer = Path.Combine(folder, "newer.ampletx");
        File.WriteAllText(newer, File.ReadAllText(path).Replace("#AMPLETX 1", "#AMPLETX 99", StringComparison.Ordinal));
        Assert.Equal("AMP5422", Assert.Throws<AmpleException>(() => TxPackage.Open(newer)).DiagnosticCode);
        File.WriteAllText(Path.Combine(folder, "text.ampletx"), "just text\n");
        Assert.Equal("AMP5421", Assert.Throws<AmpleException>(() => TxPackage.Open(Path.Combine(folder, "text.ampletx"))).DiagnosticCode);
        _ = Encoding.UTF8;
    }

    [Theory]
    [InlineData("../../escaped.ampletx")]
    [InlineData("C:/Windows/Temp/x.ampletx")]
    [InlineData("deep/inside/song.ampletx")]
    public void A_zip_unwraps_to_a_fixed_name_in_its_folder_whatever_the_entry_is_called(string entryName)
    {
        // Fable review, finding 2: the name of the entry was joined onto the folder
        string path = Write([new TxSource("song.amplet", AmpleTx.Roles.Song, "text/plain", "song.amplet", "song.amplet", Text: "hello\n")]);
        string zip = Path.Combine(folder, "named.ampletx.zip");
        using (System.IO.Compression.ZipArchive archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
        {
            using Stream entry = archive.CreateEntry(entryName).Open();
            using FileStream file = File.OpenRead(path);
            file.CopyTo(entry);
        }

        string target = Path.Combine(folder, "unwrap");
        string plain = TxPackage.Unwrap(zip, target);
        Assert.Equal(Path.Combine(target, "inner.ampletx"), plain);
        Assert.Equal(TxPackage.Open(path).FileSha256(), TxPackage.Open(plain).FileSha256());
    }

    [Fact]
    public void An_entry_cap_is_counted_while_the_index_is_read()
    {
        TxSource[] three = [.. Enumerable.Range(0, 3).Select(i => new TxSource($"f{i}.txt", AmpleTx.Roles.Source, "text/plain", $"f{i}", $"f{i}", Text: "x\n"))];
        string path = Write(three);
        Assert.Equal(3, TxPackage.Open(path, 3).Entries.Count);
        Assert.Equal("AMP5421", Assert.Throws<AmpleException>(() => TxPackage.Open(path, 2)).DiagnosticCode);
    }

    [Fact]
    public void A_file_that_is_not_a_package_never_echoes_its_content_in_the_error()
    {
        string path = Write([new TxSource("song.amplet", AmpleTx.Roles.Song, "text/plain", "song.amplet", "song.amplet", Text: "hello\n")]);
        string broken = Path.Combine(folder, "broken.ampletx");
        int head = File.ReadAllText(path).IndexOf("#entry ", StringComparison.Ordinal);
        Assert.True(head > 0);
        File.WriteAllText(broken, File.ReadAllText(path).Insert(head, "SECRET-TOKEN-12345\n"));
        AmpleException error = Assert.Throws<AmpleException>(() => TxPackage.Open(broken));
        Assert.Equal("AMP5421", error.DiagnosticCode);
        Assert.DoesNotContain("SECRET", error.Message, StringComparison.Ordinal);
    }
}
