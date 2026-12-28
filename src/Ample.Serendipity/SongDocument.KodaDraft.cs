using System.Windows;
using System.Windows.Controls;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// R3 leftovers: a draft of Koda on this song. The board shows the blocks it would add as dashed ghosts, and the source shows a bar above the text (the web's
/// inline draft: what changes, Yes keep it, Not quite, No). Nothing in the song changes here: the answer goes back to Koda, which takes the draft over or not.
/// </summary>
public sealed partial class SongDocument
{
    private Border? kodaBar;
    private TextBlock? kodaBarText;
    private string? kodaProposed;

    /// <summary>Raised when the person answers the draft in the source: "keep", "not-quite" or "no".</summary>
    public event Action<string>? KodaDraftAnswered;

    /// <summary>What AMPLE knows about this song at this moment, for a question to Koda.</summary>
    /// <param name="file">The file, relative to the project.</param>
    /// <returns>The facts.</returns>
    internal KodaFacts FactsForKoda(string file)
    {
        string text = editor.Text;
        IReadOnlyList<string> names = [.. (Parsed?.Blocks ?? []).Select(b => b.Name)];
        return new KodaFacts
        {
            File = file,
            Version = Parsed?.Project?.Ample,
            Unsaved = Dirty,
            Problems = Diagnostics,
            ProblemsAreOlder = !ViewsAreCurrent,
            Failed = [.. names.Select(n => (Block: n, State: BuildStates.StateOf(n, text))).Where(s => s.State.Kind == CardBuildKind.Failed)
                .Select(s => (s.Block, s.State.Tip ?? s.State.Text))],
            PlayingBar = lastPlayBar,
            Muted = [.. playlist.MutedLines],
            Soloed = [.. playlist.SoloedLines],
        };
    }

    private (Ample.Language.AmpleDocument Song, IReadOnlyList<PlaylistClip> Clips)? kodaClips;   // of the song as it is parsed now: worked out once

    /// <summary>What Koda says about a stretch of bars of this song.</summary>
    /// <param name="range">The bars.</param>
    internal KodaItem? KodaBars(LoopRange range)
    {
        if (Parsed is not { } song) return null;
        if (kodaClips is not { } known || !ReferenceEquals(known.Song, song))
        {
            PlaylistLayout layout = PlaylistModel.Derive(song, song.Spec ?? session.Spec, LoadGroups(), PlaylistViewLines.Read(song.Lines));
            kodaClips = known = (song, [.. layout.Lines.SelectMany(l => l.Clips)]);
        }

        return KodaSpan.Of(song, known.Clips, range);
    }

    /// <summary>Gets the text of the draft that is shown, or null.</summary>
    public string? KodaDraftText => kodaProposed;

    /// <summary>Shows a draft of Koda on this song (its whole proposed text), or takes it away (null).</summary>
    /// <param name="proposed">The proposed text, or null.</param>
    public void ShowKodaDraft(string? proposed)
    {
        kodaProposed = proposed;
        if (proposed is null || string.Equals(proposed, editor.Text, StringComparison.Ordinal))
        {
            kodaProposed = null;
            board.Ghosts = [];
            if (kodaBar is not null) kodaBar.Visibility = Visibility.Collapsed;
            return;
        }

        IReadOnlyList<KodaGhost> ghosts = KodaDraft.AddedBlocks(Parsed, session.Parse(proposed));
        board.Ghosts = ghosts;
        KodaBarElement();
        kodaBarText!.Text = KodaDraft.InlineSummary(editor.Text, proposed, ghosts.Count);
        kodaBar!.Visibility = Visibility.Visible;
    }

    // the bar over the source: what the draft changes, the three answers and a look at the change itself
    private Border KodaBarElement()
    {
        if (kodaBar is not null) return kodaBar;
        kodaBarText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), TextWrapping = TextWrapping.Wrap };
        kodaBarText.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        Button Answer(string text, string value, string tip)
        {
            Button button = new() { Content = text, Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 0, 6, 0), ToolTip = tip };
            System.Windows.Automation.AutomationProperties.SetName(button, text);
            button.Click += (_, _) => KodaDraftAnswered?.Invoke(value);
            return button;
        }

        Button look = new() { Content = "Show the change", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 0, 6, 0) };
        look.Click += (_, _) =>
        {
            if (kodaProposed is not { } proposed || Window.GetWindow(this) is not { } owner) return;
            ChoiceDialog.Ask(owner, "Koda's draft", "What the draft changes in " + System.IO.Path.GetFileName(Path) + ".", ["Close"], ("Now", editor.Text), ("Koda's draft", proposed));
        };
        StackPanel row = new()
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                new TextBlock { Text = "Koda", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center },
                kodaBarText,
                Answer("Yes, keep it", "keep", "Take the draft over (Undo brings the old text back)"),
                Answer("Not quite", "not-quite", "Tell Koda what to change in the draft"),
                Answer("No", "no", "Throw the draft away"),
                look,
            },
        };
        kodaBar = new Border { Child = row, Padding = new Thickness(8, 4, 8, 4), BorderThickness = new Thickness(0, 0, 0, 1), Visibility = Visibility.Collapsed };
        kodaBar.SetResourceReference(Border.BackgroundProperty, "Chrome");
        kodaBar.SetResourceReference(Border.BorderBrushProperty, "Accent");
        System.Windows.Automation.AutomationProperties.SetName(kodaBar, "Koda's draft");
        DockPanel.SetDock(kodaBar, Dock.Top);
        return kodaBar;
    }
}
