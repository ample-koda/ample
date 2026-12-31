using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Serendipity.Tracker;

namespace Ample.Serendipity;

/// <summary>The editor of an opl block: the presets, the instrument file and the panel of the FM sound that the tracker has too (<see cref="OplPatchPanel"/>). Text stays
/// the source: every control is one change of the song (<see cref="OplEditing"/>), one step of Undo.</summary>
public sealed class OplWindow : Window
{
    private readonly SongDocument song;
    private readonly string block;
    private readonly ComboBox presets = new() { MinWidth = 160, Margin = new Thickness(0, 0, 8, 0) };
    private readonly Controls.PathTextBlock note = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 4) };
    private bool filling;

    /// <summary>Initializes a new instance of the <see cref="OplWindow"/> class.</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The block.</param>
    public OplWindow(SongDocument song, string block)
    {
        this.song = song ?? throw new ArgumentNullException(nameof(song));
        this.block = block;
        Title = "OPL: " + block;
        Width = 620;
        Height = 760;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(this, "OPL sound of " + block);
        presets.ItemsSource = OplPresets.Names;
        presets.ToolTip = "Takes the place of the sound of the block, also of its file";
        AutomationProperties.SetName(presets, "Preset");
        presets.SelectionChanged += (_, _) =>
        {
            if (!filling && presets.SelectedItem is string name) Write((text, parse) => OplEditing.SetPreset(text, parse, block, name), $"{block}: preset {name}");
        };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        Panel = new OplPatchPanel(new OplPanelActions(
            Change,
            word => Task.FromResult(Write((text, parse) => OplEditing.SetConnection(text, parse, block, word), $"{block}: connection {word}")),
            (patch, words) => Task.FromResult(Write((text, parse) => OplEditing.SetBytes(text, parse, block, patch), $"{block}: {words}")),
            Grows: true));
        WrapPanel bar = new();
        bar.Children.Add(new TextBlock { Text = "Preset", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        bar.Children.Add(presets);
        bar.Children.Add(TrackerView.Tool("Undo", "Undo", "Undo" + KeyMap.Hint("undo"), song.Undo));
        bar.Children.Add(TrackerView.Tool("Redo", "Redo", "Redo" + KeyMap.Hint("redo"), song.Redo));
        StackPanel all = new() { Margin = new Thickness(12) };
        all.Children.Add(bar);
        all.Children.Add(note);
        all.Children.Add(Panel);
        Content = new ScrollViewer { Content = all, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Action<IReadOnlyList<Diagnostic>> again = _ => Dispatcher.BeginInvoke(new Action(Refresh));
        song.Checked += again;
        Closed += (_, _) => song.Checked -= again;
        Refresh();
    }

    /// <summary>Gets the panel of the sound.</summary>
    internal OplPatchPanel Panel { get; }

    /// <summary>Gets the sentence about where the sound comes from, or why it cannot be shown.</summary>
    internal string Note => note.Text;

    private Task<bool> Change(string field, int value, string words) =>
        Task.FromResult(Panel?.Patch is { } patch && Write((text, parse) => OplEditing.SetField(text, parse, block, patch, field, value), $"{block}: {words}"));

    private bool Write(Func<string, Func<string, AmpleDocument>, (string? Text, string? Error)> edit, string done)
    {
        bool written = song.EditOpl(edit, done);
        Refresh();
        return written;
    }

    // the panel shows the text as it is now, not the model of the last check: a second change starts from the first
    private void Refresh()
    {
        AmpleDocument now = song.ParsedNow();
        BlockNode? node = now.Blocks.FirstOrDefault(b => b.Name == block && b.Type == "opl");
        if (node is null || !song.Spec.Templates.TryGetValue("opl", out TemplateSpec? template))
        {
            Panel.Show(null, false);
            note.Text = "The block is not in the song.";
            return;
        }

        string Written(string name) => node.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? string.Empty;
        string file = Written("file"), preset = Written("preset");
        filling = true;
        try
        {
            presets.SelectedItem = file.Length > 0 ? null : preset.Length > 0 ? preset : OplPresets.None;
        }
        finally
        {
            filling = false;
        }

        try
        {
            OplSound sound = OplPresets.SoundOf(song.ProjectRoot, node, template);
            Panel.Show(sound.Patch, true, new OplLearn(block, field => new LearnTarget(block, field), () => song.IsReadOnly ? StudioSession.LookOnlyRefusal : null, Change));
            bool bytes = file.Length > 0 && !System.IO.Path.HasExtension(file);
            note.Text = file.Length == 0
                ? "Every value you change is written in the block and goes over the preset."
                : bytes ? "The sound is written as bytes." : $"The sound comes from {file}. A change writes its bytes in the song; the file stays as it is.";
        }
        catch (Exception e) when (e is AmpleException or System.IO.IOException or UnauthorizedAccessException)
        {
            Panel.Show(null, false);
            note.Text = e.Message + " Choose a preset, or repair it in the source.";
        }
    }
}
