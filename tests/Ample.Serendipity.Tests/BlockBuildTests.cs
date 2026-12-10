using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>Playing one block builds only that block and what feeds it, and a second time comes from the cache of the project.</summary>
public sealed class BlockBuildTests
{
    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    [Fact]
    public async Task A_block_is_built_on_its_own_and_a_second_time_comes_from_the_cache()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-blockbuild-" + Guid.NewGuid().ToString("N"));
        string project = Path.Combine(folder, "project");
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(project, RepoRoot());   // a new project gets the starter song (sq, space, mix, master)
            string text = File.ReadAllText(session.FirstSong);
            (WaveSource? first, string firstMessage) = await session.BuildBlockAsync(session.FirstSong, text, "space");
            Assert.True(first is not null, firstMessage);
            Assert.Equal("space", first!.Block);
            Assert.DoesNotContain("0 rendered", firstMessage, StringComparison.Ordinal);   // the first time it renders
            (WaveSource? again, string againMessage) = await session.BuildBlockAsync(session.FirstSong, text, "space");
            Assert.Equal(first.DataId, again?.DataId);
            Assert.Contains("0 rendered", againMessage, StringComparison.Ordinal);   // the second time all from the cache
            using Stream sound = session.OpenBlockSound(first, CancellationToken.None);
            Assert.True(sound.Length > 44, "the take of the block is a WAV with sound");
            Assert.Equal(text, File.ReadAllText(session.FirstSong));   // the song was not saved or changed by it
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task The_last_block_of_a_song_of_more_than_256_blocks_has_its_sound()
    {
        // Fuse play of Transcendence (324 blocks) said "master has no sound to play": the block was looked up in the list of drawn waves, which keeps 256
        string folder = Path.Combine(Path.GetTempPath(), "ample-blockbuild-" + Guid.NewGuid().ToString("N"));
        string project = Path.Combine(folder, "project");
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(project, RepoRoot());
            System.Text.StringBuilder song = new("composition \"t\" { ample 1  tempo 120  master-seed 7 }\n\nsilence v0 {\n}\n");
            for (int i = 1; i <= 300; i++) song.Append(System.Globalization.CultureInfo.InvariantCulture, $"\nvolume v{i} {{\n  gain -{i % 7} dB\n  from v{i - 1}.audio -> audio\n}}\n");
            song.Append("\nmaster out {\n  from v300.audio -> audio\n}\n");
            File.WriteAllText(session.FirstSong, song.ToString());
            IReadOnlyList<WaveSource>? waves = null;
            session.BlockBuilt += (_, built) => waves = built;   // Fuse play draws these on the board
            (WaveSource? sound, string message) = await session.BuildBlockAsync(session.FirstSong, song.ToString(), "out");
            Assert.True(sound is not null, message);
            Assert.Equal("out", sound!.Block);
            Assert.NotNull(waves);
            Assert.Equal(sound.DataId, waves!.Single(w => w.Block.Length == 0).DataId);   // the master's sound, under the empty name (the player strip)
            Assert.Contains(waves, w => w.Block == "v300");   // past the old cap of 256
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task One_port_of_a_block_is_its_own_take_data_and_an_unknown_port_has_none()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-blockbuild-" + Guid.NewGuid().ToString("N"));
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
            string text = File.ReadAllText(session.FirstSong);
            (WaveSource? whole, _) = await session.BuildBlockAsync(session.FirstSong, text, "space");
            (WaveSource? main, string message) = await session.BuildBlockAsync(session.FirstSong, text, "space", port: "out");
            Assert.True(main is not null, message);
            Assert.Equal(whole!.DataId, main!.DataId);   // the main audio output is the sound the card plays, whatever role the take stores it under
            (WaveSource? none, _) = await session.BuildBlockAsync(session.FirstSong, text, "space", port: "no-such-port");
            Assert.Null(none);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task A_block_that_is_not_in_the_song_gives_a_reason_and_no_sound()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-blockbuild-" + Guid.NewGuid().ToString("N"));
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
            (WaveSource? none, string message) = await session.BuildBlockAsync(session.FirstSong, File.ReadAllText(session.FirstSong), "no-such-block");
            Assert.Null(none);
            Assert.False(string.IsNullOrWhiteSpace(message));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
