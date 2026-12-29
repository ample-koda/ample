using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Ample.Storage.History;
using static Ample.Serendipity.Tests.DialogParts;

namespace Ample.Serendipity.Tests;

/// <summary>The dialogs of the acts, shown as a person sees them and used through the patterns of UI Automation: what is on, what is refused, what comes back.</summary>
public sealed class HistoryDialogsTests
{
    private static readonly DangerPlan Drop = new(
        "Drop the line 'mix'", ["The line 'mix' is archived; nothing is deleted.", "2 node(s) are only reachable from it."], "Nothing is lost by dropping.", "drop mix");

    private static readonly string[] DropParts =
    [
        "The line 'mix' is archived", "2 node(s)", "Nothing is lost by dropping. Last backup today.", "A backup into C:\\backups is made first.",
        "Type exactly: drop mix",
    ];

    [Fact]
    public void Do_it_is_off_until_the_text_and_the_reason_are_right() => WpfThread.Run(() =>
    {
        (DangerPlan Plan, string Typed, string Reason)? ran = null;
        DangerousActModel model = new(
            _ => Task.FromResult(Drop),
            (plan, typed, reason, _) =>
            {
                ran = (plan, typed, reason);
                return Task.CompletedTask;
            },
            () => new DangerBackup("last backup today", "C:\\backups", true, false),
            (_, _) => Task.FromResult("Backup made."));
        bool done = Ask(owner => DangerousActWindow.AskAsync(owner, model), window =>
        {
            Assert.Equal("Drop the line 'mix'", window.Title);
            string shown = string.Join("\n", All<TextBlock>(window).Select(t => t.Text));
            foreach (string part in DropParts) Assert.Contains(part, shown);

            Button run = Named<Button>(window, "Do it");
            TextBox typed = Named<TextBox>(window, "Type the text exactly"), reason = Named<TextBox>(window, "Reason");
            Assert.Equal((string.Empty, string.Empty), (typed.Text, reason.Text));   // nothing is filled in for the person
            Assert.False(run.IsEnabled);
            typed.Text = "drop mix";
            Assert.False(run.IsEnabled);
            reason.Text = "because";
            Assert.True(run.IsEnabled);
            typed.Text = "drop Mix";
            Assert.False(run.IsEnabled);
            typed.Text = "drop mix";
            Invoke(Named<Button>(window, "Make a backup now"));
            Assert.Contains("Backup made.", All<TextBlock>(window).Select(t => t.Text));
            Picture(window, "danger");
            Invoke(run);
        });
        Assert.True(done);
        Assert.Equal((Drop, "drop mix", "because"), ran);
    });

    [Fact]
    public void The_window_stays_while_the_act_runs_and_closing_it_before_changes_nothing() => WpfThread.Run(() =>
    {
        TaskCompletionSource gate = new();
        int runs = 0;
        DangerousActModel Model() => new(
            _ => Task.FromResult(Drop),
            (_, _, _, _) =>
            {
                runs++;
                return gate.Task;
            },
            () => new DangerBackup(string.Empty, null, false, false),
            (_, _) => Task.FromResult(string.Empty));
        Assert.False(Ask(owner => DangerousActWindow.AskAsync(owner, Model()), window =>
        {
            Assert.Equal(Visibility.Collapsed, Named<Button>(window, "Make a backup now").Visibility);
            window.Close();
        }));
        Assert.Equal(0, runs);
        Assert.True(Ask(owner => DangerousActWindow.AskAsync(owner, Model()), window =>
        {
            Named<TextBox>(window, "Type the text exactly").Text = "drop mix";
            Named<TextBox>(window, "Reason").Text = "because";
            Invoke(Named<Button>(window, "Do it"));
            Assert.False(Named<Button>(window, "Cancel").IsEnabled);
            window.Close();
            Assert.True(window.IsVisible);   // its end must be seen
            gate.SetResult();
        }));
        Assert.Equal(1, runs);
    });

