using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The windows of a project template: saving with settings and switches, the form that puts one in, and the question about a second master.</summary>
public sealed class TemplateDialogTests : IAsyncLifetime
{
    private const string Song = "composition \"t\" { ample 3  tempo 120  master-seed 1 }\n\ndrums beat at 1 for 4 {\n  pattern kick:x...\n}\n\n"
        + "mixer mix {\n  from beat.audio -> audio1\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";

    private const string Source = "drums beat at 5 for 4 {\n  pattern snare:....x...\n  swing 10\n}\n\nvolume swell disabled {\n  gain -8\n  from beat.audio -> audio\n}";

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-templatedialog-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
        songPath = session.FirstSong;
        await File.WriteAllTextAsync(songPath, Song);
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        return Task.CompletedTask;
    }

    [Fact]
    public void Saving_makes_the_ticked_values_and_blocks_settings_under_their_labels() => WpfThread.Run(() =>
    {
        TemplateSaveDialog dialog = new(["beat", "swell"], [], Source);
        TextBox label = Named<TextBox>(dialog, "Label of swing of beat");
        Assert.False(label.IsEnabled);
        Assert.Equal(2, All(dialog).OfType<TextBlock>().Count(b => b.Text == "Label"));   // the column of the labels says what it is
        Named<CheckBox>(dialog, "Make swing of beat a setting").IsChecked = true;
        Assert.True(label.IsEnabled);
        label.Text = "Swing amount";
        Named<CheckBox>(dialog, "Let people switch swell on or off").IsChecked = true;
        Named<TextBox>(dialog, "Template name").Text = "Answer";
        (string? id, string? json, string? error) = dialog.Make();
        Assert.Null(error);
        ProjectTemplate t = ProjectTemplates.Read(json, ProjectTemplates.PathOf(id!))!;
        Assert.Equal([new("beat-swing", "Swing amount", "10"), new("use-swell", "swell", " disabled", " disabled")], t.Settings);
        Assert.Equal(Source.Replace("swing 10", "swing {{beat-swing}}", StringComparison.Ordinal).Replace("swell disabled", "swell{{use-swell}}", StringComparison.Ordinal), t.Source);
        dialog.Close();
    });

    [Fact]
    public void Nothing_ticked_saves_the_source_without_settings() => WpfThread.Run(() =>
    {
        TemplateSaveDialog dialog = new(["beat", "swell"], [], Source);
        ProjectTemplate t = ProjectTemplates.Read(dialog.Make().Json, "templates/x.json")!;
        Assert.Equal(Source, t.Source);
        Assert.Empty(t.Settings);
        dialog.Close();
    });

    [Fact]
    public void The_form_starts_at_the_first_bar_of_the_template_and_a_switch_is_a_check_box() => WpfThread.Run(() =>
    {
        SongDocument song = new(session!, songPath, Song);
        string source = Source.Replace("swell disabled", "swell{{use}}", StringComparison.Ordinal).Replace("swing 10", "swing {{swing}}", StringComparison.Ordinal);
        ProjectTemplate template = new("a", "Answer", string.Empty, source, [new("swing", "Swing", "10"), new("use", "Swell", " disabled", " disabled")], "templates/a.json");
        TemplatesWindow window = new(song, template: template);
        window.Show();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);   // the form is made when the window is loaded
        TextBox at = Named<TextBox>(window, "Starts at bar");
        Assert.Equal("5", at.Text);
        Assert.InRange(window.ActualHeight, 1, 400);   // as high as its fields, not a tall empty window
        CheckBox swell = Named<CheckBox>(window, "Swell");
        Assert.False(swell.IsChecked);
        swell.IsChecked = true;
        Named<TextBox>(window, "Swing").Text = "30";
        at.Text = "9";
        Named<Button>(window, "Insert the template").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Contains("drums beat-2 at 9 for 4 {\n  pattern snare:....x...\n  swing 30\n}\n\nvolume swell {\n", SongLineEnds.Plain(song.Text), StringComparison.Ordinal);
        window.Close();
    });

    [Fact]
    public void A_second_master_is_asked_about_and_linking_is_the_first_answer() => WpfThread.Run(() =>
    {
        ProjectTemplate template = new("a", "Answer", string.Empty, Source + "\n\nmaster mine {\n  from swell.audio -> audio\n}", [], "templates/a.json");
        SongDocument song = new(session!, songPath, Song);
        int asked = 0;
        Assert.False(song.InsertTemplate(template, new Dictionary<string, string>(), 5, () => { asked++; return TemplatesWindow.MasterOf(2); }));
        Assert.Equal(1, asked);
        Assert.Equal(Song, SongLineEnds.Plain(song.Text));   // Cancel changes nothing
        Assert.Equal("Link to the master of the song", TemplatesWindow.MasterAnswers[0]);
        Assert.True(song.InsertTemplate(template, new Dictionary<string, string>(), 5, () => TemplatesWindow.MasterOf(0)));
        Assert.Contains("from swell.audio -> audio2", song.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("master mine", song.Text, StringComparison.Ordinal);
        song.Undo();
        Assert.Equal(Song, SongLineEnds.Plain(song.Text));   // one step
        Assert.True(song.InsertTemplate(template, new Dictionary<string, string>(), 5, () => TemplatesWindow.MasterOf(1)));
        Assert.Contains("master mine {", song.Text, StringComparison.Ordinal);
    });

    [Fact]
    public void Nothing_is_asked_when_only_one_of_them_has_a_master() => WpfThread.Run(() =>
    {
        ProjectTemplate template = new("a", "Answer", string.Empty, Source, [], "templates/a.json");
        SongDocument song = new(session!, songPath, Song);
        Assert.True(song.InsertTemplate(template, new Dictionary<string, string>(), 5, () => throw new InvalidOperationException("asked")));
        Assert.Contains("drums beat-2 at 5 for 4 {", song.Text, StringComparison.Ordinal);
    });

    private static T Named<T>(DependencyObject root, string name)
        where T : FrameworkElement => All(root).OfType<T>().Single(e => AutomationProperties.GetName(e) == name);

    private static IEnumerable<DependencyObject> All(DependencyObject root) =>
        LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().SelectMany(child => All(child).Prepend(child));
}
