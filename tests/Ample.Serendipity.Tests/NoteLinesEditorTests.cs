using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Ample.Docs;
using Ample.Language;
using ICSharpCode.AvalonEdit.Rendering;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Notes one to a line in the native editor: the gutter (fold, expand, collapse), the ask limit of a big expand, the hints after the notes, the summary of a
/// folded line, the quick actions (Ctrl+. and Alt+Enter) and the settings.
/// </summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class NoteLinesEditorTests
{
    private static readonly string Root = FindRoot();
    private static readonly SpecData Spec = SpecRoot.At(Root).LoadSpecData();

    private const string Head2 = "composition \"x\" { ample 2  tempo 120  master-seed 1 }\n\n";
    private const string Song2 = Head2 + "midi-clip lead {\n  notes 1:0:1:45:100 1:2:1:43:90\n  bars 2\n}\n";

    private static string FindRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    private static string ManyNotes(int count) =>
        Head2 + "midi-clip lead {\n  notes " + string.Join(' ', Enumerable.Range(0, count).Select(i => $"{1 + (i / 4)}:{i % 4}:1:{40 + (i % 12)}:100")) + "\n  bars 64\n}\n";

    private static (CodeEditor Editor, Window Window) Editor(string text, double width = 900)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        CodeEditor editor = new() { Assist = new SongLanguage(Spec, t => Parser.Parse(t, Spec)) };
        Window win = new() { Width = width, Height = 400, Content = editor };
        win.Show();
        editor.Text = text;
        win.UpdateLayout();
        return (editor, win);
    }

    // the text of the chips (hints, summary) that the view puts on a line
    private static List<(string Name, string Text)> Chips(CodeEditor editor, int line)
    {
        TextView view = editor.Editor.TextArea.TextView;
        view.EnsureVisualLines();
        VisualLine visual = view.GetOrConstructVisualLine(editor.Editor.Document.GetLineByNumber(line));
        return [.. visual.Elements.OfType<InlineObjectElement>().Select(e =>
            (System.Windows.Automation.AutomationProperties.GetName(e.Element), ((TextBlock)((Border)e.Element).Child).Text))];
    }

    private static int LineOf(string text, string part) => text[..text.IndexOf(part, StringComparison.Ordinal)].Count(c => c == '\n') + 1;

    [Fact]
    public void The_right_click_menu_names_quick_actions_once_with_its_keys_on_the_section_header()
    {
        WpfThread.Run(() =>
        {
            (CodeEditor editor, Window win) = Editor(Song2);
            try
            {
                static List<MenuItem> Quick(ContextMenu menu) =>
                    [.. menu.Items.OfType<MenuItem>().Where(i => ((string)i.Header).StartsWith("Quick", StringComparison.OrdinalIgnoreCase))];
                editor.Editor.TextArea.Caret.Line = LineOf(Song2, "notes ");
                ContextMenu menu = new();
                editor.FillContextMenu(menu);
                MenuItem header = Assert.Single(Quick(menu));
                Assert.Equal("Quick actions", header.Header);
                Assert.Equal("Ctrl+.", header.InputGestureText);

                editor.Editor.TextArea.Caret.Line = 1;
                editor.FillContextMenu(menu);
                Assert.Equal("Quick Actions…", Assert.Single(Quick(menu)).Header);
            }
            finally
            {
                win.Close();
            }
        });
    }

    [Fact]
    public void A_notes_line_has_a_fold_and_an_expand_mark_in_the_gutter_and_the_glyphs_sit_in_their_columns()
    {
        WpfThread.Run(() =>
        {
            (CodeEditor editor, Window win) = Editor(Song2);
            try
            {
                int line = LineOf(Song2, "notes ");
                IReadOnlyList<GutterMark> marks = editor.GutterMarksOf(line);
                Assert.Contains(marks, m => m.Kind == "fold");
                Assert.Contains(marks, m => m.Kind == "expand" && m.ActionId == "notes.expand");
                Assert.Empty(editor.GutterMarksOf(1));

                GutterMark fold = marks.First(m => m.Kind == "fold");
                Assert.Equal((0, "▾"), CodeEditor.NoteGutterMargin.Place(fold, folded: false));
                Assert.Equal((0, "▸"), CodeEditor.NoteGutterMargin.Place(fold, folded: true));
                Assert.Equal((1, "+"), CodeEditor.NoteGutterMargin.Place(marks.First(m => m.Kind == "expand"), folded: false));
            }
            finally
            {
                win.Close();
            }
        });
    }

    [Fact]
    public void Expand_from_the_gutter_is_one_change_and_collapse_brings_the_line_back()
    {
        WpfThread.Run(() =>
        {
            (CodeEditor editor, Window win) = Editor(Song2);
            try
            {
                List<(string Text, string Label)> changes = [];
                editor.TextReplaced += (text, label) => { changes.Add((text, label)); editor.Text = text; };
                int line = LineOf(Song2, "notes ");
                Assert.True(editor.RunLineAction("notes.expand", line));
                Assert.Single(changes);
                Assert.Contains("note A2  at 1:0  len 1  vel 100", changes[0].Text, StringComparison.Ordinal);
                Assert.Contains("note G2  at 1:2  len 1  vel 90", changes[0].Text, StringComparison.Ordinal);
                Assert.Contains(editor.GutterMarksOf(line), m => m.Kind == "collapse");

                Assert.True(editor.RunLineAction("notes.collapse", line));
                Assert.Equal(Song2, changes[1].Text);
                Assert.False(editor.RunLineAction("notes.collapse", 1));
            }
            finally
            {
                win.Close();
            }
        });
    }

    [Fact]
    public void Expand_asks_first_only_above_the_limit_and_a_no_changes_nothing()
    {
        WpfThread.Run(() =>
        {
            string song = ManyNotes(40);
            (CodeEditor editor, Window win) = Editor(song);
            try
            {
                List<string> asked = [];
                bool answer = false;
                editor.AskLineAction = q => { asked.Add(q); return answer; };
                int changes = 0;
                editor.TextReplaced += (_, _) => changes++;
                int line = LineOf(song, "notes ");

                editor.ExpandAskAbove = 40;   // 40 notes: at the limit, no question
                Assert.True(editor.RunLineAction("notes.expand", line));
                Assert.Empty(asked);
                Assert.Equal(1, changes);

                editor.ExpandAskAbove = 32;   // the default: 40 is above it
                Assert.True(editor.RunLineAction("notes.expand", line));
                Assert.Single(asked);
                Assert.Contains("40", asked[0], StringComparison.Ordinal);
                Assert.Equal(1, changes);

                answer = true;
                Assert.True(editor.RunLineAction("notes.expand", line));
                Assert.Equal(2, changes);
            }
            finally
            {
                win.Close();
            }
        });
    }

    [Fact]
    public void Every_note_gets_a_hint_and_the_hints_can_be_switched_off()
    {
        WpfThread.Run(() =>
        {
            (CodeEditor editor, Window win) = Editor(Song2);
            try
            {
                int line = LineOf(Song2, "notes ");
                List<(string Name, string Text)> chips = Chips(editor, line);
                Assert.Equal(2, chips.Count);
                Assert.All(chips, c => Assert.Equal("Note hint", c.Name));
                Assert.Equal(NoteLines.Hint(NotePipeline.ReadEntry("1:0:1:45:100")!), chips[0].Text);
                Assert.StartsWith("A2", chips[0].Text, StringComparison.Ordinal);
                Assert.Equal("1:0:1:45:100 1:2:1:43:90", editor.Editor.Document.GetText(editor.Editor.Document.GetLineByNumber(line))["  notes ".Length..]);

                editor.NoteHints = false;
                Assert.Empty(Chips(editor, line));
                Assert.Empty(Chips(editor, 1));
            }
            finally
            {
                win.Close();
            }
        });
    }

    [Fact]
    public void A_line_wider_than_the_editor_is_folded_to_its_summary_and_unfolds_on_request()
    {
        WpfThread.Run(() =>
        {
            string song = ManyNotes(24);
            (CodeEditor editor, Window win) = Editor(song, width: 500);
            try
            {
                int line = LineOf(song, "notes ");
                Assert.True(editor.IsNotesFolded(line));
                List<(string Name, string Text)> chips = Chips(editor, line);
                (string name, string text) = Assert.Single(chips);
                Assert.Equal("Folded notes", name);
                Assert.StartsWith("▸ 24 notes", text, StringComparison.Ordinal);

                editor.ToggleNotesFold(line);
                Assert.False(editor.IsNotesFolded(line));
                Assert.Equal(24, Chips(editor, line).Count);

                editor.ToggleNotesFold(line);
                Assert.True(editor.IsNotesFolded(line));

                editor.FoldWideNotes = false;   // an explicit choice stays; a fresh editor with the setting off does not fold
                (CodeEditor plain, Window other) = Editor(song, width: 500);
                try
                {
                    plain.FoldWideNotes = false;
                    Assert.False(plain.IsNotesFolded(line));
                }
                finally
                {
                    other.Close();
                }
            }
            finally
            {
                win.Close();
            }
        });
    }

    [Fact]
    public void A_short_notes_line_is_not_folded_and_a_line_outside_a_midi_clip_has_no_notes_view()
    {
        WpfThread.Run(() =>
        {
            (CodeEditor editor, Window win) = Editor(Song2);
            try
            {
                Assert.False(editor.IsNotesFolded(LineOf(Song2, "notes ")));
                Assert.False(editor.IsNotesFolded(1));
                editor.ToggleNotesFold(1);
                Assert.False(editor.IsNotesFolded(1));
            }
            finally
            {
                win.Close();
            }
        });
    }

    [Fact]
    public void The_quick_actions_of_a_notes_line_hold_expand_fold_and_the_hints_and_an_empty_line_says_so()
    {
        WpfThread.Run(() =>
        {
            (CodeEditor editor, Window win) = Editor(Song2);
            try
            {
                int line = LineOf(Song2, "notes ");
                editor.Editor.CaretOffset = editor.Editor.Document.GetLineByNumber(line).Offset + 4;
                List<string> titles = [.. editor.QuickActionItems(out _).Select(a => a.Title)];
                Assert.Contains("Expand notes", titles);
                Assert.Contains("Fold line", titles);
                Assert.Contains("Hide note hints", titles);

                (string _, Action hide, bool _) = editor.QuickActionItems(out _).First(a => a.Title == "Hide note hints");
                bool? chosen = null;
                Action<bool>? before = CodeEditor.NoteHintsChosen;
                CodeEditor.NoteHintsChosen = on => chosen = on;
                try
                {
                    hide();
                }
                finally
                {
                    CodeEditor.NoteHintsChosen = before;
                }

                Assert.False(editor.NoteHints);
                Assert.False(chosen);
                Assert.Contains("Show note hints", editor.QuickActionItems(out _).Select(a => a.Title));

                string? status = null;
                editor.AssistStatus += s => status = s;
                editor.Editor.CaretOffset = editor.Editor.Text.Length;   // the empty last line
                Assert.True(editor.RunCommand("quick-actions-alt"));
                Assert.Equal("No quick actions", status);
            }
            finally
            {
                win.Close();
            }
        });
    }

    [Fact]
    public void The_song_language_gives_the_expand_action_with_its_count_and_question()
    {
        SongLanguage language = new(Spec, t => Parser.Parse(t, Spec));
        string song = ManyNotes(40);
        int line = LineOf(song, "notes ");
        CodeAction expand = Assert.Single(language.Actions(song, line, line, 4), a => a.Id == "notes.expand");
        Assert.Equal(40, expand.Items);
        Assert.False(string.IsNullOrEmpty(expand.Question));
        Assert.Equal(40, expand.NewText.Split('\n').Count(l => l.TrimStart().StartsWith("note ", StringComparison.Ordinal)));
    }

    [Fact]
    public void Alt_Enter_and_Ctrl_dot_both_open_the_quick_actions_and_Alt_Enter_reads_as_a_system_key()
    {
        Assert.Equal("Ctrl+.", KeyMap.Commands.Single(c => c.Id == "quick-actions").DefaultKeys);
        Assert.Equal("Alt+Enter", KeyMap.Commands.Single(c => c.Id == "quick-actions-alt").DefaultKeys);
        Assert.Equal(KeyMap.FromPress(Key.System, Key.Enter, ModifierKeys.Alt), KeyMap.FromPress(Key.Enter, Key.None, ModifierKeys.Alt));
        Assert.True(KeyMap.TryParse("Alt+Enter", out KeyChord chord));
        Assert.Equal(chord, KeyMap.FromPress(Key.System, Key.Enter, ModifierKeys.Alt));
    }

    [Fact]
    public void The_settings_keep_hints_fold_and_the_ask_limit_and_hold_the_limit_in_its_range()
    {
        EditorSettings settings = new();
        Assert.True(settings.NoteHints);
        Assert.True(settings.FoldWideNotes);
        Assert.Equal(NoteLines.AskAbove, settings.ExpandAskAbove);
        settings.ExpandAskAbove = -5;
        settings.Normalize();
        Assert.Equal(0, settings.ExpandAskAbove);
        settings.ExpandAskAbove = int.MaxValue;
        settings.Normalize();
        Assert.Equal(EditorSettings.MaxExpandAskAbove, settings.ExpandAskAbove);
        Assert.Contains(SettingsCatalog.Items, i => i.Title == "Note hints");
        Assert.Contains(SettingsCatalog.Items, i => i.Title == "Fold wide notes lines");
        Assert.Contains(SettingsCatalog.Items, i => i.Title == "Expand notes: ask above");
    }

    [Fact]
    public void The_expand_question_opens_under_the_line_or_above_it_never_over_it()
    {
        Rect area = new(0, 0, 1000, 800), line = new(100, 300, 600, 18);
        Size size = new(300, 120);
        (double left, double top) = ChoiceDialog.Beside(line, size, area);
        Assert.Equal((100d, 322d), (left, top));
        Rect low = new(900, 720, 600, 18);
        (left, top) = ChoiceDialog.Beside(low, size, area);
        Assert.Equal((700d, 596d), (left, top));
        Assert.False(new Rect(left, top, size.Width, size.Height).IntersectsWith(low));
    }
}
