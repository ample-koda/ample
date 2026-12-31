using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Serendipity;
using Ample.Testing;

namespace Ample.Storage.Tests;

/// <summary>The rules of source control in the window of Serendipity, without a window: which commands are offered, what is listed as changed, and what the status bar says.</summary>
public sealed class SourceControlModelTests
{
    private static readonly SourceControlState Off = SourceControlState.Off();
    private static readonly SourceControlState On = new(SourceControlProviders.Shipped.All[0], true, null, false);
    private static readonly SourceControlState Server = SourceControlState.Off(SourceControlProviders.OnServerText, canTurnOn: false);
    private static readonly SourceControlState Plain = new(new PlainSystem(), true, null, false);

    private static readonly string[] Everything =
    [
        "branches", "history-graph", "compare", "checkpoint", "new-branch", "tag-here", "promote", "clean-history", "look-only", "exit-preview", "source-control-off",
    ];

    [Fact]
    public void Off_offers_only_turning_it_on_and_on_offers_the_rest()
    {
        Assert.All(Everything, id => Assert.True(SourceControlModel.Owns(id), id));
        Assert.All(Everything, id => Assert.False(SourceControlModel.Offers(id, Off), id));
        Assert.All(Everything, id => Assert.False(SourceControlModel.Offers(id, null), id));
        Assert.All(Everything, id => Assert.True(SourceControlModel.Offers(id, On), id));
        Assert.True(SourceControlModel.Offers("source-control-on", Off));
        Assert.False(SourceControlModel.Offers("source-control-on", On));
        Assert.True(SourceControlModel.Offers("source-control", Off));   // the panel says that it is off
        Assert.All(["save-all", "redux", "history", null], id => Assert.True(SourceControlModel.Offers(id, Off)));   // no source control: always there
    }

    [Fact]
    public void A_system_offers_only_what_it_has()
    {
        string[] missing = ["tag-here", "promote", "clean-history", "look-only", "exit-preview"];
        Assert.All(missing, id => Assert.False(SourceControlModel.Offers(id, Plain), id));
        Assert.All(Everything.Except(missing), id => Assert.True(SourceControlModel.Offers(id, Plain), id));
    }

    [Fact]
    public void Open_files_that_are_not_saved_are_listed_with_what_differs_on_the_disk()
    {
        IReadOnlyList<ChangeRow> rows = SourceControlModel.Rows(
            [new("song.amplet", WorkingChangeKind.Modified), new("new.txt", WorkingChangeKind.Added), new("gone.txt", WorkingChangeKind.Deleted)],
            ["Song.amplet", "a.txt"]);
        Assert.Equal(
            ["a.txt, not saved yet", "gone.txt, removed", "new.txt, added", "song.amplet, changed, not saved yet"], rows.Select(r => r.Title));
        Assert.Equal(["M", "D", "A", "M"], rows.Select(r => r.Letter));
        Assert.Equal([true, true, false, true], rows.Select(r => r.HasOlder));
    }

    [Fact]
    public void A_file_that_was_just_saved_is_listed_until_the_disk_is_read()
    {
        IReadOnlyList<ChangeRow> rows = SourceControlModel.Rows([new("notes.txt", WorkingChangeKind.Modified)], ["a.txt"], ["song.amplet", "Notes.txt", "a.txt"]);
        Assert.Equal(["a.txt, not saved yet", "notes.txt, changed", "song.amplet, changed"], rows.Select(r => r.Title));   // each once
    }

    [Fact]
    public void The_status_bar_says_the_branch_and_the_number_of_changes()
    {
        Assert.Null(SourceControlModel.Item(null, null));
        Assert.Null(SourceControlModel.Item(Server, null));
        Assert.Equal("Add to source control", SourceControlModel.Item(Off, null)!.Text);
        Assert.Equal("Source control", SourceControlModel.Item(On, null)!.Text);
        Assert.Equal("garage", SourceControlModel.Item(On, Facts())!.Text);
        Assert.Contains("no changes", SourceControlModel.Item(On, Facts())!.Tip);
        Assert.Equal("garage  •  2", SourceControlModel.Item(On, Facts("a", "b"))!.Text);
        Assert.Contains("1 changed file.", SourceControlModel.Item(On, Facts("a"))!.Tip);
    }

    [Fact]
    public void A_checkpoint_needs_a_change_and_a_name()
    {
        Assert.NotNull(SourceControlModel.WhyNoCheckpoint(null, "x"));
        Assert.Contains("no changes", SourceControlModel.WhyNoCheckpoint(Facts(), "x"));
        Assert.Contains("Write", SourceControlModel.WhyNoCheckpoint(Facts("a"), "  \n"));
        Assert.Null(SourceControlModel.WhyNoCheckpoint(Facts("a"), "x"));
    }

