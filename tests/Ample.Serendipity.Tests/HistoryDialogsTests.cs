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
            Assert.Contains("• 3 node(s) are only reachable from it.", All<TextBlock>(window).Select(t => t.Text));
            Assert.DoesNotContain("• 2 node(s) are only reachable from it.", All<TextBlock>(window).Select(t => t.Text));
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
            Named<CheckBox>(window, "Also keep the state on the disk first").IsChecked = true;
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
        string? name = Ask(owner => Task.FromResult(ForkDialog.Ask(owner, "garage-3", ["studio", "mix"])), window =>
        {
            TextBox box = Named<TextBox>(window, "Branch name");
            Assert.Equal("garage-3", box.Text);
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
        (string Name, string Reason)? tag = Ask(owner => Task.FromResult(TagDialog.Ask(owner, "01234567 \"start\"", ["v1"])), window =>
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
        Assert.Equal([("node:cccccccccc", "cccccccc  third  (garage)"), ("node:bbbbbbbbbb", "bbbbbbbb  second  (tag: v2)")], rows);
        string? to = Ask(owner => Task.FromResult(new HistoryPickDialog("Move a tag", "Where does the tag v1 go?", "Go on", rows).Ask(owner)), window =>
        {
            All<ListBox>(window).Single().SelectedIndex = 1;
            Picture(window, "move-tag");
            Invoke(Named<Button>(window, "Go on"));
        });
        Assert.Equal("node:bbbbbbbbbb", to);
    });

    [Fact]
    public void The_promote_dialog_lists_what_changes() => WpfThread.Run(() =>
    {
        PromotePreview preview = new("node:0123456789", "garage", true, [new FileChange("song.amplet", "changed"), new FileChange("extra.amplet", "added")]);
        Assert.True(Ask(owner => Task.FromResult(new PromoteDialog(preview).Ask(owner)), window =>
        {
            string shown = string.Join("\n", All<TextBlock>(window).Select(t => t.Text));
            Assert.Contains("• song.amplet: changed", shown);
            Assert.Contains("• extra.amplet: added", shown);
            Assert.Contains("01234567", shown);
            Assert.Contains("not in a checkpoint yet", shown);
            Assert.DoesNotContain("Not saved", shown);   // said only when there is something
            Picture(window, "promote");
            Invoke(Named<Button>(window, "Make garage the main branch"));
        }));
        Assert.Equal(["garage and studio hold the same files."], PromoteDialog.Lines(preview with { Changes = [] }));
        Assert.Empty(PromoteDialog.Lost(preview));
        Ask(owner => Task.FromResult(new PromoteDialog(preview with { OnlyOnStudio = ["Better snare"], Unsaved = ["song.amplet"] }).Ask(owner)), window =>
        {
            Assert.Contains("• Better snare", All<TextBlock>(window).Select(t => t.Text));
            Assert.Contains(All<TextBlock>(window), t => t.Text.Contains("Not saved, so not included: song.amplet.", StringComparison.Ordinal));
            Assert.True(Named<Button>(window, "Cancel").IsDefault);   // Enter does not take the work out of the song
            Assert.False(Named<Button>(window, "Make garage the main branch").IsDefault);
            Picture(window, "promote-lost");
            Invoke(Named<Button>(window, "Cancel"));
        });
        Assert.Contains("• saved changes that are not in a checkpoint yet", PromoteDialog.Lost(preview with { Current = "studio" }));
    });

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