    [Fact]
    public void A_plan_that_changed_is_shown_and_the_text_must_be_typed_again() => WpfThread.Run(() =>
    {
        DangerPlan now = Drop;
        List<DangerPlan> ran = [];
        DangerousActModel model = new(
            _ => Task.FromResult(now),
            (plan, _, _, _) =>
            {
                if (!ReferenceEquals(plan, now)) throw new Ample.Core.Abstractions.AmpleException("AMP5245", "The project changed.");
                ran.Add(plan);
                return Task.CompletedTask;
            },
            () => new DangerBackup(string.Empty, null, false, false),
            (_, _) => Task.FromResult(string.Empty));
        Assert.True(Ask(owner => DangerousActWindow.AskAsync(owner, model), window =>
        {
            TextBox typed = Named<TextBox>(window, "Type the text exactly");
            typed.Text = "drop mix";
            Named<TextBox>(window, "Reason").Text = "because";
            now = Drop with { Impact = ["3 node(s) are only reachable from it."] };
            Invoke(Named<Button>(window, "Do it"));
            Assert.Equal(string.Empty, typed.Text);
            Assert.False(Named<Button>(window, "Do it").IsEnabled);
            Assert.Contains("3 node(s) are only reachable from it.", All<TextBlock>(window).Select(t => t.Text));
            Assert.DoesNotContain("2 node(s) are only reachable from it.", All<TextBlock>(window).Select(t => t.Text));
            typed.Text = "drop mix";
            Invoke(Named<Button>(window, "Do it"));
        }));
        Assert.Same(now, Assert.Single(ran));
    });

    [Fact]
    public void The_checkpoint_dialog_gives_the_name_and_the_choice() => WpfThread.Run(() =>
    {
        CheckpointChoice? all = Ask(owner => Task.FromResult(CheckpointDialog.Ask(owner, "garage")), window =>
        {
            Named<TextBox>(window, "Checkpoint name").Text = "chorus";
            Named<CheckBox>(window, CheckpointDialog.KeepFirst).IsChecked = true;
            Picture(window, "checkpoint");
            Invoke(Named<Button>(window, "Save all work and checkpoint"));
        });
        Assert.Equal(new CheckpointChoice("chorus", true, true), all);
        CheckpointChoice? saved = Ask(owner => Task.FromResult(CheckpointDialog.Ask(owner, "garage")), window => Invoke(Named<Button>(window, "Saved files only")));
        Assert.Equal(new CheckpointChoice(string.Empty, false, false), saved);
        Assert.Null(Ask(owner => Task.FromResult(CheckpointDialog.Ask(owner, "garage")), window => window.Close()));
    });

    [Fact]
    public void A_name_that_is_taken_keeps_the_dialog_open_and_says_why() => WpfThread.Run(() =>
    {
        string? name = Ask(owner => Task.FromResult(ForkDialog.Ask(owner, "start", ["studio", "mix"])), window =>
        {
            TextBox box = Named<TextBox>(window, "Branch name");
            Assert.Equal(string.Empty, box.Text);
            box.Text = "mix";
            Invoke(Named<Button>(window, "Create the branch"));
            Assert.True(window.IsVisible);
            Assert.Equal("There is already a branch called mix.", ((HistoryDialog)window).ProblemText);
            Picture(window, "fork");
            box.Text = " mix 2 ";
            Assert.Equal(string.Empty, ((HistoryDialog)window).ProblemText);
            Invoke(Named<Button>(window, "Create the branch"));
        });
        Assert.Equal("mix 2", name);
        (string Name, string Reason)? tag = Ask(owner => Task.FromResult(TagDialog.Ask(owner, "start", ["v1"])), window =>
        {
            Named<TextBox>(window, "Tag name").Text = "v1";
            Invoke(Named<Button>(window, "Tag it"));
            Assert.True(window.IsVisible);
            Named<TextBox>(window, "Tag name").Text = "v2";
            Named<TextBox>(window, "Tag reason").Text = "better";
            Picture(window, "tag");
            Invoke(Named<Button>(window, "Tag it"));
        });
        Assert.Equal(("v2", "better"), tag);
    });

