using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ample.Serendipity.Tests;

/// <summary>The list of conversations in the Assistant panel, with a stand-in for the assistant: what a row opens, what goes on, and what is never lost.</summary>
public sealed class AssistantPanelListTests : IDisposable
{
    private const string Mine = "aaaaaaaaaaaa", Kodas = "bbbbbbbbbbbb", Old = "cccccccccccc", Claudes = "dddddddddddd";
    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-panel-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly List<string> asked = [];
    private readonly List<string> dropped = [];
    private readonly List<string> shownInKoda = [];
    private readonly List<string> forgotten = [];
    private readonly List<string> continued = [];
    private bool yes = true;

    public void Dispose()
    {
        if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
    }

    private static void OnTheWindow(Action check) => WpfThread.Run(() =>
    {
        SynchronizationContext? before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        try { check(); }
        finally { SynchronizationContext.SetSynchronizationContext(before); }
    });

    private static void Wait(Task task)
    {
        WpfThread.PumpUntil(() => task.IsCompleted, leastMs: 0);
        task.GetAwaiter().GetResult();
    }

    private static AssistantRecord Record(string id, string title, int minutes, string origin = "assistant", string provider = "codex", string state = "answered", int proposed = 0) => new()
    {
        Id = id,
        Title = title,
        Origin = origin,
        Provider = provider,
        State = state,
        Proposed = proposed,
        Updated = DateTime.UtcNow.AddMinutes(-minutes),
        Lines = [new AssistantLine(1, "user", title), new AssistantLine(2, "assistant", "The answer to " + title)],
    };

    private (AssistantPanel Panel, Stand Way, AssistantJournal Journal) Made(double width = 900)
    {
        AssistantJournal journal = new(Path.Combine(temp, "journal"), temp);
        journal.Write(Record(Mine, "Slower intro for Agjpqy ÉÅ", 5, state: "interrupted", proposed: 1));
        journal.Write(Record(Kodas, "Is the bass too loud?", 20, origin: "koda", state: "interrupted", proposed: 2) with { Looked = ["bass", "bars 5 to 8"] });
        journal.Write(Record(Old, "What does a send do?", 60 * 30));
        journal.Write(Record(Claudes, "Chords in F minor for the bridge, four bars, with a long title that takes two lines", 60 * 24 * 9, provider: "claude"));
        Stand way = new();
        AssistantPanel panel = new()
        {
            ProjectRoot = temp,
            Backend = way,
            Width = width,
            Height = 560,
            Confirm = (title, text, _) =>
            {
                asked.Add(title + "|" + text);
                return yes;
            },
            Conversations = new AssistantConversationHost
            {
                Journal = journal,
                Koda = () => [new AssistantStanding(Kodas, "interrupted", 0)],
                ShowInKoda = id =>
                {
                    shownInKoda.Add(id);
                    return Task.FromResult<string?>(null);
                },
                DropInKoda = id =>
                {
                    dropped.Add(id);
                    return Task.CompletedTask;
                },
                ContinueInKoda = r =>
                {
                    continued.Add(r.Id);
                    return null;
                },
                Forget = r =>
                {
                    forgotten.Add(r.Id);
                    return null;
                },
            },
        };
        Lay(panel, width);
        Wait(panel.RefreshListAsync());
        Lay(panel, width);
        return (panel, way, journal);
    }

    private static void Lay(FrameworkElement panel, double width, double height = 560)
    {
        panel.Width = width;
        panel.Measure(new Size(width, height));
        panel.Arrange(new Rect(0, 0, width, height));
        panel.UpdateLayout();
    }

