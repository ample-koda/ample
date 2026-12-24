using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>What the New song dialog asked for.</summary>
/// <param name="Name">The file name without ".amplet".</param>
/// <param name="Title">The title on the composition line.</param>
/// <param name="Tempo">The first tempo.</param>
/// <param name="TemplateId">The template (<see cref="SongTemplates"/>).</param>
public sealed record NewSongChoice(string Name, string Title, double Tempo, string TemplateId);

/// <summary>
/// The dialog of a new song: the file name, the title (it follows the file name until it is edited), the first tempo and the starting point. The settings say
/// which starting point it opens with.
/// </summary>
internal static class NewSongDialog
{
    /// <summary>Asks for a new song.</summary>
    /// <param name="owner">The main window (it gives the colours).</param>
    /// <param name="nameError">Why a file name is not allowed, or null.</param>
    /// <param name="spec">The language limits (the tempo range).</param>
    /// <param name="templateId">The template the dialog opens with.</param>
    /// <param name="first">The template that stands in front (the one of the workflow), or null for the usual order.</param>
    /// <returns>The choice, or null when cancelled.</returns>
    public static NewSongChoice? Ask(Window owner, Func<string, string?> nameError, Ample.Language.SpecData spec, string templateId, string? first = null)
    {
        Window dialog = new()
        {
            Title = "New song",
            Owner = owner,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.ToolWindow,
            ShowInTaskbar = false,
            Background = (Brush)owner.FindResource("Chrome"),
            Foreground = (Brush)owner.FindResource("Text"),
            FontFamily = owner.FontFamily,
            FontSize = owner.FontSize,
        };
        TextBox name = Field("File name (.amplet is added)", "File name of the new song", "new-song");
        TextBox title = Field("Title", "Title of the new song", SongTemplates.TitleFromFile("new-song"));
        TextBox tempo = Field("Tempo (BPM)", "Tempo of the new song", SongTemplates.Find(templateId).Tempo.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
        ComboBox kind = new() { Margin = new Thickness(0, 6, 0, 0), MinWidth = 300 };
        AutomationProperties.SetName(kind, "Starting point of the new song");
        IReadOnlyList<SongTemplate> templates = first is null ? SongTemplates.All : SongTemplates.WithFirst(first);
        foreach (SongTemplate template in templates) kind.Items.Add(new ComboBoxItem { Content = template.Label, Tag = template.Id });
        kind.SelectedIndex = Math.Max(0, templates.ToList().FindIndex(t => t.Id == SongTemplates.Find(templateId).Id));
        TextBlock about = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 300, Margin = new Thickness(0, 4, 0, 0), Opacity = 0.75 };
        TextBlock problem = new()
        {
            Foreground = (Brush)owner.FindResource("Error"),
            Margin = new Thickness(0, 8, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 300,
            Visibility = Visibility.Collapsed,
        };
        string Chosen() => (kind.SelectedItem as ComboBoxItem)?.Tag as string ?? SongTemplates.DefaultId;
        void ShowAbout() => about.Text = SongTemplates.Find(Chosen()).Description;
        bool tempoEdited = false;
        bool tempoSyncing = false;
        tempo.TextChanged += (_, _) => { if (!tempoSyncing) tempoEdited = true; };
        kind.SelectionChanged += (_, _) =>
        {
            ShowAbout();
            if (tempoEdited) return;
            tempoSyncing = true;
            try
            {
                tempo.Text = SongTemplates.Find(Chosen()).Tempo.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            }
            finally
            {
                tempoSyncing = false;
            }
        };
        ShowAbout();

        // the title follows the file name until a person types in the title: after that the two are apart
        bool titleEdited = false;
        bool syncing = false;
        title.TextChanged += (_, _) => { if (!syncing) titleEdited = true; };
        name.TextChanged += (_, _) =>
        {
            if (titleEdited) return;
            syncing = true;
            try
            {
                title.Text = SongTemplates.TitleFromFile(name.Text);
            }
            finally
            {
                syncing = false;
            }
        };

        Button ok = new() { Content = "Create", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 6, 0) };
        Button cancel = new() { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        double tempoValue = SongTemplates.DefaultTempo;
        ok.Click += (_, _) =>
        {
            string? error = nameError(name.Text) ?? SongTemplates.TitleError(title.Text) ?? SongTemplates.TempoError(tempo.Text, spec, out tempoValue);
            if (error is null) { dialog.DialogResult = true; return; }
            problem.Text = error;
            problem.Visibility = Visibility.Visible;
        };
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        StackPanel root = new() { Margin = new Thickness(14) };
        root.Children.Add(Label("File name (.amplet is added):", name));
        root.Children.Add(name);
        root.Children.Add(Label("Title:", title, 8));
        root.Children.Add(title);
        root.Children.Add(Label("Tempo (BPM):", tempo, 8));
        root.Children.Add(tempo);
        root.Children.Add(Label("Start from:", kind, 8));
        root.Children.Add(kind);
        root.Children.Add(about);
        root.Children.Add(problem);
        root.Children.Add(buttons);
        dialog.Content = root;
        dialog.Loaded += (_, _) => { name.Focus(); name.SelectAll(); };
        if (dialog.ShowDialog() != true) return null;
        string fileName = name.Text.Trim();
        if (fileName.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase)) fileName = fileName[..^".amplet".Length].TrimEnd();
        return new NewSongChoice(fileName, title.Text.Trim(), tempoValue, Chosen());

        static TextBox Field(string _, string automationName, string text)
        {
            TextBox box = new() { Text = text, Width = 300, Margin = new Thickness(0, 4, 0, 0) };
            AutomationProperties.SetName(box, automationName);
            return box;
        }

        static TextBlock Label(string text, UIElement _, double top = 0) => new() { Text = text, Margin = new Thickness(0, top, 0, 0) };
    }
}
