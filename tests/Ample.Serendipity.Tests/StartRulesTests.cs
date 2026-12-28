using System.IO;
using Ample.Serendipity.Startup;

namespace Ample.Serendipity.Tests;

/// <summary>The rules of the start without a window: what it shows, how long, what it opens, and which runs have none.</summary>
public sealed class StartRulesTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-start-").FullName;

    private string SettingsFile => Path.Combine(folder, "settings.json");

    public void Dispose() => Directory.Delete(folder, true);

    // ---- the look ----

    [Fact]
    public void Koda_comes_at_one_in_eight_and_never_twice_in_a_row()
    {
        Assert.Equal(StartLook.Koda, StartLooks.Next("letters", 0.1249));
        Assert.Equal(StartLook.Letters, StartLooks.Next("letters", 0.125));
        Assert.Equal(StartLook.Koda, StartLooks.Next(null, 0));
        Assert.Equal(StartLook.Letters, StartLooks.Next("koda", 0));
        Random random = new(7);
        string last = string.Empty;
        int kodas = 0, twice = 0;
        for (int i = 0; i < 8000; i++)
        {
            string now = StartLooks.Name(StartLooks.Next(last, random.NextDouble()));
            if (now == "koda") kodas++;
            if (now == "koda" && last == "koda") twice++;
            last = now;
        }

        Assert.Equal(0, twice);
        Assert.InRange(kodas, 800, 980);   // 1 in 8 of the starts that may: 1 in 9 of all, 889
    }

    [Fact]
    public void A_load_after_the_letters_has_blocks_or_notes_and_never_the_same_three_times()
    {
        Assert.Equal(LoadLook.Blocks, StartLooks.NextLoad(StartLook.Letters, [], 0.49, still: false));
        Assert.Equal(LoadLook.Notes, StartLooks.NextLoad(StartLook.Letters, [], 0.5, still: false));
        Assert.Equal(LoadLook.Blocks, StartLooks.NextLoad(StartLook.Letters, ["blocks"], 0, still: false));
        Assert.Equal(LoadLook.Notes, StartLooks.NextLoad(StartLook.Letters, ["blocks", "blocks"], 0, still: false));
        Assert.Equal(LoadLook.Blocks, StartLooks.NextLoad(StartLook.Letters, ["notes", "notes"], 0.99, still: false));
        Random random = new(11);
        StartSettings kept = new();
        List<LoadLook> seen = [];
        for (int i = 0; i < 4000; i++)
        {
            LoadLook now = StartLooks.NextLoad(StartLook.Letters, kept.LastLoads, random.NextDouble(), still: false);
            kept.NoteLoad(now);
            seen.Add(now);
        }

        Assert.InRange(seen.Count(l => l == LoadLook.Blocks), 1850, 2150);
        Assert.DoesNotContain(Enumerable.Range(2, seen.Count - 2), i => seen[i] == seen[i - 1] && seen[i] == seen[i - 2]);
    }

    [Fact]
    public void A_load_after_Koda_has_the_keys_and_less_movement_gives_the_list()
    {
        Assert.Equal(LoadLook.Keys, StartLooks.NextLoad(StartLook.Koda, ["blocks", "blocks"], 0.1, still: false));
        Assert.Equal(LoadLook.List, StartLooks.NextLoad(StartLook.Koda, [], 0.1, still: true));
        Assert.Equal(LoadLook.List, StartLooks.NextLoad(StartLook.Letters, [], 0.1, still: true));
        StartSettings kept = new() { LastLoads = ["blocks", "blocks"] };
        kept.NoteLoad(LoadLook.Keys);
        Assert.Equal(["blocks", "blocks"], kept.LastLoads);   // Koda's keys do not make the blocks new
    }

    // ---- the word and its moment ----

    [Fact]
    public void The_whole_word_stands_800_ms_from_the_full_E_also_after_a_very_fast_start()
    {
        StartFlow flow = new(StartLook.Letters, still: false);
        flow.Done(StartStep.AudioAndLayout, 10);   // everything was done before the window was there
        flow.LoadStarts(10);
        flow.LoadEnds(20);
        flow.Seen(300);
        Assert.Equal(650, flow.WholeAt());
        Assert.Equal(StartPage.Word, flow.Turn(1449));
        Assert.Equal(StartPage.Over, flow.Turn(1450));   // the project was there: no picture of the load
    }

    [Fact]
    public void After_Koda_it_stands_800_ms_from_the_landing()
    {
        StartFlow flow = new(StartLook.Koda, still: false);
        flow.Seen(0);
        flow.Done(StartStep.AudioAndLayout, 0);
        flow.Ask();
        Assert.Equal((5 * 240) + 100, flow.WholeAt());
        Assert.Equal(StartPage.Word, flow.Turn(2099));
        Assert.Equal(StartPage.Chooser, flow.Turn(2100));
    }

    [Fact]
    public void Without_movement_the_letters_are_there_at_once_and_stand_as_long()
    {
        StartFlow flow = new(StartLook.Letters, still: true);
        flow.Seen(0);
        flow.Done(StartStep.AudioAndLayout, 100);
        flow.Ask();
        Assert.Equal(StartPage.Word, flow.Turn(899));
        Assert.Equal(StartPage.Chooser, flow.Turn(900));
    }

    [Fact]
    public void The_word_waits_for_its_last_step_and_names_the_one_that_runs()
    {
        StartFlow flow = new(StartLook.Letters, still: false);
        flow.Seen(0);
        flow.Ask();
        Assert.Equal("Settings", flow.StepText);
        flow.Done(StartStep.Window, 100);
        Assert.Equal("Audio device and layout", flow.StepText);
        Assert.Equal(StartPage.Word, flow.Turn(60_000));
        flow.Done(StartStep.AudioAndLayout, 60_000);
        Assert.Equal("Ready", flow.StepText);
        Assert.Equal(StartPage.Chooser, flow.Turn(61_150));
    }

    [Fact]
    public void An_error_waits_for_nothing_and_leads_back_to_the_list_or_to_another_try()
    {
        StartFlow flow = new(StartLook.Letters, still: false);
        flow.Seen(0);
        flow.LoadStarts(5);
        flow.LoadFails();
        Assert.Equal(StartPage.Failed, flow.Turn(6));
        flow.Ask();
        Assert.Equal(StartPage.Chooser, flow.Turn(7));
        flow.LoadStarts(8);
        flow.LoadFails();
        Assert.Equal(StartPage.Failed, flow.Turn(9));
        flow.LoadStarts(10);
        Assert.NotEqual(StartPage.Failed, flow.Turn(11));
    }

    [Fact]
    public void A_question_in_front_of_the_word_gives_it_its_moment_again()
    {
        StartFlow flow = new(StartLook.Letters, still: false);
        flow.Seen(0);
        flow.Done(StartStep.AudioAndLayout, 0);
        flow.Ask();
        flow.HoldAgain(5000);
        Assert.Equal(StartPage.Word, flow.Turn(5799));
        Assert.Equal(StartPage.Chooser, flow.Turn(5800));
    }

    // ---- the load ----

    private static StartFlow Choosing(double now)
    {
        StartFlow flow = new(StartLook.Letters, still: false);
        flow.Seen(0);
        flow.Done(StartStep.AudioAndLayout, 0);
        flow.Ask();
        Assert.Equal(StartPage.Chooser, flow.Turn(now));
        return flow;
    }

    [Fact]
    public void A_quick_load_shows_no_picture()
    {
        StartFlow flow = Choosing(5000);
        flow.LoadStarts(10_000);
        Assert.Equal(StartPage.Chooser, flow.Turn(10_399));
        flow.LoadEnds(10_399);
        Assert.Equal(StartPage.Over, flow.Turn(10_399.5));
    }

    [Fact]
    public void A_picture_of_a_load_comes_after_400_ms_and_stays_500_ms()
    {
        StartFlow flow = Choosing(5000);
        flow.LoadStarts(10_000);
        Assert.Equal(StartPage.Loading, flow.Turn(10_400));
        flow.LoadEnds(10_410);
        Assert.Equal(StartPage.Loading, flow.Turn(10_899));
        Assert.Equal(StartPage.Over, flow.Turn(10_900));
    }

    [Fact]
    public void A_load_under_the_word_opens_at_the_step_it_has_reached()
    {
        StartFlow flow = new(StartLook.Letters, still: false);
        flow.Seen(0);
        flow.Done(StartStep.AudioAndLayout, 0);
        flow.LoadStarts(100);
        flow.Load.Reach(LoadStep.Tabs, 3, 4, 900);
        Assert.Equal("Song tabs 3 of 4", flow.StepText);
        Assert.Equal(StartPage.Word, flow.Turn(1149));
        Assert.Equal(StartPage.Loading, flow.Turn(1150));
        Assert.Equal(2, flow.Load.At);
        Assert.Equal("Project folder: done, Project panels: done, Song tabs 3 of 4: now, Song check: to do, Block board: to do", flow.Load.Spoken());
        flow.Load.Reach(LoadStep.Folder, 0, 0, 1200);
        Assert.Equal(2, flow.Load.At);   // never back
    }

    [Fact]
    public void Koda_stands_on_the_key_of_the_step_that_runs()
    {
        double?[] ends = [0, 0, 5000, null, null];
        Assert.Equal(2, KodaPath.OnKeys(4000, 0, ends).X);
        Startup.KodaPlace hop = KodaPath.OnKeys(5120, 0, ends);
        Assert.True(hop.Hops);
        Assert.Equal(2.5, hop.X, 6);
        Assert.Equal(3, KodaPath.OnKeys(6000, 0, ends).X);
        Assert.Equal(760, KodaPath.OnKeys(6000, 0, ends).Waits, 6);
    }

    // ---- the way out ----

    [Fact]
    public void Silence_of_30_seconds_ends_the_start_but_not_while_the_person_chooses()
    {
        StartWatchdog dog = new();
        dog.Sign(1000);
        Assert.False(dog.Due(30_999));
        Assert.True(dog.Due(31_000));
        dog.Rest();
        Assert.False(dog.Due(1e9));
        dog.Sign(1e9);
        Assert.False(dog.Due(1e9 + 29_999));
        Assert.True(dog.Due(1e9 + 30_000));
    }

    // ---- which runs ----

    [Theory]
    [InlineData("", "", (int)SplashPlace.Screen)]
    [InlineData("D:/songs/lead.ampletracker", "", (int)SplashPlace.Screen)]
    [InlineData("--shot x.png", "", (int)SplashPlace.None)]
    [InlineData("--shot x.png", "AMPLE_STUDIO_SPLASH=1", (int)SplashPlace.None)]
    [InlineData("--shot x.png", "AMPLE_STUDIO_SPLASH=aside", (int)SplashPlace.Aside)]
    [InlineData("--selftest a b", "", (int)SplashPlace.None)]
    [InlineData("--mcp a", "AMPLE_STUDIO_SPLASH=aside", (int)SplashPlace.None)]
    [InlineData("--bench a b", "", (int)SplashPlace.None)]
    [InlineData("--bench-ui a b", "", (int)SplashPlace.None)]
    [InlineData("", "AMPLE_STUDIO_PROJECT=x", (int)SplashPlace.None)]
    [InlineData("", "AMPLE_STUDIO_UITEST_LAYOUT=1", (int)SplashPlace.None)]
    [InlineData("", "AMPLE_STUDIO_UITESTS=1", (int)SplashPlace.None)]
    [InlineData("", "AMPLE_STUDIO_PROJECT=x;AMPLE_STUDIO_SPLASH=1", (int)SplashPlace.Screen)]
    public void Only_a_start_of_a_person_has_a_splash(string args, string variables, int place)
    {
        Dictionary<string, string> set = variables.Split(';', StringSplitOptions.RemoveEmptyEntries).ToDictionary(v => v.Split('=')[0], v => v.Split('=')[1]);
        string[] words = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal((SplashPlace)place, StartRun.Of(words, name => set.TryGetValue(name, out string? value) ? value : null));
    }

    // ---- what opens ----

    private static OpeningFacts Facts(bool reopen, string last, string? named = null, bool file = false, bool remembers = true) => new(named, file, remembers, reopen, last, "first");

    [Fact]
    public void The_start_reopens_or_asks_and_never_opens_a_folder_that_is_gone()
    {
        static bool Here(string f) => f == "here";
        Assert.Equal("here", OpeningPlan.Of(Facts(true, "here"), Here).Folder);
        Assert.True(OpeningPlan.Of(Facts(true, "gone"), Here).Asks);
        Assert.True(OpeningPlan.Of(Facts(false, "here"), Here).Asks);
        Assert.Equal("first", OpeningPlan.Of(Facts(true, string.Empty), Here).Folder);
        Assert.Equal("p", OpeningPlan.Of(Facts(false, "here", named: "p", file: true), Here).Folder);
        Assert.Equal("first", OpeningPlan.Of(Facts(false, "here", file: true), Here).Folder);   // a file to open: no question
        Assert.Equal("first", OpeningPlan.Of(Facts(false, "here", remembers: false), Here).Folder);
    }

    [Fact]
    public void A_first_start_gets_the_chooser_and_a_settings_file_of_before_keeps_what_it_had()
    {
        Assert.False(StudioSettings.Load(SettingsFile).Documents.ReopenLast);
        File.WriteAllText(SettingsFile, "{}");
        Assert.True(StudioSettings.Load(SettingsFile).Documents.ReopenLast);
        File.WriteAllText(SettingsFile, "{\"Documents\":{\"ReopenLast\":false}}");
        Assert.False(StudioSettings.Load(SettingsFile).Documents.ReopenLast);
        File.WriteAllText(SettingsFile, "{ damaged");
        Assert.True(StudioSettings.Load(SettingsFile).Documents.ReopenLast);   // a person who was here before
        Assert.True(new StudioSettings().Start.Splash);
    }

    // ---- the recent list ----

    [Fact]
    public void The_dates_stand_beside_the_list_and_the_list_stays_a_list_of_folders()
    {
        string one = Path.Combine(folder, "one"), two = Path.Combine(folder, "two");
        DateTime then = new(2026, 12, 24, 20, 0, 0, DateTimeKind.Utc);
        StudioSettings settings = new();
        settings.AddRecent(one, then);
        settings.AddRecent(two, then.AddDays(1));
        Assert.True(settings.Save(SettingsFile));
        using (System.Text.Json.JsonDocument file = System.Text.Json.JsonDocument.Parse(File.ReadAllText(SettingsFile)))
        {
            Assert.Equal([two, one], file.RootElement.GetProperty("RecentProjects").EnumerateArray().Select(e => e.GetString()!));
        }

        StudioSettings read = StudioSettings.Load(SettingsFile);
        Assert.Equal(then, read.Start.OpenedAt(one.ToUpperInvariant()));
        Assert.Null(read.Start.OpenedAt(Path.Combine(folder, "other")));
        read.RemoveRecent(one);
        Assert.Equal([two], read.Start.Opened.Keys);
        for (int i = 0; i < 15; i++) read.AddRecent(Path.Combine(folder, "p" + i), then);
        Assert.Equal(StudioSettings.MaxRecent, read.Start.Opened.Count);   // no date without its project
    }

    [Fact]
    public void A_bad_date_costs_the_date_only()
    {
        string one = System.Text.Json.JsonSerializer.Serialize(folder);
        string start = "{\"Splash\":false,\"LastLook\":\"x\",\"LastLoads\":[\"y\",\"notes\"],\"Opened\":{" + one + ":\"soon\"}}";
        File.WriteAllText(SettingsFile, "{\"RecentProjects\":[" + one + "],\"Start\":" + start + "}");
        StudioSettings read = StudioSettings.Load(SettingsFile);
        Assert.Equal([folder], read.RecentProjects);
        Assert.False(read.Start.Splash);
        Assert.Empty(read.Start.Opened);
        Assert.Equal(string.Empty, read.Start.LastLook);
        Assert.Equal(["notes"], read.Start.LastLoads);
        Assert.NotNull(read.Problem);
    }

    [Fact]
    public void Two_open_Studios_keep_the_dates_of_both()
    {
        string one = Path.Combine(folder, "one"), two = Path.Combine(folder, "two"), both = Path.Combine(folder, "both");
        DateTime then = new(2026, 12, 24, 20, 0, 0, DateTimeKind.Utc);
        StudioSettings start = new();
        start.AddRecent(both, then);
        start.Save(SettingsFile);
        StudioSettings a = StudioSettings.Load(SettingsFile), b = StudioSettings.Load(SettingsFile);
        a.Start.Opened[both] = then.AddDays(1);
        a.Save(SettingsFile);
        b.Start.LastLook = "koda";
        b.Save(SettingsFile);
        StudioSettings read = StudioSettings.Load(SettingsFile);
        Assert.Equal(then.AddDays(1), read.Start.OpenedAt(both));
        Assert.Equal("koda", read.Start.LastLook);
        Assert.Null(read.Start.OpenedAt(one));
        Assert.Null(read.Start.OpenedAt(two));
    }

    [Fact]
    public void The_date_is_said_in_words()
    {
        DateTime now = new(2026, 12, 27, 9, 0, 0, DateTimeKind.Local);
        string Of(DateTime local) => OpenedText.Of(DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime(), now);
        Assert.Equal("Today", Of(new DateTime(2026, 12, 27, 0, 5, 0)));
        Assert.Equal("Yesterday", Of(new DateTime(2026, 12, 26, 23, 55, 0)));
        Assert.Equal("Monday", Of(new DateTime(2026, 12, 21, 12, 0, 0)));
        Assert.Equal("20 December", Of(new DateTime(2026, 12, 20, 12, 0, 0)));
        Assert.Equal("31 December 2025", Of(new DateTime(2025, 12, 31, 12, 0, 0)));
        Assert.Equal(string.Empty, OpenedText.Of(null, now));
    }

    [Fact]
    public void Only_a_folder_that_is_there_opens_and_only_one_that_is_gone_goes_off_the_list()
    {
        RecentRow here = new("C:\\songs\\Night Drive", "Yesterday"), gone = new("C:\\songs\\Copper Rain", string.Empty);
        ChooserModel model = new([here, gone], reopen: false);
        Assert.Null(model.Opens);   // still looked up
        (here.State, gone.State) = (FolderState.There, FolderState.Gone);
        Assert.Equal(new ProjectChoice(ChoiceKind.Open, here.Folder), model.Opens);
        Assert.False(model.Remove(here));
        model.Choose(5);
        Assert.Same(gone, model.Chosen);
        Assert.Null(model.Opens);
        Assert.StartsWith("Folder not found: ", gone.Line, StringComparison.Ordinal);
        Assert.True(model.Remove(gone));
        Assert.Same(here, model.Chosen);
        Assert.Equal("Night Drive, Yesterday, C:\\songs\\Night Drive", here.Spoken);
    }
}
