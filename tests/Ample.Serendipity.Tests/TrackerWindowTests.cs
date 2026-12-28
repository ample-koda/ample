using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Ample.Engine.Tracker;
using Ample.Serendipity.Tracker;
using Ample.Testing;
using static Ample.Serendipity.Tests.MainWindowRig;

namespace Ample.Serendipity.Tests;

/// <summary>Trackers in the real main window: modules that are dropped on it, and the questions for Koda in the menu of a pattern.</summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class TrackerWindowTests
{
    private static ContextMenu? opened;   // the menu that opened last: the view keeps it to itself

    static TrackerWindowTests() =>
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((sender, _) => opened = (ContextMenu)sender));

    [Theory]
    [InlineData("board")]
    [InlineData("arrangement")]
    [InlineData("window")]
    public void A_module_that_is_dropped_asks_once_and_comes_in_as_one_step(string place) => Check(rig =>
    {
        string before = rig.Song.Text;
        List<string> asked = [];
        rig.Window.TrackerImportAnswer = (file, facts, song) =>
        {
            asked.Add($"{file} {facts.Format} {song}");
            return new TrackerImportChoice(new TrackerImportOptions(TrackerImportMode.Edit), false, false);
        };

        Drop(Target(rig, place), Module("it"));
        WpfThread.PumpUntil(() => rig.Song.Text != before, 0);

        Assert.Equal(["tune.it IT song.amplet"], asked);
        string after = rig.Song.Text;
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(after, @"(?m)^tracker "));
        Assert.Single(Directory.GetFiles(rig.File(string.Empty), "*.ampletracker", SearchOption.AllDirectories));
        rig.Song.Undo();
        Assert.Equal(before, rig.Song.Text);
    });

    [Fact]
    public void Two_modules_and_a_cancelled_one_are_asked_one_after_the_other() => Check(rig =>
    {
        List<string> asked = [];
        rig.Window.TrackerImportAnswer = (file, _, _) =>
        {
            asked.Add(file);
            return file == "tune.xm" ? null : new TrackerImportChoice(new TrackerImportOptions(), false, false);
        };

        Drop(rig.Window, Module("mod"), Module("xm"), Module("s3m"));
        WpfThread.PumpUntil(() => System.Text.RegularExpressions.Regex.Matches(rig.Song.Text, @"(?m)^tracker ").Count == 2, 0);

        Assert.Equal(["tune.mod", "tune.xm", "tune.s3m"], asked);
        Assert.Empty(Directory.GetFiles(rig.File(string.Empty), "*.xm", SearchOption.AllDirectories));
    });

    [Fact]
    public void Koda_in_the_menu_is_asked_about_the_place_of_the_cursor() => Check(rig =>
    {
        rig.Window.TrackerImportAnswer = (_, _, _) => new TrackerImportChoice(new TrackerImportOptions(TrackerImportMode.Edit, Inline: true), false, false);
        Do(rig.Window.ImportFilesAsync([Module("it")]));
        string name = System.Text.RegularExpressions.Regex.Match(rig.Song.Text, @"(?m)^tracker (\S+)").Groups[1].Value;
        FakeAssistant assistant = new();
        rig.Song.OpenTracker(name);
        TrackerView view = rig.Song.TrackerOf(name)!;
        SynchronizationContext? context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());   // as in the Studio
        try
        {
            WpfThread.PumpUntil(() => view.Controller.Module is not null, 0);
            view.Controller.Set(g => g with { Row = 4, Channel = 2 });
            foreach (TrackerKodaPhrase phrase in TrackerKoda.Phrases)
            {
                rig.Window.KodaHelper.Backend = assistant;
                ContextMenu menu = Menu(view);
                MenuItem koda = menu.Items.OfType<MenuItem>().Single(i => "Koda".Equals(i.Header));
                MenuItem item = koda.Items.OfType<MenuItem>().Single(i => Words(i.Header) == phrase.Label);
                Assert.True(item.IsEnabled);
                int before = assistant.Requests.Count;
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                menu.IsOpen = false;
                WpfThread.PumpUntil(() => assistant.Requests.Count > before && !rig.Window.KodaHelper.Busy, 0);   // one question at a time
                AssistantRequest request = assistant.Requests[^1];
                Assert.StartsWith(phrase.Label, request.Prompt);
                Assert.Contains($"the tracker block `{name}` in ./project/song.amplet", request.Prompt, StringComparison.Ordinal);
                Assert.Equal(phrase.Changes ? "do" : "explain", request.Kind);
            }

            Assert.Contains("the effect in row 4, channel 2 of pattern 0", assistant.Requests[0].Prompt, StringComparison.Ordinal);
            Assert.Contains("pattern 0, rows 0 to ", assistant.Requests[1].Prompt, StringComparison.Ordinal);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(context);
            Window.GetWindow(view)!.Close();
        }
    });

    private static string Words(object? header) => header as string ?? string.Concat(TrackerStudioRig.All<TextBlock>((DependencyObject)header!).Select(t => t.Text));

    private static ContextMenu Menu(TrackerView view)
    {
        opened = null;
        TrackerStudioRig.Named<Button>(view, "Pattern…").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        WpfThread.PumpUntil(() => opened is not null, 0);
        return opened!;
    }

    private static string Module(string kind) => Path.Combine(RepoRoot.Folder, "demo-projects", "tracker-five-formats", "trackers", "tune." + kind);

    private static UIElement Target(MainWindowRig rig, string place) => place switch
    {
        "board" => TrackerStudioRig.All<BlockGraphView>(rig.Song).First(),
        "arrangement" => TrackerStudioRig.All<TimelineView>(rig.Song).First(),
        _ => rig.Window,
    };

    // as Windows does it: the event goes down first, and up only when nobody took it. WPF has no public way to make its arguments
    private static void Drop(UIElement target, params string[] files)
    {
        DataObject data = new(DataFormats.FileDrop, files);
        ConstructorInfo make = typeof(DragEventArgs).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        DragEventArgs e = (DragEventArgs)make.Invoke([data, DragDropKeyStates.None, DragDropEffects.Copy, target, new Point(5, 5)]);
        e.RoutedEvent = DragDrop.PreviewDropEvent;
        target.RaiseEvent(e);
        if (e.Handled) return;
        e.RoutedEvent = DragDrop.DropEvent;
        target.RaiseEvent(e);
    }

    // takes every question and answers none: nothing leaves the test
    private sealed class FakeAssistant : IAssistantBackend
    {
        public List<AssistantRequest> Requests { get; } = [];

        public string Id => "fake";

        public string Title => "Fake";

        public Task<AssistantStatus> StatusAsync(CancellationToken cancellationToken) => throw new AssistantException("fake");

        public Task<AssistantTask> StartAsync(AssistantRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            throw new AssistantException("fake");
        }

        public Task<AssistantTask> GetAsync(string id, long since, CancellationToken cancellationToken) => throw new AssistantException("fake");

        public Task<AssistantTask> MessageAsync(
            string id, string text, CancellationToken cancellationToken, IReadOnlyList<AssistantEditor>? editors = null, AssistantSaid? said = null) => throw new AssistantException("fake");

        public Task<AssistantTask> AnswerAsync(string id, string approval, string decision, CancellationToken cancellationToken) => throw new AssistantException("fake");

        public Task<AssistantTask> StopAsync(string id, CancellationToken cancellationToken) => throw new AssistantException("fake");

        public Task<AssistantAccepted> AcceptAsync(
            string id, IReadOnlyList<AssistantChange> shown, CancellationToken cancellationToken, IReadOnlyList<AssistantEditor>? editors = null) => throw new AssistantException("fake");

        public Task<AssistantTask> RejectAsync(string id, CancellationToken cancellationToken) => throw new AssistantException("fake");
    }
}
