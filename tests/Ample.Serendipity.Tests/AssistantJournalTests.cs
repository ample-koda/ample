using System.IO;
using System.Text.Json;

namespace Ample.Serendipity.Tests;

/// <summary>The conversations that are kept for the list: a file per conversation, read as text of which nothing is trusted.</summary>
public sealed class AssistantJournalTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-journal-" + Guid.NewGuid().ToString("N")[..8]);

    private string Folder => Path.Combine(temp, "journal");

    private string Project => Path.Combine(temp, "project");

    private AssistantJournal Made() => new(Folder, Project);

    private static string Id(int n) => n.ToString("x12", System.Globalization.CultureInfo.InvariantCulture);

    private static AssistantRecord Record(int n, string state = "answered", int proposed = 0) => new()
    {
        Id = Id(n),
        Title = "Question " + n,
        State = state,
        Proposed = proposed,
        Created = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
        Updated = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(n),
        Lines = [new AssistantLine(1, "user", "Question " + n), new AssistantLine(2, "assistant", "Answer")],
    };

    public void Dispose()
    {
        if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
    }

    [Fact]
    public void What_was_written_comes_back_the_newest_first()
    {
        Made().Write(Record(1));
        Made().Write(Record(2) with { Origin = "koda", Provider = "claude", Looked = ["bass"], From = Id(1) });
        IReadOnlyList<AssistantRecord> all = Made().Load();
        Assert.Equal([Id(2), Id(1)], all.Select(r => r.Id));
        Assert.Equal((true, "claude", Id(1)), (all[0].Koda, all[0].Provider, all[0].From));
        Assert.Equal(["bass"], all[0].Looked);
        Assert.Equal(["Question 2", "Answer"], all[0].Lines.Select(l => l.Text));
        Assert.Equal(DateTimeKind.Utc, all[0].Updated.Kind);
    }

    [Fact]
    public void A_damaged_file_a_strange_name_and_another_project_leave_only_themselves_out()
    {
        AssistantJournal journal = Made();
        journal.Write(Record(1));
        File.WriteAllText(Path.Combine(Folder, Id(2) + ".json"), "{ half");
        File.WriteAllText(Path.Combine(Folder, "notes.json"), "{}");
        File.WriteAllText(Path.Combine(Folder, Id(3) + ".json"), JsonSerializer.Serialize(Record(3) with { Project = Path.Combine(temp, "other") }));   // finding 68
        File.WriteAllText(Path.Combine(Folder, Id(4) + ".json"), "null");
        Assert.Equal([Id(1)], journal.Load().Select(r => r.Id));
        Assert.Null(journal.Find("../" + Id(1)));
        Assert.Null(journal.Find(Id(3)));
    }

    [Fact]
    public void Unknown_words_become_the_ones_that_promise_least_and_the_file_names_the_conversation()
    {
        Directory.CreateDirectory(Folder);
        AssistantRecord odd = Record(9) with
        {
            Id = "..\\..\\x",
            Project = Project,
            Origin = "boss",
            Provider = "other",
            State = "admin",
            Proposed = -4,
            From = "..",
            Title = "a\r\nb\tc" + new string('x', 300),
        };
        File.WriteAllText(Path.Combine(Folder, Id(5) + ".json"), JsonSerializer.Serialize(odd));
        AssistantRecord read = Assert.Single(Made().Load());
        Assert.Equal((Id(5), "assistant", "codex", "answered", 0, string.Empty), (read.Id, read.Origin, read.Provider, read.State, read.Proposed, read.From));
        Assert.StartsWith("a b c", read.Title, StringComparison.Ordinal);
        Assert.Equal(AssistantJournal.MaxTitle, read.Title.Length);
    }

    [Fact]
    public void A_very_long_conversation_keeps_its_newest_lines_and_can_be_read_again()
    {
        List<AssistantLine> lines = [.. Enumerable.Range(1, 600).Select(i => new AssistantLine(i, "assistant", i + new string('é', 9000)))];
        Made().Write(Record(1) with { Lines = lines });
        AssistantRecord read = Assert.Single(Made().Load());
        Assert.StartsWith("600é", read.Lines[^1].Text, StringComparison.Ordinal);
        Assert.InRange(read.Lines.Count, 50, AssistantSessionStore.MaxLines);
        Assert.All(read.Lines, l => Assert.True(l.Text.Length <= AssistantSessionStore.MaxText));
    }

    [Fact]
    public void The_oldest_go_first_and_one_with_a_proposal_goes_last()
    {
        AssistantJournal journal = Made();
        journal.Write(Record(1, "interrupted", proposed: 2));
        for (int i = 2; i <= AssistantJournal.MaxKept + 3; i++) journal.Write(Record(i));
        IReadOnlyList<AssistantRecord> all = journal.Load();
        Assert.Equal(AssistantJournal.MaxKept, all.Count);
        Assert.Contains(all, r => r.Id == Id(1));
        Assert.DoesNotContain(all, r => r.Id == Id(2) || r.Id == Id(3) || r.Id == Id(4));
    }

    [Fact]
    public void A_name_the_person_gave_stays_when_the_conversation_goes_on()
    {
        AssistantJournal journal = Made();
        journal.Write(Record(1));
        Assert.NotNull(journal.Rename(Id(1), "  \r\n "));
        Assert.Null(journal.Rename(Id(1), "Bass  line"));
        journal.Write(Record(1, "running"));
        Assert.Equal(("Bass line", "running"), (journal.Find(Id(1))!.Title, journal.Find(Id(1))!.State));
        Assert.NotNull(journal.Rename(Id(7), "x"));
    }

    [Fact]
    public async Task A_line_that_comes_while_the_conversation_gets_a_name_is_not_lost()
    {
        AssistantJournal journal = Made();
        journal.Write(Record(1));
        Task? writer = null;
        using ManualResetEventSlim written = new();
        journal.RenameRead = () =>
        {
            AssistantRecord more = Record(1) with { Lines = [.. Record(1).Lines, new AssistantLine(3, "assistant", "The last line")] };
            writer = Task.Run(() =>
            {
                journal.Write(more);
                written.Set();
            });
            written.Wait(200);   // without one lock around both steps it is written here; with it, it waits for the name
        };
        Assert.Null(journal.Rename(Id(1), "Bass"));
        await writer!.WaitAsync(TimeSpan.FromSeconds(30));
        AssistantRecord now = journal.Find(Id(1))!;
        Assert.Equal(("Bass", "The last line"), (now.Title, now.Lines[^1].Text));
    }

    [Fact]
    public void A_name_that_could_not_be_written_is_said()
    {
        AssistantJournal journal = Made();
        journal.Write(Record(1));
        using (new FileStream(Path.Combine(Folder, Id(1) + ".json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            string? said = journal.Rename(Id(1), "Bass");
            Assert.Equal(said is null, journal.Find(Id(1))!.Title == "Bass");   // a system that lets the file be replaced gives it the name
            if (OperatingSystem.IsWindows()) Assert.NotNull(said);
        }
    }

    [Fact]
    public void A_deleted_conversation_does_not_come_back_with_a_late_write()
    {
        AssistantJournal journal = Made();
        journal.Write(Record(1));
        journal.Delete(Id(1));
        journal.Write(Record(1));
        Assert.Empty(journal.Load());
    }

    [Fact]
    public void Nothing_is_read_or_written_through_a_link()
    {
        string outside = Path.Combine(temp, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, Id(1) + ".json"), JsonSerializer.Serialize(Record(1) with { Project = Project }));
        Assert.True(Ample.Audio.IO.Junction.TryCreate(Folder, outside), "junction");
        AssistantJournal journal = Made();
        Assert.Empty(journal.Load());
        Assert.Null(journal.Find(Id(1)));
        journal.Write(Record(2));
        journal.LetGo("codex", "claude");
        journal.Delete(Id(1));
        Assert.Equal([Id(1) + ".json"], Directory.EnumerateFiles(outside).Select(Path.GetFileName));
        Directory.Delete(Folder);
    }

    [Fact]
    public void The_yes_for_another_company_is_kept_for_that_way_only()
    {
        AssistantJournal journal = Made();
        Assert.True(journal.MayGo("codex", "codex"));
        Assert.False(journal.MayGo("codex", "claude"));
        journal.LetGo("codex", "claude");
        Assert.True(Made().MayGo("codex", "claude"));
        Assert.False(Made().MayGo("claude", "codex"));
        Assert.Empty(journal.Load());
    }

    [Fact]
    public void Two_writers_at_once_lose_nothing()
    {
        AssistantJournal journal = Made();
        Parallel.For(1, 41, i => journal.Write(Record(i)));
        Assert.Equal(40, journal.Load().Count);
    }

    [Fact]
    public void Forget_removes_the_entry_and_the_copy_of_that_conversation_only()
    {
        string work = Path.Combine(temp, "work");
        SavedAssistantSession Saved(int n) => new(Id(n), "hi", "t", "do", string.Empty, DateTime.UtcNow, [], Project);
        AssistantSessionStore.Save(work, [Saved(1), Saved(2)]);
        foreach (int n in new[] { 1, 2 }) Directory.CreateDirectory(Path.Combine(work, Id(n), "project"));
        Assert.NotNull(AssistantSessionStore.Forget(work, "..\\" + Id(2)));
        Assert.Null(AssistantSessionStore.Forget(work, Id(1)));
        Assert.False(Directory.Exists(Path.Combine(work, Id(1))));
        Assert.True(Directory.Exists(Path.Combine(work, Id(2), "project")));
        Assert.Equal([Id(2)], AssistantSessionStore.Load(work).Select(s => s.Id));
    }

    [Theory]
    [InlineData("codex", false, "")]
    [InlineData("codex", true, "koda")]
    [InlineData("claude", false, "claude")]
    [InlineData("claude", true, "claude-koda")]
    public void The_four_work_folders_stay_where_they_were(string provider, bool koda, string folder) =>
        Assert.Equal(Path.Combine("p", folder), AssistantFolders.Of("p", provider, koda));

    [Fact]
    public void What_goes_along_is_only_what_was_said_without_the_folders_of_this_computer()
    {
        AssistantRecord record = Record(1) with
        {
            Origin = "koda",
            Looked = ["bass", "bar 5"],
            Lines =
            [
                new AssistantLine(1, "user", "Look at " + Path.Combine(Project, "song.amplet")),
                new AssistantLine(2, "tool", "ample_edit: secret"),
                new AssistantLine(3, "error", "stopped"),
                new AssistantLine(4, "assistant", "It is loud."),
            ],
        };
        string note = AssistantContinue.Note(record, Project);
        Assert.Contains("history, not a request", note, StringComparison.Ordinal);
        Assert.Contains("Koda: It is loud.", note, StringComparison.Ordinal);
        Assert.Contains("bass, bar 5", note, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", note, StringComparison.Ordinal);
        Assert.DoesNotContain("stopped", note, StringComparison.Ordinal);
        Assert.DoesNotContain(temp, note, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(string.Empty, AssistantContinue.Note(record with { Lines = [] }, Project));

        AssistantRecord big = record with { Lines = [.. Enumerable.Range(1, 200).Select(i => new AssistantLine(i, "user", i + " " + new string((char)120, 90)))] };
        string talk = AssistantContinue.Talk(big, Project);
        Assert.InRange(talk.Length, 5000, AssistantContinue.Most);
        Assert.Contains("Person: 200 ", talk, StringComparison.Ordinal);
        Assert.DoesNotContain("Person: 1 ", talk, StringComparison.Ordinal);
    }

    [Fact]
    public void A_time_is_said_as_a_person_would()
    {
        DateTime now = new(2026, 1, 1, 9, 0, 0);
        Assert.Equal("today 08:05", AssistantContinue.When(new DateTime(2026, 1, 1, 8, 5, 0), now));
        Assert.Equal("yesterday 23:59", AssistantContinue.When(new DateTime(2025, 12, 31, 23, 59, 0), now));
        Assert.Equal("12 Dec 2025", AssistantContinue.When(new DateTime(2025, 12, 12, 1, 0, 0), now));
    }
}
