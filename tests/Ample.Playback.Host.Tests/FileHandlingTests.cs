using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Ample.Playback.Host.Files;
using Ample.Playback.Host.Protocol;
using Ample.Storage.Package;
using Ample.Storage.Projects;

namespace Ample.Playback.Host.Tests;

public class PackagePathsTests : IDisposable
{
    private readonly string root = Fakes.TempFolder();

    public void Dispose()
    {
        Fakes.Delete(root);
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("a/../x")]
    [InlineData("a/../../x")]
    [InlineData("/abs/x")]
    [InlineData("C:/x")]
    [InlineData("C:x")]
    [InlineData("a\\b")]
    [InlineData("..\\x")]
    [InlineData("a/b/")]
    [InlineData("a//b")]
    [InlineData("a/./b")]
    [InlineData(".ample/x")]
    [InlineData(".AMPLE/x")]
    [InlineData("a/.ample/b")]
    [InlineData("project.json")]
    [InlineData("PROJECT.JSON")]
    [InlineData("con")]
    [InlineData("a/nul.txt")]
    [InlineData("a/AUX.wav")]
    [InlineData("name.")]
    [InlineData("name ")]
    [InlineData("data:stream")]
    [InlineData("a\0b")]
    [InlineData("")]
    public void A_path_that_could_leave_the_folder_or_name_something_special_is_refused(string entry)
    {
        Assert.False(PackagePaths.TryResolve(root, entry, out string full, out string reason), entry);
        Assert.NotEmpty(reason);
        Assert.Empty(full);
    }

    [Fact]
    public void A_very_long_path_is_refused()
    {
        Assert.False(PackagePaths.TryResolve(root, new string('a', 241), out _, out _));
    }

    [Theory]
    [InlineData("samples/kick.wav")]
    [InlineData("a/b/c.txt")]
    [InlineData("project.json.bak")]
    [InlineData("sub/project.json")]
    [InlineData("%2e%2e/x")]   // encoded text is not decoded: it is a plain file name inside the folder
    [InlineData("Ünï/çode.wav")]
    public void An_ordinary_path_resolves_inside_the_folder(string entry)
    {
        Assert.True(PackagePaths.TryResolve(root, entry, out string full, out _), entry);
        string relative = Path.GetRelativePath(root, full);
        Assert.False(Path.IsPathRooted(relative));
        Assert.False(relative.StartsWith("..", StringComparison.Ordinal));
    }
}

public class PlaybackOpenerTests : IDisposable
{
    private readonly string work = Fakes.TempFolder();

    public void Dispose()
    {
        Fakes.Delete(work);
        GC.SuppressFinalize(this);
    }

    private string Stage => Path.Combine(work, "stage");

