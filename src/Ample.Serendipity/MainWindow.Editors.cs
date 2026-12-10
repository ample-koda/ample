using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>
/// The menu items of agent FI's windows that do not belong to one block (plan/native-studio-gaps.md I10, I11): Templates and beats, and Samples and packs, at the end of
/// the View menu. They are added once when the window is made (no window is created at start).
/// </summary>
public partial class MainWindow
{
    private void AddEditorMenuItems()
    {
        if (ViewMenu is null) return;
        ViewMenu.Items.Add(new Separator());
        MenuItem templates = new() { Header = "_Templates and beats…" };
        System.Windows.Automation.AutomationProperties.SetAutomationId(templates, "TemplatesAndBeats");
        templates.Click += (_, _) => ShowPanel("templates");   // the docked Templates panel (agent OS, 2026-11-27); a card opens its form
        ViewMenu.Items.Add(templates);
        MenuItem samples = new() { Header = "Samples and _packs…" };
        System.Windows.Automation.AutomationProperties.SetAutomationId(samples, "SamplesAndPacks");
        samples.Click += (_, _) => OpenForSong(song => new SamplesWindow(song));
        ViewMenu.Items.Add(samples);
        MenuItem keyboard = new() { Header = "On-screen _keyboard…" };   // todo K1 (agent OS, 2026-11-27)
        System.Windows.Automation.AutomationProperties.SetAutomationId(keyboard, "OnScreenKeyboard");
        keyboard.Click += (_, _) => ShowKeyboard();
        ViewMenu.Items.Add(keyboard);
        MenuItem outline = new() { Header = "_Outline" };   // branches, tags and blocks (agent OS, 2026-11-27)
        System.Windows.Automation.AutomationProperties.SetAutomationId(outline, "OutlinePanel");
        outline.Click += (_, _) => ShowPanel("outline");
        ViewMenu.Items.Add(outline);
    }

    // a window that belongs to the song that is shown
    private void OpenForSong(Func<SongDocument, Window> make)
    {
        if (ActiveSong is not { } song)
        {
            Status.Text = "This belongs to a song: open or choose a song first.";
            return;
        }

        Window window = make(song);
        window.Owner = this;
        window.Show();
    }
}
