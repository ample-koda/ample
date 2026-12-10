using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Ample.Docs;
using Ample.Language;
using ICSharpCode.AvalonEdit.Rendering;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A drum pattern in the native editor: the hints after the voices of a one-line pattern, the summary of a folded one, the gutter (fold, +, -) from
/// <see cref="LineActions.Providers"/> and the quick list, as the web and the language server show them (same song as DrumLineActionsTests).
/// </summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class DrumLineActionsEditorTests
{
    private static readonly SpecData Spec = SpecRoot.At(FindRoot()).LoadSpecData();

    private const string Song = "composition \"x\" { ample 2  tempo 120  master-seed 1 }\ndrums d {\n  kit ample-circuit\n"
        + "  pattern kick:x.......x.......@l-2 snare:....x.......x...\n}\n";

    private const int PatternLine = 4;

    private static string FindRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    private static (CodeEditor Editor, Window Window) Editor(string text)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        CodeEditor editor = new() { Assist = new SongLanguage(Spec, t => Parser.Parse(t, Spec)), FoldWideNotes = false };
        Window win = new() { Width = 900, Height = 400, Content = editor };
        win.Show();
        editor.Text = text;
        win.UpdateLayout();
        return (editor, win);
    }

    private static List<(string Name, string Text)> Chips(CodeEditor editor, int line)
    {
        TextView view = editor.Editor.TextArea.TextView;
        view.EnsureVisualLines();
        VisualLine visual = view.GetOrConstructVisualLine(editor.Editor.Document.GetLineByNumber(line));
        return [.. visual.Elements.OfType<InlineObjectElement>().Select(e =>
            (System.Windows.Automation.AutomationProperties.GetName(e.Element), ((TextBlock)((Border)e.Element).Child).Text))];
    }

    private static void With(string text, Action<CodeEditor> check) => WpfThread.Run(() =>
    {
        (CodeEditor editor, Window win) = Editor(text);
        try { check(editor); }
        finally { win.Close(); }
    });

    [Fact]
    public void A_one_line_pattern_shows_a_hint_after_each_voice_and_has_a_fold_and_a_plus_in_the_gutter() => With(Song, editor =>
    {
        Assert.Equal([("Note hint", "beats 1, 3 · level -2"), ("Note hint", "beats 2, 4")], Chips(editor, PatternLine));
        Assert.Equal(["fold", "expand"], editor.GutterMarksOf(PatternLine).Select(m => m.Kind));
        Assert.Empty(Chips(editor, 3));
    });

    [Fact]
    public void A_folded_pattern_shows_its_summary_and_hidden_hints_show_nothing() => With(Song, editor =>
    {
        editor.ToggleNotesFold(PatternLine);
        Assert.True(editor.IsNotesFolded(PatternLine));
        Assert.Equal([("Folded notes", "▸ pattern 2 voices · 4 hits · 1 bar")], Chips(editor, PatternLine));
        editor.ToggleNotesFold(PatternLine);
        editor.NoteHints = false;
        Assert.Empty(Chips(editor, PatternLine));
        Assert.Equal(Song, editor.Text);
    });

    [Fact]
    public void The_quick_list_of_a_pattern_line_says_drum_hints() => With(Song, editor =>
    {
        Assert.Equal(["Fold line", "Hide drum hints"], editor.NoteViewActions(PatternLine).Select(a => a.Title));
        Assert.Empty(editor.NoteViewActions(3));
    });

    [Fact]
    public void Expand_from_the_gutter_gives_one_voice_a_line_and_collapse_brings_the_line_back() => With(Song, editor =>
    {
        List<string> changes = [];
        editor.TextReplaced += (text, _) => { changes.Add(text); editor.Text = text; };
        Assert.True(editor.RunLineAction("drums.expand", PatternLine));
        Assert.Contains("  pattern {", changes[0], StringComparison.Ordinal);
        Assert.Contains(editor.GutterMarksOf(PatternLine), m => m.Kind == "collapse" && m.ActionId == "drums.collapse");
        Assert.Empty(Chips(editor, PatternLine + 2));
        Assert.True(editor.RunLineAction("drums.collapse", PatternLine));
        Assert.Equal(Song, changes[1]);
    });
}