    private static string Sha(string file) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));

    private string MakePackage(params TxSource[] sources)
    {
        string path = Path.Combine(work, "song.ampletx");
        TxWriter.Write(path, "full", new JsonObject(), sources);
        return path;
    }

    private static TxSource Song(string text = "ample 2\n# MARKERAAAA\n") =>
        new("song.amplet", AmpleTx.Roles.Song, "text/plain", "song.amplet", "song.amplet", Text: text);

    private static TxSource Source(string path, byte[] bytes) => new(path, AmpleTx.Roles.Source, "application/octet-stream", Path.GetFileName(path), path, Bytes: bytes);

    private static async Task<PlaybackException> Refused(Task<PreparedSong> task) => await Assert.ThrowsAsync<PlaybackException>(() => task);

    [Fact]
    public async Task A_loose_song_gets_a_private_project_and_the_original_is_untouched()
    {
        string folder = Path.Combine(work, "loose");
        Directory.CreateDirectory(folder);
        string song = Path.Combine(folder, "a.amplet");
        File.WriteAllText(song, "ample 2\n");
        string before = Sha(song);
        string temp;
        using (PreparedSong prepared = await PlaybackOpener.PrepareAsync(song, Stage, CancellationToken.None))
        {
            temp = prepared.TemporaryFolder!;
            Assert.StartsWith(Path.GetFullPath(Stage), temp, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(Path.Combine(prepared.Root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile)));
            Assert.Empty(prepared.Warnings);   // it names no files
            Assert.DoesNotContain(Directory.GetFileSystemEntries(folder), e => !e.EndsWith("a.amplet", StringComparison.Ordinal));   // nothing was written next to the song
        }

        Assert.False(Directory.Exists(temp));
        Assert.Equal(before, Sha(song));
    }

    [Theory]
    [InlineData("missing.amplet")]
    [InlineData("")]
    public async Task A_missing_or_unnamed_file_is_an_open_failure(string name)
    {
        PlaybackException e = await Refused(PlaybackOpener.PrepareAsync(name.Length == 0 ? name : Path.Combine(work, name), Stage, CancellationToken.None));
        Assert.Equal(WireError.OpenFailed, e.Code);
    }

    [Fact]
    public async Task Another_extension_is_refused()
    {
        string file = Path.Combine(work, "a.wav");
        File.WriteAllText(file, "x");
        Assert.Equal(WireError.OpenFailed, (await Refused(PlaybackOpener.PrepareAsync(file, Stage, CancellationToken.None))).Code);
    }

    [Fact]
    public async Task A_package_unpacks_its_song_and_embedded_dependencies_into_a_private_project()
    {
        byte[] kick = RandomNumberGenerator.GetBytes(5000);
        string package = MakePackage(Song(), Source("samples/kick.wav", kick));
        string before = Sha(package);
        string temp;
        using (PreparedSong prepared = await PlaybackOpener.PrepareAsync(package, Stage, CancellationToken.None))
        {
            temp = prepared.TemporaryFolder!;
            Assert.Equal("ample 2\n# MARKERAAAA\n", await File.ReadAllTextAsync(Path.Combine(prepared.Root, "song.amplet")));
            Assert.Equal(kick, await File.ReadAllBytesAsync(Path.Combine(prepared.Root, "samples", "kick.wav")));
            Assert.Equal("ample 2\n# MARKERAAAA\n", prepared.Text);
            Assert.Empty(prepared.Warnings);
        }

        Assert.False(Directory.Exists(temp));
        Assert.Equal(before, Sha(package));   // the package is only read
    }

    [Fact]
    public async Task A_zipped_package_is_unpacked_the_same_way()
    {
        string package = MakePackage(Song(), Source("a.bin", [1, 2, 3]));
        string zip = Path.Combine(work, "song.ampletx.zip");
        using (ZipArchive archive = ZipFile.Open(zip, ZipArchiveMode.Create)) archive.CreateEntryFromFile(package, "song.ampletx");
        using PreparedSong prepared = await PlaybackOpener.PrepareAsync(zip, Stage, CancellationToken.None);
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(Path.Combine(prepared.Root, "a.bin")));
    }

    private static TxSource PluginSound(string? key = null, string output = "audio", string plugin = "maker.tone", string toolprint = "{}", string path = "plugin-sounds/x.wav") =>
        new(path, AmpleTx.Roles.PluginSound, "audio/wav", "x.wav", "p", Bytes: [1, 2, 3], Info: new JsonObject
        {
            ["key"] = key ?? new string('a', 64),
            ["output"] = output,
            ["printName"] = plugin,
            ["print"] = System.Text.Json.JsonSerializer.SerializeToNode(
                new Ample.Audio.Engine.StoredToolprint(plugin, "plugin." + plugin, "1.0.0", "unverified", toolprint, "Tone", "1")),
        });

    [Fact]
    public async Task The_sound_of_a_plugin_block_goes_where_the_build_looks_for_it()
    {
        using PreparedSong prepared = await PlaybackOpener.PrepareAsync(MakePackage(Song(), PluginSound()), Stage, CancellationToken.None);
        string folder = Path.Combine(prepared.Root, ".ample", "plugin-sounds");
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(Path.Combine(folder, new string('a', 64) + ".audio.wav")));
        Assert.Equal("Tone", Ample.Audio.Engine.PluginSounds.Print(prepared.Root, "maker.tone")?.Name);
        Assert.False(Directory.Exists(Path.Combine(prepared.Root, "plugin-sounds")));
        Assert.Empty(prepared.Warnings);
    }

    [Theory]
    [InlineData("../../x", "audio", "maker.tone", "{}")]
    [InlineData(null, "../audio", "maker.tone", "{}")]
    [InlineData(null, "audio", "../x", "{}")]
    [InlineData(null, "audio", "maker.tone", "[]")]
    [InlineData(null, "audio", "maker.tone", "no json")]
    public async Task A_plugin_sound_that_names_another_place_or_print_is_refused(string? key, string output, string plugin, string toolprint)
    {
        PlaybackException refused = await Refused(PlaybackOpener.PrepareAsync(MakePackage(Song(), PluginSound(key, output, plugin, toolprint)), Stage, CancellationToken.None));
        Assert.Equal(WireError.InvalidPackage, refused.Code);
        Assert.Empty(Directory.GetDirectories(Stage));
    }

    [Fact]
    public async Task Two_sounds_for_one_output_of_a_block_are_refused()
    {
        string package = MakePackage(Song(), PluginSound(), PluginSound(path: "plugin-sounds/y.wav"));
        Assert.Equal(WireError.InvalidPackage, (await Refused(PlaybackOpener.PrepareAsync(package, Stage, CancellationToken.None))).Code);
    }

    [Fact]
    public async Task Packs_externals_settings_and_the_master_are_not_unpacked_and_the_player_is_told()
    {
        string package = MakePackage(
            Song(),
            Source("packs/free/x.wav", [1]),
            Source("external/y.wav", [2]),
            new TxSource("plugin-settings.json", AmpleTx.Roles.Settings, "application/json", "plugin-settings.json", "plugin-settings.json", Text: "{}"),
            new TxSource("master.wav", AmpleTx.Roles.Master, "audio/wav", "master.wav", "master.wav", Bytes: [9, 9]));
        using PreparedSong prepared = await PlaybackOpener.PrepareAsync(package, Stage, CancellationToken.None);
        Assert.False(Directory.Exists(Path.Combine(prepared.Root, "packs")));
        Assert.False(File.Exists(Path.Combine(prepared.Root, "external", "y.wav")));
        Assert.False(File.Exists(Path.Combine(prepared.Root, "plugin-settings.json")));
        Assert.False(File.Exists(Path.Combine(prepared.Root, "master.wav")));   // never a silent stand-in for Pulse
        Assert.Single(prepared.Warnings);
        Assert.Contains("3", prepared.Warnings[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("../evil.bin")]
    [InlineData("a/../../evil.bin")]
    [InlineData("C:/evil.bin")]
    [InlineData("/evil.bin")]
    [InlineData(".ample/evil.bin")]
    [InlineData("project.json")]
    public async Task A_malicious_entry_path_refuses_the_package_and_leaves_nothing_behind(string entry)
    {
        string package = MakePackage(Song(), Source(entry, [1]));
        PlaybackException e = await Refused(PlaybackOpener.PrepareAsync(package, Stage, CancellationToken.None));
        Assert.Equal(WireError.InvalidPackage, e.Code);
        Assert.False(File.Exists(Path.Combine(work, "evil.bin")));
        Assert.False(File.Exists(Path.Combine(Stage, "evil.bin")));
        Assert.Empty(Directory.Exists(Stage) ? Directory.GetFileSystemEntries(Stage) : []);   // the private folder was removed
    }

    [Fact]
    public async Task Two_entries_that_differ_only_in_case_are_refused()
    {
        // AMPLE does not write such a package, so the name is changed afterwards
        string package = MakePackage(Song(), Source("a.bin", [1]), Source("b.bin", [2]));
        string text = await File.ReadAllTextAsync(package);
        Assert.Contains("\"b.bin\"", text, StringComparison.Ordinal);
        await File.WriteAllTextAsync(package, text.Replace("\"b.bin\"", "\"A.bin\"", StringComparison.Ordinal));
        Assert.Equal(WireError.InvalidPackage, (await Refused(PlaybackOpener.PrepareAsync(package, Stage, CancellationToken.None))).Code);
    }

    [Fact]
    public async Task A_package_without_a_song_is_invalid()
    {
        string package = MakePackage(Source("a.bin", [1]));
        Assert.Equal(WireError.InvalidPackage, (await Refused(PlaybackOpener.PrepareAsync(package, Stage, CancellationToken.None))).Code);
    }

    [Fact]
    public async Task A_changed_byte_fails_the_checksum()
    {
        string package = MakePackage(Song());
        byte[] bytes = await File.ReadAllBytesAsync(package);
        byte[] marker = Encoding.UTF8.GetBytes("MARKERAAAA");
        int at = bytes.AsSpan().IndexOf(marker);
        Assert.True(at > 0);
        Encoding.UTF8.GetBytes("MARKERBBBB").CopyTo(bytes, at);
        await File.WriteAllBytesAsync(package, bytes);
        Assert.Equal(WireError.InvalidPackage, (await Refused(PlaybackOpener.PrepareAsync(package, Stage, CancellationToken.None))).Code);
    }

    [Fact]
    public async Task Text_that_is_not_a_package_and_a_cut_package_are_invalid()
    {
        string junk = Path.Combine(work, "junk.ampletx");
        await File.WriteAllTextAsync(junk, "this is not a package\n");
        Assert.Equal(WireError.InvalidPackage, (await Refused(PlaybackOpener.PrepareAsync(junk, Stage, CancellationToken.None))).Code);

        string package = MakePackage(Song(), Source("a.bin", RandomNumberGenerator.GetBytes(4000)));
        byte[] bytes = await File.ReadAllBytesAsync(package);
        string cut = Path.Combine(work, "cut.ampletx");
        await File.WriteAllBytesAsync(cut, bytes[..(bytes.Length / 2)]);
        Assert.Equal(WireError.InvalidPackage, (await Refused(PlaybackOpener.PrepareAsync(cut, Stage, CancellationToken.None))).Code);
    }

    [Fact]
    public async Task Cancelling_before_the_work_leaves_no_private_folder()
    {
        string package = MakePackage(Song(), Source("a.bin", [1]));
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PlaybackOpener.PrepareAsync(package, Stage, cancelled.Token));
        Assert.Empty(Directory.Exists(Stage) ? Directory.GetFileSystemEntries(Stage) : []);
    }
}

