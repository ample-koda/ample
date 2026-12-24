using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The settings of a new song: the view it opens in and the template the dialog starts with.</summary>
public sealed class NewSongSettingsTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-newsong-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void A_new_song_opens_on_the_blocks_and_the_dialog_starts_with_the_basic_loop()
    {
        DocumentSettings documents = new();
        Assert.Equal(DocumentSettings.BlocksView, documents.NewSongView);
        Assert.Equal(0, documents.NewSongViewIndex);
        Assert.Equal("loop", documents.NewSongTemplate);
    }

    [Fact]
    public void The_code_view_is_view_one_and_anything_else_is_the_blocks()
    {
        DocumentSettings documents = new() { NewSongView = DocumentSettings.CodeView };
        Assert.Equal(1, documents.NewSongViewIndex);
        documents.NewSongView = "sideways";
        documents.Normalize();
        Assert.Equal(DocumentSettings.BlocksView, documents.NewSongView);
        Assert.Equal(0, documents.NewSongViewIndex);
    }

    [Fact]
    public void The_playlist_is_a_view_of_a_new_song_too()
    {
        DocumentSettings documents = new() { NewSongView = DocumentSettings.PlaylistView };
        documents.Normalize();
        Assert.Equal(DocumentSettings.PlaylistView, documents.NewSongView);
        Assert.Equal(5, documents.NewSongViewIndex);
    }

    [Fact]
    public void A_song_without_a_name_is_remembered_and_a_broken_line_is_not()
    {
        DocumentSettings documents = new();
        string song = Path.Combine(folder, "untitled-1.amplet");
        documents.Unnamed.Add(new UnnamedSong { Path = song, Hash = new string('a', 64) });
        documents.Unnamed.Add(new UnnamedSong { Path = "untitled-2.amplet", Hash = new string('a', 64) });   // no full path
        documents.Unnamed.Add(new UnnamedSong { Path = song, Hash = "short" });
        documents.Normalize();
        Assert.Equal(song, Assert.Single(documents.Unnamed).Path);
        documents.Unnamed = null!;
        documents.Normalize();
        Assert.Empty(documents.Unnamed);
    }

    [Fact]
    public void An_unknown_template_in_the_file_gives_the_basic_loop()
    {
        DocumentSettings documents = new() { NewSongTemplate = "gone" };
        documents.Normalize();
        Assert.Equal("loop", documents.NewSongTemplate);
        documents.NewSongTemplate = "full";
        documents.Normalize();
        Assert.Equal("full", documents.NewSongTemplate);
    }

    [Fact]
    public void Both_choices_survive_a_save_and_a_load()
    {
        string path = Path.Combine(folder, "settings.json");
        StudioSettings settings = new();
        settings.Documents.NewSongView = DocumentSettings.CodeView;
        settings.Documents.NewSongTemplate = "demo";
        Assert.True(settings.Save(path));
        StudioSettings back = StudioSettings.Load(path);
        Assert.Equal(DocumentSettings.CodeView, back.Documents.NewSongView);
        Assert.Equal("demo", back.Documents.NewSongTemplate);
    }

    [Fact]
    public void The_settings_window_lists_the_view_with_both_choices_and_writes_it_through()
    {
        SettingItem item = SettingsCatalog.Items.Single(i => i.Title == "New songs open in");
        Assert.Equal(SettingKind.Choice, item.Kind);
        Assert.Equal([DocumentSettings.BlocksView, DocumentSettings.CodeView, DocumentSettings.PlaylistView], item.Choices!().Select(c => c.Value).ToArray());
        StudioSettings settings = new();
        item.Set(settings, DocumentSettings.CodeView);
        Assert.Equal(DocumentSettings.CodeView, settings.Documents.NewSongView);
        Assert.Equal(DocumentSettings.CodeView, item.Get(settings));
    }
}