    [Fact]
    public void A_tag_moves_to_another_revision_that_is_named_with_its_branches() => WpfThread.Run(() =>
    {
        NodeInfo Node(string id, string message) => new(id, null, "checkpoint", message, DateTimeOffset.UnixEpoch, new Dictionary<string, string>(), false, null);
        HistoryTag tag = new("v1", "node:aaaaaaaaaa", "x");
        HistorySnapshot history = new(
            "garage", false, [new LineInfo("garage", "work", "node:cccccccccc", false)], [tag, new HistoryTag("v2", "node:bbbbbbbbbb", "y")],
            [Node("node:aaaaaaaaaa", "first"), Node("node:bbbbbbbbbb", "second"), Node("node:cccccccccc", "third")]);
        IReadOnlyList<(string Value, string Text)> rows = HistoryPickDialog.TagTargets(tag, history);
        Assert.Equal([("node:cccccccccc", "third  (garage)  cccccccc"), ("node:bbbbbbbbbb", "second  (tag: v2)  bbbbbbbb")], rows);
        string? to = Ask(owner => Task.FromResult(new HistoryPickDialog("Move a tag", "Tag: v1", "Go on", rows, "Choose the checkpoint it moves to.").Ask(owner)), window =>
        {
            All<ListBox>(window).Single().SelectedIndex = 1;
            Picture(window, "move-tag");
            Invoke(Named<Button>(window, "Go on"));
        });
        Assert.Equal("node:bbbbbbbbbb", to);
    });

    [Fact]
    public void Another_name_for_a_branch_is_checked_before_it_is_taken() => WpfThread.Run(() =>
    {
        string? name = Ask(owner => Task.FromResult(RenameBranchDialog.Ask(owner, "idea", ["studio", "garage", "idea"])), window =>
        {
            TextBox field = Named<TextBox>(window, "Branch name");
            Assert.Equal("idea", field.Text);
            field.Text = "garage";
            Invoke(Named<Button>(window, "Rename"));
            Assert.Equal("There is already a branch called garage.", ((HistoryDialog)window).ProblemText);
            field.Text = " bridge ";
            Picture(window, "rename-branch");
            Invoke(Named<Button>(window, "Rename"));
        });
        Assert.Equal("bridge", name);
    });

    private static readonly PromotePreview Nothing = new("garage", "node:0123456789", "garage", false, [new("song.amplet", "changed"), new("extra.amplet", "added")]);

    /// <summary>Gets every case of the question before a branch becomes the main one, with its parts as text.</summary>
    public static TheoryData<string, string> PromoteCases => new()
    {
        { "nothing-lost", "Files that change|song.amplet: changed|extra.amplet: added" },
        { "lost", "Leaves the song (only on studio)|Hotfix snare|Saved changes without a checkpoint|Not saved: song.amplet||Files that change|song.amplet: changed|extra.amplet: added" },
        { "only-unsaved", "Leaves the song (only on studio)|Not saved: song.amplet||Files that change|song.amplet: changed|extra.amplet: added" },
        {
            "branch-open", "Files that change|song.amplet: changed|extra.amplet: added||Not included (garage is open)|"
                + "Saved changes without a checkpoint. Make a checkpoint first to include them.|Not saved: song.amplet"
        },
        { "another-open", "Files that change|song.amplet: changed|extra.amplet: added" },   // the work of a third branch is not touched
    };

    [Theory]
    [MemberData(nameof(PromoteCases))]
    public void The_promote_dialog_has_a_part_for_what_leaves_what_changes_and_what_is_not_included(string name, string parts) => WpfThread.Run(() =>
    {
        PromotePreview preview = name switch
        {
            "lost" => Nothing with { Current = "studio", Dirty = true, OnlyOnStudio = ["Hotfix snare"], Unsaved = ["song.amplet"] },
            "only-unsaved" => Nothing with { Current = "studio", Unsaved = ["song.amplet"] },
            "branch-open" => Nothing with { Dirty = true, Unsaved = ["song.amplet"] },
            "another-open" => Nothing with { Current = "idea", Dirty = true, Unsaved = ["song.amplet"] },
            _ => Nothing,
        };
        Assert.Equal(parts, string.Join("||", PromoteDialog.Sections(preview).Select(s => string.Join(
            '|', s.Lines.Select(l => l.Aside is null ? l.Text : $"{l.Text}: {l.Aside}").Prepend(s.Note is null ? s.Heading : $"{s.Heading} {s.Note}")))));
        bool loses = name is "lost" or "only-unsaved";
        InBothThemes(name == "another-open" ? null : "promote-" + name, owner => new PromoteDialog(preview).Ask(owner), window =>
        {
            Assert.Equal("Make garage the main branch", window.Title);
            string[] shown = [.. Said(window)];
            Assert.Equal("studio gets the files of garage. What studio has now stays in the history.", shown[0]);
            Assert.DoesNotContain(shown, t => t.Contains("01234567", StringComparison.Ordinal));
            Assert.Equal(loses, Named<Button>(window, "Cancel").IsDefault);   // Enter does not take the work out of the song
            Assert.Equal(!loses, Named<Button>(window, "Make garage the main branch").IsDefault);
            Assert.Equal(name == "branch-open" ? ["Files that change", "Not included"] : loses ? ["Leaves the song", "Files that change"] : ["Files that change"], Lists(window));
            if (loses)
            {
                TextBlock heading = Named<TextBlock>(window, "Leaves the song (only on studio)");
                Assert.Same(window.FindResource("Warning"), heading.Inlines.First().Foreground);
            }
        });
    });