    private static IEnumerable<T> Under<T>(DependencyObject at) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(at, i);
            if (child is T found) yield return found;
            foreach (T deeper in Under<T>(child)) yield return deeper;
        }
    }

    private static List<string> Seen(AssistantPanel panel) =>
    [
        .. Under<TextBlock>(panel).Where(Shown).Select(t => t.Text), .. Under<TextBox>(panel).Where(Shown).Select(t => t.Text),
        .. Under<MarkdownBox>(panel).Where(Shown).Select(t => t.Text),
    ];

    private static bool Shown(UIElement e)
    {
        for (DependencyObject? o = e; o is not null; o = VisualTreeHelper.GetParent(o)) if (o is UIElement { Visibility: not Visibility.Visible }) return false;
        return true;
    }

    // the proposal is taken over or thrown away while its sound plays: the button that stops it goes, so the sound stops
    [Fact]
    public void A_sound_never_plays_on_without_a_button_that_stops_it() => OnTheWindow(() =>
    {
        (AssistantPanel panel, Stand way, _) = Made();
        List<string?> heard = [];
        panel.Sound = heard.Add;
        way.Clips = [new AssistantClip("the new bass", "C:/x/1.wav")];
        Wait(panel.ResumeAsync(Mine));
        Lay(panel, 900);
        Button Play() => Under<Button>(panel).Single(b => Shown(b) && AutomationProperties.GetName(b) == "Play: the new bass");
        Play().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal(["C:/x/1.wav"], heard);
        panel.StopSound();   // the Stop of the Studio
        panel.StopSound();
        Assert.Equal(["C:/x/1.wav", null], heard);
        Play().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        way.Clips = null;
        Wait(panel.ResumeAsync(Mine));
        Assert.Equal(["C:/x/1.wav", null, "C:/x/1.wav", null], heard);
        Assert.DoesNotContain(Under<Button>(panel), b => AutomationProperties.GetName(b) == "Play: the new bass");
    });

    [Fact]
    public void A_step_opens_to_what_was_asked_and_what_came_back() => OnTheWindow(() =>
    {
        (AssistantPanel panel, _, AssistantJournal journal) = Made();
        journal.Write(Record(Old, "What does a send do?", 1) with
        {
            Lines =
            [
                new AssistantLine(1, "user", "What does a send do?"),
                new AssistantLine(2, "thinking", "**Looking** at the sends, Agjpqy ÉÅ"),
                new AssistantLine(3, "tool", "ample_block: running") { Step = "s1", Detail = "name: lead\nlines: 20" },
                new AssistantLine(4, "command", "running: \"C:\\pwsh.exe\" -Command \"Get-Content './project/a.amplet'\"") { Step = "s2", Detail = "Get-Content" },
                new AssistantLine(5, "result", "done · 420 ms") { Step = "s1", Detail = "synth lead {\n  gain -3 dB\n}" },
                new AssistantLine(6, "result", "failed") { Step = "s2", Detail = "no such file" },
                new AssistantLine(7, "tool", "ample_check: running"),
                new AssistantLine(8, "assistant", "It goes to the reverb."),
            ],
        });
        Wait(panel.RefreshListAsync());
        Wait(panel.OpenConversationAsync(Old));
        Lay(panel, 900);
        AssistantPanel.StepRow[] steps = [.. Under<AssistantPanel.StepRow>(panel).Where(Shown)];
        Assert.Equal(["ample_block: done · 420 ms", "Get-Content './project/a.amplet': failed", "ample_check"], steps.Select(s => (string)s.Tag));
        Assert.All(steps, s => Assert.False(s.IsOpen));
        foreach (AssistantPanel.StepRow step in steps) Under<Button>(step).Single().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Lay(panel, 900);
        Assert.Equal([true, true, false], steps.Select(s => s.IsOpen));   // a step of before this was kept has nothing to open
        Assert.Equal(["name: lead\nlines: 20", "synth lead {\n  gain -3 dB\n}"], Under<TextBox>(steps[0]).Select(b => b.Text));
        if (Environment.GetEnvironmentVariable("KODA_SHOTS") is { Length: > 0 } folder) foreach (int width in (int[])[290, 900]) Draw(panel, width, Path.Combine(folder, $"steps-{width}.png"));
        Lay(panel, 900);
        steps[0].Open(false);
        Lay(panel, 900);
        Assert.Empty(Under<TextBox>(steps[0]));
    });

    [Fact]
    public void What_was_said_can_be_selected_and_copied() => OnTheWindow(() =>
    {
        (AssistantPanel panel, _, _) = Made();
        Wait(panel.OpenConversationAsync(Old));
        Lay(panel, 900);
        MarkdownBox answer = Under<MarkdownBox>(panel).Single(Shown);
        TextBox question = Under<TextBox>(panel).Single(t => Shown(t) && t.Text == "What does a send do?");
        Assert.True(answer is { IsReadOnly: true, Focusable: true } && question is { IsReadOnly: true, Focusable: true });
        Assert.False(ApplicationCommands.Copy.CanExecute(null, answer));
        answer.SelectAll();
        question.Select(0, 4);
        Assert.Equal("The answer to What does a send do?", answer.Selection.Text.Trim());
        Assert.True(ApplicationCommands.Copy.CanExecute(null, answer) && ApplicationCommands.Copy.CanExecute(null, question));
        Panel lines = (Panel)VisualTreeHelper.GetParent(VisualTreeHelper.GetParent(answer));
        Assert.Equal("What does a send do?\r\n\r\nThe answer to What does a send do?", AssistantPanel.TextOf(lines));
        // the wheel over a line scrolls the conversation: the line leaves it alone
        bool taken = false;
        lines.MouseWheel += (_, _) => taken = true;
        answer.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.MouseWheelEvent });
        Assert.True(taken);
    });

    [Fact]
    public void Every_conversation_is_listed_with_how_it_stands() => OnTheWindow(() =>
    {
        (AssistantPanel panel, _, _) = Made();
        Assert.Equal([Mine, Kodas, Old, Claudes], panel.Rows.Select(r => r.Id));
        List<string> seen = Seen(panel);
        Assert.Contains(seen, t => t.StartsWith("paused · 1 file proposed", StringComparison.Ordinal));
        Assert.Contains(seen, t => t.StartsWith("♪ Is the bass", StringComparison.Ordinal));
        Assert.Contains(seen, t => t.Contains("Claude", StringComparison.Ordinal));
        panel.Filter("koda");
        Assert.Equal([Kodas], panel.Rows.Select(r => r.Id));
        panel.Filter("assistant");
        Assert.Equal(3, panel.Rows.Count);
    });

    [Fact]
    public void A_narrow_panel_has_the_list_on_a_page_of_its_own_and_every_button_whole() => OnTheWindow(() =>
    {
        (AssistantPanel panel, _, _) = Made(290);
        Assert.DoesNotContain(Seen(panel), t => t.StartsWith('♪'));   // closed at first: the conversation has the room
        panel.ShowList(true);
        Lay(panel, 290);
        Assert.Contains(Seen(panel), t => t.StartsWith('♪'));
        foreach (Button button in Under<Button>(panel).Where(Shown))
        {
            Rect box = button.TransformToAncestor(panel).TransformBounds(new Rect(button.RenderSize));
            Assert.True(box.Left >= -0.5 && box.Right <= 290.5, $"{System.Windows.Automation.AutomationProperties.GetName(button)} from {box.Left} to {box.Right}");
        }

        Wait(panel.OpenConversationAsync(Kodas));
        Lay(panel, 290);
        Assert.Equal(Kodas, panel.Reading?.Id);
        Assert.Contains(Seen(panel), t => t.StartsWith("The answer to", StringComparison.Ordinal));
    });

    [Fact]
    public void A_conversation_opens_to_read_and_starts_nothing() => OnTheWindow(() =>
    {
        (AssistantPanel panel, Stand way, _) = Made();
        foreach (string id in new[] { Kodas, Old, Claudes })
        {
            Wait(panel.OpenConversationAsync(id));
            Assert.Equal((id, false), (panel.Reading?.Id, panel.CanWrite));
        }

        Wait(panel.OpenConversationAsync(Mine));
        Assert.True(panel.CanWrite);   // a message goes on with it
        Assert.Empty(way.Calls);
        Assert.Contains("Resume", panel.ReadHead);
    });

    [Fact]
    public void A_draft_of_Koda_is_decided_at_Koda() => OnTheWindow(() =>
    {
        (AssistantPanel panel, Stand way, _) = Made();
        Wait(panel.OpenConversationAsync(Kodas));
        Assert.Contains("Koda's draft is not decided: 2 files.", panel.ReadHead);
        Assert.Contains("Show in Koda", panel.ReadHead);
        Assert.Contains("Drop draft…", panel.MoreMenu().Items.OfType<MenuItem>().Select(i => (string)i.Header));
        Assert.Equal("♪ Is the bass too loud?", panel.TitleShown);
        Assert.DoesNotContain("Resume", panel.ReadHead);
        Assert.Contains("Looked at: bass, bars 5 to 8", panel.ReadHead);
        Wait(panel.ContinueHereAsync(Kodas));
        Assert.NotNull(panel.Reading);   // not before the draft is decided
        Assert.Empty(way.Calls);
    });

    [Fact]
    public void Resume_goes_on_with_the_same_conversation_and_waits_for_a_yes() => OnTheWindow(() =>
    {
        (AssistantPanel panel, Stand way, _) = Made();
        Assert.True(Run(panel.ResumeAsync(Mine)));
        Assert.Equal(["resume " + Mine], way.Calls);
        Assert.Equal(Mine, panel.Current?.Id);
        Assert.Null(panel.Reading);
        Assert.True(panel.CanWrite);
    });

    private static bool Run(Task<bool> task)
    {
        Wait(task);
        return task.Result;
    }

    [Fact]
    public void Opening_another_conversation_lets_the_first_one_rest_and_New_too() => OnTheWindow(() =>
    {
        (AssistantPanel panel, Stand way, AssistantJournal journal) = Made();
        Run(panel.ResumeAsync(Mine));
        way.Standings.Add(new AssistantStanding(Old, "interrupted", 0));
        journal.Write(Record(Old, "What does a send do?", 1, state: "interrupted"));
        Run(panel.ResumeAsync(Old));
        Assert.Equal(["resume " + Mine, "pause " + Mine, "resume " + Old], way.Calls);
        panel.NewConversation();
        WpfThread.PumpUntil(() => way.Calls.Contains("pause " + Old), leastMs: 0);
        Assert.Null(panel.Current);
        Assert.DoesNotContain(way.Calls, c => c.StartsWith("reject", StringComparison.Ordinal) || c.StartsWith("stop", StringComparison.Ordinal));
    });

    [Fact]
    public void Going_on_here_starts_a_new_conversation_that_gets_what_was_said_and_shows_what_was_typed() => OnTheWindow(() =>
    {
        (AssistantPanel panel, Stand way, _) = Made();
        Wait(panel.ContinueHereAsync(Old));
        Assert.Empty(way.Calls);   // nothing is sent before the person asks
        panel.Draft = "And a return?";
        Wait(panel.SendAsync());
        AssistantRequest request = Assert.Single(way.Requests);
        Assert.Equal(("do", "And a return?", Old), (request.Kind, request.Shown, request.Said!.From));
        Assert.StartsWith("And a return?", request.Prompt, StringComparison.Ordinal);
        Assert.Contains("Assistant: The answer to What does a send do?", request.Prompt, StringComparison.Ordinal);
    });

    [Fact]
    public void The_text_of_another_company_goes_along_only_after_a_yes() => OnTheWindow(() =>
    {
        (AssistantPanel panel, Stand way, _) = Made();
        yes = false;
        Wait(panel.ContinueHereAsync(Claudes));
        Assert.Contains("goes to Codex (OpenAI)", Assert.Single(asked), StringComparison.Ordinal);
        panel.Draft = "go";
        Assert.Null(panel.Reading);
        Wait(panel.SendAsync());
        Assert.Null(Assert.Single(way.Requests).Said);   // refused: an ordinary new question, with nothing of Claude in it
        Assert.DoesNotContain("F minor", way.Requests[0].Prompt, StringComparison.Ordinal);
    });

    [Fact]
    public void The_yes_is_asked_once() => OnTheWindow(() =>
    {
        (AssistantPanel panel, _, _) = Made();
        Wait(panel.ContinueHereAsync(Claudes));
        Wait(panel.ContinueHereAsync(Claudes));
        Assert.Single(asked);
        Wait(panel.ContinueWithKodaAsync(Old));
        Assert.Equal([Old], continued);
        Assert.Single(asked);
    });

    [Fact]
    public void Delete_asks_first_names_the_proposal_and_ends_it_where_it_is_held() => OnTheWindow(() =>
    {
        (AssistantPanel panel, Stand way, AssistantJournal journal) = Made();
        yes = false;
        Wait(panel.DeleteAsync(Mine));
        Assert.Contains("Its proposal of 1 file is thrown away.", Assert.Single(asked), StringComparison.Ordinal);
        Assert.Equal((4, 0), (journal.Load().Count, way.Calls.Count));
        yes = true;
        foreach (string id in new[] { Mine, Kodas, Old, Claudes }) Wait(panel.DeleteAsync(id));
        Assert.Equal(["reject " + Mine], way.Calls);
        Assert.Equal([Kodas], dropped);
        Assert.Equal([Claudes], forgotten);
        Assert.Empty(journal.Load());
        Assert.Empty(panel.Rows);
    });

    [Fact]
    public void Rename_gives_the_name_to_the_row_and_refuses_an_empty_one() => OnTheWindow(() =>
    {
        (AssistantPanel panel, _, _) = Made();
        string? refused = null;
        panel.AskName = (now, check) =>
        {
            Assert.Equal("What does a send do?", now);
            refused = check("  ");
            return "Sends";
        };
        Wait(panel.RenameAsync(Old));
        Assert.Equal("Give the conversation a name.", refused);
        Assert.Contains(panel.Rows, r => r.Title == "Sends");
    });

    [Fact]
    public void The_menu_of_a_row_says_why_something_cannot_be_done() => OnTheWindow(() =>
    {
        (AssistantPanel panel, _, _) = Made();
        ContextMenu koda = panel.RowMenu(panel.Rows.Single(r => r.Id == Kodas));
        MenuItem go = koda.Items.OfType<MenuItem>().Single(i => (string)i.Header == "Continue");
        Assert.False(((MenuItem)go.Items[0]).IsEnabled);
        Assert.Contains("Resume", panel.RowMenu(panel.Rows.Single(r => r.Id == Mine)).Items.OfType<MenuItem>().Select(i => (string)i.Header));
        Assert.DoesNotContain("Resume", koda.Items.OfType<MenuItem>().Select(i => (string)i.Header));
    });

    [Fact]
    public void Pictures()
    {
        // test-pattern-ok: this test only makes pictures, when a folder for them is named
        if (Environment.GetEnvironmentVariable("KODA_SHOTS") is not { } folder) return;
        OnTheWindow(() =>
        {
            {
                (AssistantPanel panel, _, _) = Made(1150);   // as it stands under the song
                panel.Height = 240;
                Wait(panel.RefreshStatusAsync());
                Wait(panel.OpenConversationAsync(Kodas));
                Draw(panel, 1150, Path.Combine(folder, "conversations-low-koda.png"), 240);
                Run(panel.ResumeAsync(Mine));
                Draw(panel, 1150, Path.Combine(folder, "conversations-low-open.png"), 240);
            }

            foreach (double width in new[] { 900.0, 290 })
            {
                (AssistantPanel panel, _, _) = Made(width);
                Wait(panel.RefreshStatusAsync());
                Draw(panel, width, Path.Combine(folder, $"conversations-{width}-start.png"));
                panel.ShowList(true);
                Draw(panel, width, Path.Combine(folder, $"conversations-{width}-list.png"));
                foreach ((string id, string name) in new[] { (Kodas, "koda"), (Mine, "paused"), (Claudes, "claude") })
                {
                    Wait(panel.OpenConversationAsync(id));
                    Draw(panel, width, Path.Combine(folder, $"conversations-{width}-{name}.png"));
                }
            }
        });
    }

    private static void Draw(FrameworkElement panel, double width, string file, double height = 560)
    {
        Lay(panel, width, height);
        RenderTargetBitmap picture = new((int)width * 2, (int)height * 2, 192, 192, PixelFormats.Pbgra32);
        picture.Render(panel);
        PngBitmapEncoder png = new();
        png.Frames.Add(BitmapFrame.Create(picture));
        using FileStream stream = File.Create(file);
        png.Save(stream);
    }

    private sealed class Stand : IAssistantBackend, IAssistantSessions
    {
        public IReadOnlyList<AssistantClip>? Clips { get; set; }

        public List<string> Calls { get; } = [];

        public List<AssistantRequest> Requests { get; } = [];

        public List<AssistantStanding> Standings { get; } = [new(Mine, "interrupted", 0)];

        public string Id => "stand";

        public string Title => "Stand-in";

        private AssistantTask Ready(string id, string status = "ready") =>
            new(id, status, "prompt", string.Empty, "summary", string.Empty, true, [], [], [], 0, Clips: status == "rejected" ? null : Clips);

        private Task<AssistantTask> Did(string what, string id, string status)
        {
            lock (Calls) Calls.Add(what + " " + id);
            return Task.FromResult(Ready(id, status));
        }

        public Task<AssistantStatus> StatusAsync(CancellationToken cancellationToken) => Task.FromResult(new AssistantStatus(true, true, "ok", []));

        public Task<AssistantTask> StartAsync(AssistantRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(Ready("eeeeeeeeeeee"));
        }

        public Task<AssistantTask> GetAsync(string id, long since, CancellationToken cancellationToken) => Task.FromResult(Ready(id));

        public Task<AssistantTask> MessageAsync(
            string id, string text, CancellationToken cancellationToken, IReadOnlyList<AssistantEditor>? editors = null, AssistantSaid? said = null) => Did("message", id, "running");

        public Task<AssistantTask> AnswerAsync(string id, string approval, string decision, CancellationToken cancellationToken) => Did("answer", id, "running");

        public Task<AssistantTask> StopAsync(string id, CancellationToken cancellationToken) => Did("stop", id, "cancelled");

        public Task<AssistantAccepted> AcceptAsync(
            string id, IReadOnlyList<AssistantChange> shown, CancellationToken cancellationToken, IReadOnlyList<AssistantEditor>? editors = null) => throw new AssistantException("not asked");

        public Task<AssistantTask> RejectAsync(string id, CancellationToken cancellationToken) => Did("reject", id, "rejected");

        public IReadOnlyList<AssistantTask> Saved() => [];

        public Task<AssistantTask> ResumeAsync(string id, CancellationToken cancellationToken) => Did("resume", id, "ready");

        public Task PauseAsync(string id) => Did("pause", id, "interrupted");

        public IReadOnlyList<AssistantStanding> Standing() => [.. Standings];
    }
}
