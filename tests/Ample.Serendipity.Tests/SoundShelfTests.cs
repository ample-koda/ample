using System.IO;
using System.Windows;
using System.Windows.Threading;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The Sounds panel: what it lists, and a sound of an installed pack or of the project that becomes a channel or a clip.</summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class SoundShelfTests
{
    private const string Song = "composition \"n\" { ample 4  tempo 120  master-seed 1 }\n\n"
        + "sequencer sq at 1 for 4 {\n  sequence {\n    sequencer 1\n    channel kick drum sample=samples/kick.wav\n    pattern a bars=1\n      kick x...x...x...x...\n"
        + "    playlist\n      clip a track=1 at=1 for=4\n  }\n}\n\n"
        + "mixer console {\n  inputs 4\n  from sq.audio -> audio1\n}\n\nmaster out {\n  from console.audio -> audio\n}\n";

    private static async Task Run(Action<SongDocument, string, string> body)
    {
        string home = Directory.CreateTempSubdirectory("ample-shelf-").FullName, project = Path.Combine(home, "song"), packs = Path.Combine(home, "packs");
        try
        {
            foreach (string wav in new[] { "packs/free/box/kit/snare.wav", "packs/free/box/kit/hat.wav", "packs/licensed/bells/bell.wav", "song/samples/kick.wav", "song/.ample/private.wav" })
            {
                string full = Path.Combine(home, wav);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                await File.WriteAllBytesAsync(full, Wav.Encode(new short[44100], 44100));   // one second
            }

            AmpleHome.RegisterBuildPacks(project, [packs]);
            using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(project, "new.amplet"), Song);
                Window window = new() { Width = 900, Height = 600, Content = doc, ShowActivated = false };
                window.Show();
                StudioBehaviour.Attach(new StudioSettings());
                SynchronizationContext? before = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());   // as in the Studio: an await comes back to this thread
                try
                {
                    WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
                    body(doc, project, packs);
                }
                finally
                {
                    SynchronizationContext.SetSynchronizationContext(before);
                    StudioBehaviour.Attach(null);
                    window.Close();
                }
            });
        }
        finally
        {
            AmpleHome.UnregisterBuildPacks(project);
            try { Directory.Delete(home, true); } catch (IOException) { }
        }
    }

    [Fact]
    public Task The_list_has_the_sounds_of_the_project_and_of_the_packs_and_nothing_private() => Run((_, project, packs) =>
    {
        IReadOnlyList<ShelfSound> all = SoundShelf.Read(project, [packs]);
        Assert.Equal(
            ["Project/samples/kick", "bells/bell", "box/kit/hat", "box/kit/snare"],
            all.Select(s => string.Join('/', s.Group.Append(s.Name))));
        Assert.Equal(["snare"], all.Where(s => SoundShelf.Matches(s, "BOX sna")).Select(s => s.Name));
        Assert.DoesNotContain(all, s => SoundShelf.Matches(s, "box kick"));
    });

    [Theory]
    [InlineData("free/box/kit/snare.wav", "pack:free/box/kit/snare.wav", "pack:box/kit/snare.wav")]
    [InlineData("licensed/bells/bell.wav", "pack:licensed/bells/bell.wav", "pack:bells/bell.wav")]
    [InlineData("other/box/snare.wav", null, null)]
    [InlineData("free/snare.wav", null, null)]
    [InlineData("free/box/snare.mp3", null, null)]
    [InlineData("../free/box/snare.wav", null, null)]
    [InlineData("free/../../free/box/snare.wav", null, null)]
    public void A_file_of_a_pack_is_written_by_its_pack(string path, string? sample, string? file)
    {
        string packs = Path.Combine(Path.GetTempPath(), "ample-no-such-packs");
        string? value = SoundShelf.PackValue([packs], Path.Combine(packs, path));
        Assert.Equal(sample, value);
        Assert.Equal(file, value is null ? null : SoundShelf.FileValue(value));
    }

    [Fact]
    public Task A_sound_of_a_pack_becomes_a_channel_that_the_song_can_play_and_is_not_copied() => Run((doc, project, packs) =>
    {
        doc.UseSound(Path.Combine(packs, "free", "box", "kit", "snare.wav"), SoundsPanel.SoundUse.Channel);
        WpfThread.PumpUntil(() => doc.Text.Contains("channel snare", StringComparison.Ordinal), 0, 20_000);
        Assert.Contains("sample=pack:free/box/kit/snare.wav", doc.Text, StringComparison.Ordinal);
        Assert.Single(doc.Parsed!.Blocks, b => b.Type == "sequencer");
        Assert.Single(Directory.GetFiles(Path.Combine(project), "*.wav", new EnumerationOptions { RecurseSubdirectories = true }), f => !f.Contains(".ample", StringComparison.Ordinal));
        Assert.True(File.Exists(SampleSet.ResolveFolder(project, null, "pack:free/box/kit/snare.wav")));
        doc.Undo();
        Assert.Equal(Song, doc.Text);
    });

    [Fact]
    public Task A_sound_of_a_pack_becomes_a_clip_that_finds_its_file() => Run((doc, project, packs) =>
    {
        doc.UseSound(Path.Combine(packs, "licensed", "bells", "bell.wav"), SoundsPanel.SoundUse.Clip);
        WpfThread.PumpUntil(() => doc.Parsed!.Blocks.Any(b => b.Type == "import-audio"), 0, 20_000);
        BlockNode made = doc.Parsed!.Blocks.First(b => b.Type == "import-audio");
        Assert.Equal("pack:bells/bell.wav", PlaylistEditors.FileOf(made));
        Assert.Equal(1, Assert.Single(made.Parts).At);
        Assert.True(File.Exists(SampleSet.ResolveFolder(project, null, "pack:licensed/bells/bell.wav")));
        Assert.DoesNotContain(doc.Parsed.Diagnostics, d => d.Severity == Severity.Error);
    });

    [Fact]
    public void Sounds_that_are_still_being_read_are_not_called_none() => WpfThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
        string empty = Directory.CreateTempSubdirectory("ample-shelf-").FullName;
        System.Windows.Window window = new() { ShowActivated = false, ShowInTaskbar = false, Width = 300, Height = 300 };
        try
        {
            SoundsPanel panel = new();
            window.Content = panel;
            window.Show();
            WpfThread.PumpUntil(() => panel.IsVisible, 0, 10_000);
            panel.Show(empty);
            Assert.Equal("Reading the sounds...", panel.EmptyText);
            Assert.False(panel.OffersPacks);
            WpfThread.PumpUntil(() => panel.EmptyText != "Reading the sounds...", 0, 20_000);
            panel.Fill([new("kick", "C:/a/kick.wav", ["Project"])]);
            Assert.Null(panel.EmptyText);
            Assert.True(panel.OffersPacks);   // only sounds of the project: no pack yet
            panel.Fill([new("snare", "C:/p/snare.wav", ["box"])]);
            Assert.False(panel.OffersPacks);
        }
        finally
        {
            window.Close();
            Directory.Delete(empty);
        }
    });

    [Fact]
    public void The_tree_opens_by_folder_and_a_search_is_a_flat_list() => WpfThread.Run(() =>
    {
        SoundsPanel panel = new();
        panel.Fill([new("kick", "C:/a/kick.wav", ["Project", "samples"]), new("snare", "C:/p/snare.wav", ["box"]), new("hat", "C:/p/hat.wav", ["box"])]);
        Assert.Equal(["Project", "box"], panel.Shown);
        panel.Search("ha");
        Assert.Equal(["hat"], panel.Shown);
        panel.Search("nothing");
        Assert.Empty(panel.Shown);
        panel.Search(string.Empty);
        Assert.Equal(["Project", "box"], panel.Shown);
    });
}