    [Fact]
    public void The_promote_dialog_names_the_branch_that_was_chosen() => WpfThread.Run(() =>
        InBothThemes(null, owner => new PromoteDialog(Nothing with { Branch = "idea", Current = "idea", Dirty = true }).Ask(owner), window =>
        {
            Assert.Equal("Make idea the main branch", window.Title);
            Assert.DoesNotContain("garage", string.Join("\n", All<TextBlock>(window).Select(t => t.Text)));
            Assert.Contains("(idea is open)", Named<TextBlock>(window, "Not included (idea is open)").Inlines.OfType<System.Windows.Documents.Run>().Last().Text);
        }));

    [Fact]
    public void Thirty_files_scroll_and_a_long_path_ends_in_an_ellipsis_while_the_buttons_stay_in_sight() => WpfThread.Run(() =>
    {
        string far = string.Join('/', Enumerable.Repeat("a long folder name Agjpqy", 6)) + "/song.amplet";
        string wordy = "Lower the snare by two and move the fill, because the first chorus came in too early after the break and the guitar was hidden Agjpqy";
        PromotePreview many = Nothing with
        {
            Current = "studio",
            OnlyOnStudio = [wordy, "Hotfix snare"],
            Changes = [new(far, "changed"), .. Enumerable.Range(1, 29).Select(i => new FileChange($"parts/part {i:00}.amplet", i % 3 == 0 ? "added" : "changed"))],
        };
        InBothThemes("promote-30-files", owner => new PromoteDialog(many).Ask(owner), window =>
        {
            ScrollViewer scroll = Named<ScrollViewer>(window, "Details");
            Assert.True(scroll.ScrollableHeight > 0);
            Assert.True(scroll.Focusable);   // the arrows scroll it
            Button go = Named<Button>(window, "Make garage the main branch");
            Assert.InRange(go.TranslatePoint(new Point(0, go.ActualHeight), window).Y, 0, window.ActualHeight);
            TextBlock path = All<TextBlock>(window).Single(t => t.Text == far);
            Assert.Equal((TextTrimming.CharacterEllipsis, (object)far), (path.TextTrimming, path.ToolTip));
            TextBlock wrapped = All<TextBlock>(window).Single(t => t.Text == wordy), dot = All<TextBlock>(window).First(t => t.Text == "•");
            double oneRow = All<TextBlock>(window).Single(t => t.Text == "Hotfix snare").ActualHeight;
            Assert.True(wrapped.ActualHeight > oneRow * 1.7, "the long line has two rows");
            Assert.True(wrapped.TranslatePoint(default, window).X > dot.TranslatePoint(new Point(dot.ActualWidth, 0), window).X);   // both start right of the dot
            double[] words = [.. All<TextBlock>(window).Where(t => t.Text is "changed" or "added").Select(t => t.TranslatePoint(default, window).X).Distinct()];
            Assert.Single(words);   // one column
        });
    });

