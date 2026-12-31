using System.Windows.Threading;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>Pictures of the windows of a project template (<c>AMPLE_STUDIO_SHOT_TEMPLATE=1</c>); nothing is written and the song is not changed.</summary>
public partial class MainWindow
{
    // .template.png: "Save as template" for the last two blocks of the song, with its first switch and value ticked; .insert.png: the form that puts that template in;
    // .master.png: the question about a second master
    private void ShotTemplates(AmpleDocument song, string path)
    {
        string[] chosen = [.. song.Blocks.Skip(Math.Max(0, song.Blocks.Count - 2)).Select(b => b.Name)];
        string source = TemplateEdits.Extract(ActiveSong!.Text, new SongEditContext(session!.Spec, _ => song, session.NoteOptions), chosen).Text ?? string.Empty;
        TemplateSaveDialog save = new(chosen, TemplateEdits.LeftOut(song, chosen), source) { Owner = this };
        save.TickForPicture();
        save.Show();
        ShotWindow(save, path + ".template.png");
        (string? id, string? json, _) = save.Make();
        save.Close();
        if (id is not null && ProjectTemplates.Read(json, ProjectTemplates.PathOf(id)) is { } made)
        {
            TemplatesWindow insert = new(ActiveSong, template: made) { Owner = this };
            insert.Show();
            Dispatcher.Invoke(() => { }, DispatcherPriority.Background);   // the form is made when the window is loaded
            ShotWindow(insert, path + ".insert.png");
            insert.Close();
        }

        ChoiceDialog master = new(TemplatesWindow.MasterTitle, TemplatesWindow.MasterQuestion, TemplatesWindow.MasterAnswers, null, null) { Owner = this };
        master.Show();
        ShotWindow(master, path + ".master.png");
        master.Close();
    }
}
