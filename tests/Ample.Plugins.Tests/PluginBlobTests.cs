using System.Diagnostics;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>The state of a plugin in the song (a blob block) and in the project (an .amplebin file).</summary>
public sealed class PluginBlobTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-blob-" + Guid.NewGuid().ToString("N"));

    public PluginBlobTests() => Directory.CreateDirectory(root);

    public void Dispose() => Directory.Delete(root, true);

    private static byte[] Bytes(int length, int seed = 1)
    {
        byte[] bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    private static string Song(byte[] state) => PluginBlobs.Put("plugin-instrument cat {\n  plugin \"a.b\"\n  state \"" + PluginBlobs.IdOf(state) + "\"\n}\n", state);

    private static AmpleDocument Parse(string song) => Parser.Parse(song, Paths.Spec);

    [Fact]
    public void A_blob_in_the_song_is_read_and_put_on_the_block_that_names_it()
    {
        byte[] state = Bytes(5000);
        AmpleDocument doc = Parse(Song(state));
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code == "AMP5009");
        BlockNode block = doc.Blocks.Single();
        Assert.NotNull(block.Blob);
        Assert.Equal(state, PluginBlobs.Decode(block.Blob!));
        Assert.Equal(state, PluginState.Read(root, block));
    }

    [Fact]
    public void A_blob_is_written_in_lines_of_a_hundred_characters_with_the_safe_alphabet()
    {
        string song = Song(Bytes(5000));
        string[] body = song.Split('\n').SkipWhile(l => !l.StartsWith("blob ", StringComparison.Ordinal)).Skip(1).TakeWhile(l => l != "}").ToArray();
        Assert.NotEmpty(body);
        Assert.All(body, l => Assert.True(l.Trim().Length <= PluginBlobs.LineChars && PluginBlobs.IsBody(l.Trim())));
    }

    [Theory]
    [InlineData("AAAA+BBB", "base64url")]
    [InlineData("AAAA BBB", "base64url")]
    public void A_character_outside_the_alphabet_is_an_error(string line, string said)
    {
        string song = "blob \"sha256:" + new string('a', 64) + "\" {\n  " + line + "\n}\n";
        Diagnostic found = Assert.Single(Parse(song).Diagnostics, d => d.Code == "AMP5009");
        Assert.Contains(said, found.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("blob \"sha256:" + "aa" + "\" {\n  AAAA\n}\n", "id of a blob")]
    [InlineData("blob \"sha256:0000000000000000000000000000000000000000000000000000000000000000\" {\n  AAAA\n", "not closed")]
    public void A_blob_with_a_bad_id_or_no_end_is_an_error(string song, string said)
    {
        Diagnostic found = Assert.Single(Parse(song).Diagnostics, d => d.Code == "AMP5009");
        Assert.Contains(said, found.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_same_blob_twice_and_a_blob_past_the_cap_are_errors()
    {
        byte[] state = Bytes(300);
        string block = PluginBlobs.Block(state);
        Assert.Contains(Parse(block + "\n" + block).Diagnostics, d => d.Code == "AMP5009" && d.Message.Contains("twice", StringComparison.Ordinal));
        byte[] big = new byte[PluginBlobs.MaxBytes + 4];
        Assert.Contains(Parse(PluginBlobs.Block(big)).Diagnostics, d => d.Code == "AMP5009" && d.Message.Contains("bigger than", StringComparison.Ordinal));
    }

    [Fact]
    public void A_blob_of_the_largest_size_is_read_quickly()
    {
        byte[] state = Bytes(PluginBlobs.MaxBytes);
        string song = Song(state);
        Stopwatch clock = Stopwatch.StartNew();
        AmpleDocument doc = Parse(song);
        clock.Stop();
        Assert.Equal(state, PluginState.Read(root, doc.Blocks.Single()));
        // test-pattern-ok: generous liveness bound, a 4 MiB parse is far under it
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), "the parse took " + clock.Elapsed);
    }

    [Fact]
    public void A_state_that_does_not_match_its_id_is_refused_when_it_is_read()
    {
        byte[] state = Bytes(100);
        string song = Song(state).Replace(PluginBlobs.IdOf(state), "sha256:" + new string('b', 64), StringComparison.Ordinal);
        AmpleDocument doc = Parse(song);
        Assert.Equal("AMP5351", Assert.Throws<AmpleException>(() => PluginState.Read(root, doc.Blocks.Single())).DiagnosticCode);
    }

    [Fact]
    public void Putting_a_new_state_takes_out_the_blob_nobody_names_any_more()
    {
        byte[] first = Bytes(200, 1), second = Bytes(200, 2);
        string song = Song(first);
        string next = PluginBlobs.Put(song.Replace("state \"" + PluginBlobs.IdOf(first), "state \"" + PluginBlobs.IdOf(second), StringComparison.Ordinal), second);
        AmpleDocument doc = Parse(next);
        Assert.Single(doc.Blobs);
        Assert.True(doc.Blobs.ContainsKey(PluginBlobs.IdOf(second)[7..]));
        Assert.Equal(second, PluginState.Read(root, doc.Blocks.Single()));
    }

    [Fact]
    public void A_blob_a_block_still_names_stays_and_Remove_takes_it_out_on_request()
    {
        byte[] state = Bytes(200);
        string song = Song(state);
        Assert.Equal(song, PluginBlobs.Prune(song));
        string moved = PluginBlobs.Remove(song, PluginBlobs.IdOf(state)[7..]);
        Assert.DoesNotContain("blob ", moved, StringComparison.Ordinal);
        Assert.Contains("state \"" + PluginBlobs.IdOf(state) + "\"", moved, StringComparison.Ordinal);
    }

    [Fact]
    public void The_bytes_can_move_between_the_song_and_a_file_without_the_song_naming_anything_else()
    {
        byte[] state = Bytes(3000);
        string embedded = Song(state);
        string id = PluginState.WriteFile(root, state, "a.b");
        string external = PluginBlobs.Remove(embedded, id[7..]);
        BlockNode block = Parse(external).Blocks.Single();
        Assert.Null(block.Blob);
        Assert.Equal(state, PluginState.Read(root, block));
        Assert.Equal(embedded, PluginBlobs.Put(external, state));
    }

    [Fact]
    public void A_file_of_the_old_plugin_state_folder_is_ignored()
    {
        byte[] state = Bytes(50);
        Directory.CreateDirectory(Path.Combine(root, "plugin-state"));
        File.WriteAllBytes(Path.Combine(root, "plugin-state", PluginBlobs.IdOf(state)[7..] + ".bin"), state);
        string song = "plugin-instrument cat {\n  plugin \"a.b\"\n  state \"" + PluginBlobs.IdOf(state) + "\"\n}\n";
        Assert.Equal("AMP5351", Assert.Throws<AmpleException>(() => PluginState.Read(root, Parse(song).Blocks.Single())).DiagnosticCode);
    }

    [Fact]
    public void A_file_of_another_kind_or_with_other_bytes_is_not_used_as_a_plugin_state()
    {
        byte[] state = Bytes(60);
        string hex = PluginBlobs.IdOf(state)[7..];
        Directory.CreateDirectory(Path.Combine(root, "bin"));
        string path = Path.Combine(root, AmpleBin.PathOf(hex));
        string song = "plugin-instrument cat {\n  plugin \"a.b\"\n  state \"sha256:" + hex + "\"\n}\n";
        File.WriteAllBytes(path, AmpleBin.Write("preset", state));
        Assert.Equal("AMP5351", Assert.Throws<AmpleException>(() => PluginState.Read(root, Parse(song).Blocks.Single())).DiagnosticCode);
        byte[] bad = AmpleBin.Write(AmpleBin.PluginState, state);
        bad[^1] ^= 1;
        File.WriteAllBytes(path, bad);
        Assert.Equal("AMP5351", Assert.Throws<AmpleException>(() => PluginState.Read(root, Parse(song).Blocks.Single())).DiagnosticCode);
    }

    [Fact]
    public void An_amplebin_file_has_a_header_that_says_what_it_holds()
    {
        byte[] state = Bytes(77);
        byte[] file = AmpleBin.Write(AmpleBin.PluginState, state, new Dictionary<string, string> { ["plugin"] = "a.b" });
        Assert.StartsWith("AMPLEBIN 1\nkind plugin-state\nid sha256:", System.Text.Encoding.UTF8.GetString(file), StringComparison.Ordinal);
        Assert.True(AmpleBin.TryRead(file, out AmpleBinFile? read, out string? problem), problem);
        Assert.Equal(AmpleBin.PluginState, read!.Kind);
        Assert.Equal(state, read.Bytes);
        Assert.Equal("a.b", read.Fields["plugin"]);
    }

    [Theory]
    [InlineData("magic")]
    [InlineData("short")]
    [InlineData("long")]
    [InlineData("noheader")]
    [InlineData("hash")]
    public void An_amplebin_file_that_is_not_whole_is_refused(string damage)
    {
        byte[] file = AmpleBin.Write(AmpleBin.PluginState, Bytes(40));
        byte[] bad = damage switch
        {
            "magic" => [.. "XMPLEBIN 1"u8, .. file[10..]],
            "short" => file[..^1],
            "long" => [.. file, 0],
            "noheader" => [.. "AMPLEBIN 1\nkind plugin-state"u8],
            _ => [.. file[..^1], (byte)(file[^1] ^ 1)],
        };
        Assert.False(AmpleBin.TryRead(bad, out _, out string? problem));
        Assert.NotNull(problem);
    }
}