    [Fact]
    public void The_other_questions_have_the_same_shape() => WpfThread.Run(() =>
    {
        UnsavedItem[] files = [new("song.amplet"), new("parts/a verse with a long name Agjpqy.amplet")];
        InBothThemes("unsaved", owner => FilesDialog.Unsaved(files, "Going to another branch leaves them behind.").Ask(owner) == 0, window =>
        {
            Assert.Equal(["2 files have changes that are not saved.", "Going to another branch leaves them behind."], Said(window).Take(2));
            Assert.Equal(["Not saved"], Lists(window));
            Assert.Contains("parts/a verse with a long name Agjpqy.amplet", All<TextBlock>(window).Select(t => t.Text));
        });
        InBothThemes("restore", owner => FilesDialog.Restore("first snapshot", "garage").Ask(owner) == 0, window => Assert.Equal("Checkpoint: first snapshot", Said(window).First()));
        InBothThemes("discard-all", owner => FilesDialog.DiscardAll([new("notes.txt", "removed"), new("song.amplet", "changed")], ["new.txt"]).Ask(owner) == 0, window =>
            Assert.Equal(["Files that go back", "Stays as it is"], Lists(window)));
        InBothThemes("checkpoint", owner => CheckpointDialog.Ask(owner, "garage") is not null, window => Assert.Equal("Branch: garage", Said(window).First()));
        InBothThemes("tag", owner => TagDialog.Ask(owner, "start", []) is not null, window =>
            Assert.Equal(["Checkpoint: start", "Moving or removing a tag asks for a reason."], Said(window).Take(2)));
        InBothThemes("branch", owner => ForkDialog.Ask(owner, "start", []) is not null, window => Assert.Equal("Checkpoint: start", Said(window).First()));
        InBothThemes("rename", owner => RenameBranchDialog.Ask(owner, "idea", []) is not null, window => Assert.Equal("Branch: idea", Said(window).First()));
        (string, string)[] rows = [("a", "Hotfix snare  (garage)  01234567"), ("b", "start  89abcdef")];
        InBothThemes(
            "move-tag",
            owner => new HistoryPickDialog("Move a tag", "Tag: v1", "Go on", rows, "Choose the checkpoint it moves to.").Ask(owner) is not null,
            window => Assert.Equal("Tag: v1", Said(window).First()));
    });

    // AMPLE Metal draws the title bar of a window itself: what the dialog says comes after it
    private static IEnumerable<string> Said(Window window) => All<TextBlock>(window).Select(t => t.Text).SkipWhile(t => t.Length <= 1 || t == window.Title);

    // the names of the lists as a screen reader hears them
    private static string[] Lists(Window window) =>
        [.. All<Grid>(window).Select(System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement).OfType<System.Windows.Automation.Peers.AutomationPeer>()
            .Where(p => p.GetAutomationControlType() == System.Windows.Automation.Peers.AutomationControlType.List).Select(p => p.GetName())];

    // the check runs in the dark theme and in AMPLE Metal, with a picture of each, and every dialog is left with Cancel
    private static void InBothThemes(string? picture, Func<Window, bool> show, Action<Window> use)
    {
        foreach (string theme in new[] { StudioTheme.Dark, StudioTheme.Metal })
        {
            using InTheme _ = new(theme);
            Assert.False(Ask(owner => Task.FromResult(show(owner)), window =>
            {
                use(window);
                if (picture is not null) Picture(window, $"dialog-{picture}-{theme}");
                Invoke(Named<Button>(window, "Cancel"));
            }));
        }
    }

    // shows a dialog over a small owner, lets the check use it once it is up, and gives what it answered
    private static T Ask<T>(Func<Window, Task<T>> show, Action<Window> use)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        Window owner = new() { Width = 700, Height = 500, ShowInTaskbar = false, ShowActivated = false };
        owner.Show();
        Exception? failure = null;
        bool used = false;
        DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) =>
        {
            if (used || owner.OwnedWindows.Cast<Window>().FirstOrDefault(w => w.IsLoaded) is not { } window) return;
            used = true;
            timer.Stop();
            try { use(window); }
            catch (Exception ex)
            {
                failure = ex;
                window.Close();
            }
        };
        timer.Start();
        Task<T> asked = show(owner);
        WpfThread.PumpUntil(() => asked.IsCompleted, 0);
        timer.Stop();
        owner.Close();
        if (failure is not null) throw new InvalidOperationException("The check of the dialog failed: " + failure.Message, failure);
        return asked.GetAwaiter().GetResult();
    }
}