    [Fact]
    public void The_latest_revisions_run_back_from_the_tip_over_the_branch_it_came_from()
    {
        OutlineNode[] nodes = [.. Enumerable.Range(0, 9).Select(i => new OutlineNode("n" + i, i == 0 ? null : "n" + (i - 1), "m" + i, "2026-12-22T10:00:00Z", "checkpoint", 1))];
        HistoryModel model = new(new("garage", [new("studio", "n4", false), new("garage", "n8", false)], [], nodes));
        Assert.Equal(["n8", "n7", "n6", "n5", "n4", "n3"], SourceControlModel.Latest(model, "garage").Select(n => n.NodeId));
        Assert.Equal(["n4", "n3", "n2", "n1", "n0"], SourceControlModel.Latest(model, "studio").Select(n => n.NodeId));
        Assert.Empty(SourceControlModel.Latest(model, "nowhere"));
        Assert.Empty(SourceControlModel.Latest(null, "garage"));
    }

    [Fact]
    public void Facts_are_the_same_only_when_everything_shown_is_the_same()
    {
        SourceControlFacts one = Facts("a");
        Assert.True(one.SameAs(Facts("a")));
        Assert.False(one.SameAs(null));
        Assert.False(one.SameAs(Facts("a", "b")));
        Assert.False(one.SameAs(one with { Branch = "studio" }));
        Assert.False(one.SameAs(one with { Branches = ["garage", "idea"] }));
        Assert.False(one.SameAs(one with { Problem = "no" }));
        Assert.False(one.SameAs(one with { Features = SourceControlFeatures.Tags }));
        Assert.False(one.SameAs(one with { Changes = [one.Changes[0] with { Unsaved = true }] }));
        Assert.False(one.SameAs(one with { Latest = [new OutlineNode("n", null, "m", "", "checkpoint", 1)] }));
    }

    [Fact]
    public void The_hint_comes_until_it_is_kept_away_per_project_and_the_list_has_a_limit()
    {
        SourceControlHintSettings hint = new();
        string folder = Path.Combine(Path.GetTempPath(), "one");
        Assert.False(hint.IsAway(folder));
        Assert.False(hint.IsAway(folder));   // seeing it changes nothing
        Assert.True(hint.KeepAway(folder));
        Assert.True(hint.IsAway(folder + Path.DirectorySeparatorChar));
        Assert.False(hint.KeepAway(folder + Path.DirectorySeparatorChar));
        Assert.Single(hint.Away);
        Assert.False(hint.IsAway(folder + "2"));
        hint.Away = [.. Enumerable.Range(0, 700).Select(i => "p" + i), " "];
        hint.Normalize();
        Assert.Equal(500, hint.Away.Count);
        Assert.Equal("p699", hint.Away[^1]);   // the newest stay
        hint.Away = null!;
        hint.Normalize();
        Assert.Empty(hint.Away);
    }

    // Pins: "Turn Flux on to use it" was said of a system that is not AMPLE Flux (review of #3672, point 1)
    [Fact]
    public void What_is_said_of_a_system_that_is_not_AMPLEs_own_never_names_Flux()
    {
        PlainSystem plain = new();
        SourceControlProviders systems = new([new AmpleSourceControl(), plain]);
        SourceControlProject project = new(new PhysicalFileSystem(), new FakeClock(new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero)), Path.GetTempPath(),
            _ => Task.FromResult<IDisposable>(new MemoryStream()), () => null, OnServer: false);
        SourceControlState notHere = systems.StateOf(new SourceControlChoice("plain", true), project);
        Assert.Equal("This project uses Plain. Turn source control on to use it on this computer too.", notHere.Reason);
        SourceControlState on = systems.StateOf(new SourceControlChoice("plain", true, Confirmed: "plain"), project);
        Assert.True(on.IsOn);
        SourceControlState unknown = systems.StateOf(new SourceControlChoice("gone", true), project);
        string?[] said =
        [
            notHere.Reason, unknown.Reason, SourceControlProviders.OnServerText,
            .. new[] { SourceControlModel.Item(notHere, null), SourceControlModel.Item(on, null), SourceControlModel.Item(on, Facts("a.amplet")) }
                .SelectMany(i => new[] { i?.Text, i?.Tip }),
        ];
        Assert.All(said, text => Assert.DoesNotContain("Flux", text ?? string.Empty, StringComparison.OrdinalIgnoreCase));
        Assert.Equal("AMPLE Flux", new AmpleSourceControl().Name);   // the one place where the name is the system
    }

    private static SourceControlFacts Facts(params string[] changed) => new(
        "garage", ["garage", "studio"], [.. changed.Select(p => new ChangeRow(p, WorkingChangeKind.Modified, false))], [], SourceControlFeatures.None);

    // another system: it can keep some of the files, and has no tags, promote, clean-up or look only
    private sealed class PlainSystem : ISourceControlProvider
    {
        public string Id => "plain";

        public string Name => "Plain";

        public string Description => "A second system.";

        public SourceControlFeatures Features => SourceControlFeatures.PartialCommit;

        public string? Unavailable(SourceControlProject project) => null;

        public Task<SourceControlPlan> PlanSetupAsync(SourceControlProject project, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task SetUpAsync(SourceControlProject project, string firstCheckpoint, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public ISourceControl Open(SourceControlProject project) => throw new NotSupportedException();
    }
}