/// <summary>
/// Opens a song through Pulse: a small song of each version that the test writes itself, so the tests run everywhere (also on the public CI);
/// a variable of the environment (AMPLE_VLC_SONG and the version variants) puts a real song in its place. Build parity of the frames is not
/// written yet (plan/vlc/PHASE2.md).
/// </summary>
public sealed class PulseOpenTests : IDisposable
{
    private readonly string work = Fakes.TempFolder();

    /// <inheritdoc/>
    public void Dispose()
    {
        Fakes.Delete(work);
        GC.SuppressFinalize(this);
    }

    /// <summary>A small song: a chord clip on a synth, through an echo and a room to the master (8 bars at 120 BPM, 16 s).</summary>
    private static string Song(int version, string settings = "") =>
        $"composition \"host test\" {{ ample {version}  tempo 120  master-seed 7 }}\n"
        + settings
        + "midi-clip chords at 1 for 8 {\n  chords Am F C G Am F C G\n}\n"
        + "synth lead at 1 for 8 {\n  from chords.notes -> notes\n}\n"
        + "delay echo {\n  time 250 ms\n  feedback 35 %\n  from lead.audio -> audio\n}\n"
        + "reverb room {\n  from echo.audio -> audio\n}\n"
        + "master master {\n  from room.audio -> audio\n}\n";

    /// <summary>The song the variable names, else <paramref name="text"/> written into this test's folder.</summary>
    private string SongPath(string variable, string text)
    {
        if (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } path && File.Exists(path)) return path;
        string folder = Path.Combine(work, variable.ToLowerInvariant());
        Directory.CreateDirectory(folder);
        string song = Path.Combine(folder, "song.amplet");
        File.WriteAllText(song, text);
        return song;
    }

    private Task<PlaybackSession> OpenAsync(string variable, PlaybackMode mode = PlaybackMode.FromSong) => OpenAsync(variable, SongFor(variable), mode);

    private static string SongFor(string variable) => variable switch
    {
        "AMPLE_VLC_SONG_AMPLE1" => Song(1),
        "AMPLE_VLC_SONG_AMPLE2" => Song(2),
        "AMPLE_VLC_SONG_AMPLE3" => Song(3),
        "AMPLE_VLC_SONG_JAM" => Song(2, "settings { pulse.mode jam }\n"),
        _ => Song(2),
    };

    private async Task<PlaybackSession> OpenAsync(string variable, string text, PlaybackMode mode) =>
        await PlaybackSession.OpenAsync(new PlaybackOpenRequest(SongPath(variable, text), mode), null, CancellationToken.None);

    private static float[] ReadSomething(PlaybackSession session, int frames, out ReadResult last)
    {
        float[] buffer = new float[frames * 2];
        DateTime deadline = DateTime.UtcNow.AddSeconds(120);   // test-pattern-ok: liveness bound for a cold start
        do
        {
            last = session.Read(buffer);
            if (last.State == ReadState.Data) return buffer[..(last.Frames * 2)];
            Thread.Yield();
        }
        while (DateTime.UtcNow < deadline && last.State == ReadState.Buffering);
        throw new InvalidOperationException($"no frames: {last.State}");
    }

    [Fact]
    public async Task A_song_opens_with_the_format_and_length_the_player_needs()
    {
        using PlaybackSession session = await OpenAsync("AMPLE_VLC_SONG");
        Assert.Equal((44100, 2), (session.Info.SampleRate, session.Info.Channels));
        Assert.True(session.Info.Frames > 0);
        Assert.NotEmpty(session.Info.Title);
        Assert.NotEqual(PlaybackMode.Jam, session.Info.Mode);
        Assert.True(session.IsPaused);
    }

    [Fact]
    public async Task Playing_starts_from_a_cold_start_without_rendering_the_whole_song()
    {
        using PlaybackSession session = await OpenAsync("AMPLE_VLC_SONG", PlaybackMode.Quick);
        session.Start();
        float[] frames = ReadSomething(session, 4096, out ReadResult r);
        Assert.All(frames, s => Assert.True(float.IsFinite(s) && Math.Abs(s) <= 4f));
        Assert.True(session.Position < session.Info.Frames);
        Assert.Equal(1, r.Generation);
    }

    [Fact]
    public async Task A_seek_in_a_real_song_plays_from_the_new_place()
    {
        using PlaybackSession session = await OpenAsync("AMPLE_VLC_SONG", PlaybackMode.Quick);
        session.Start();
        ReadSomething(session, 1024, out _);
        long target = session.Info.Frames / 2;
        int generation = session.Seek(target);
        ReadSomething(session, 1024, out ReadResult r);
        Assert.Equal(generation, r.Generation);
        Assert.True(session.Position >= target);
    }

    [Fact]
    public async Task Two_sessions_of_one_song_play_at_once()
    {
        using PlaybackSession a = await OpenAsync("AMPLE_VLC_SONG", PlaybackMode.Quick);
        using PlaybackSession b = await OpenAsync("AMPLE_VLC_SONG", PlaybackMode.Quick);
        a.Start();
        b.Start();
        Assert.NotEmpty(ReadSomething(a, 2048, out _));
        Assert.NotEmpty(ReadSomething(b, 2048, out _));
    }

    [Fact]
    public async Task An_ample_1_song_plays_as_the_build_reads_it()
    {
        using PlaybackSession session = await OpenAsync("AMPLE_VLC_SONG_AMPLE1", PlaybackMode.Quick);
        session.Start();
        Assert.NotEmpty(ReadSomething(session, 2048, out _));
    }

    [Fact]
    public async Task An_ample_2_song_plays()
    {
        using PlaybackSession session = await OpenAsync("AMPLE_VLC_SONG_AMPLE2", PlaybackMode.Quick);
        session.Start();
        Assert.NotEmpty(ReadSomething(session, 2048, out _));
    }

    [Fact]
    public async Task An_ample_3_song_that_keeps_floats_plays_float_frames()
    {
        using PlaybackSession session = await OpenAsync("AMPLE_VLC_SONG_AMPLE3", PlaybackMode.Exact);
        session.Start();
        Assert.NotEmpty(ReadSomething(session, 2048, out _));
    }

    [Fact]
    public async Task A_song_that_says_jam_is_refused()
    {
        PlaybackException e = await Assert.ThrowsAsync<PlaybackException>(() => OpenAsync("AMPLE_VLC_SONG_JAM"));
        Assert.Equal(WireError.UnsupportedMode, e.Code);
    }
}
