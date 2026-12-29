using System.IO;
using System.Text.Json;

namespace Ample.Serendipity.Tests;

/// <summary>The checks that change the workflow of the process (and with it the active key profile) run alone.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WorkflowAlone
{
    /// <summary>The name of the collection.</summary>
    public const string Name = "Workflow (process-wide behaviours and key profile)";
}

/// <summary>The tables of the workflows are the ones the web Studio has.</summary>
public sealed class WorkflowTableTests
{
    private static JsonDocument Shared(string name) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "workflow", name + ".json")));

    [Fact]
    public void The_behaviours_are_the_shared_ones_in_the_same_order()
    {
        using JsonDocument table = Shared("behaviours");
        List<JsonProperty> rows = [.. table.RootElement.GetProperty("behaviours").EnumerateObject()];
        Assert.Equal(rows.Select(r => r.Name), Workflow.Behaviours.Select(b => b.Key));
        foreach ((JsonProperty row, Behaviour here) in rows.Zip(Workflow.Behaviours))
        {
            Assert.Equal(row.Value.GetProperty("values").EnumerateArray().Select(v => v.GetString()), here.Values);
            Assert.Equal(row.Value.GetProperty("ample").GetString(), here.Ample);
            Assert.Equal(row.Value.GetProperty("nectar").GetString(), here.Nectar);
        }
    }

    [Fact]
    public void Every_behaviour_has_words_for_every_value_and_no_word_names_another_program()
    {
        Assert.Equal(Workflow.Behaviours.Select(b => b.Key).Order(StringComparer.Ordinal), WorkflowTexts.Behaviours.Select(t => t.Key).Order(StringComparer.Ordinal));
        foreach (BehaviourText text in WorkflowTexts.Behaviours)
        {
            Behaviour row = Workflow.Behaviours.Single(b => b.Key == text.Key);
            Assert.Equal(row.Values.Order(StringComparer.Ordinal), text.Values.Select(v => v.Value).Order(StringComparer.Ordinal));
            Assert.All(text.Values.Select(v => v.Label).Append(text.Title), w => Assert.DoesNotMatch(@"\bFL\b|Fruity|Ableton|Cubase", w));
        }

        Assert.All(KeyMap.Profiles, p => Assert.DoesNotContain("FL Studio", p.Title, StringComparison.Ordinal));
    }

    [Fact]
    public void The_words_are_the_shared_ones()
    {
        using JsonDocument texts = Shared("texts");
        JsonElement rows = texts.RootElement.GetProperty("behaviours");
        foreach (BehaviourText text in WorkflowTexts.Behaviours)
        {
            JsonElement row = rows.GetProperty(text.Key);
            Assert.Equal(row.GetProperty("title").GetString(), text.Title);
            Assert.All(text.Values, v => Assert.Equal(row.GetProperty("values").GetProperty(v.Value).GetString(), v.Label));
        }

        foreach (JsonProperty row in texts.RootElement.GetProperty("workflows").EnumerateObject())
        {
            Assert.Equal(row.Value.GetProperty("title").GetString(), WorkflowTexts.Title(row.Name));
            Assert.Equal(row.Value.GetProperty("line").GetString(), WorkflowTexts.Line(row.Name));
        }

        Assert.Equal(WorkflowTexts.Note, texts.RootElement.GetProperty("note").GetString());
        Assert.Equal(WorkflowTexts.SettingsNote, texts.RootElement.GetProperty("settingsNote").GetString());
    }
}

/// <summary>What a choice of a workflow does to the settings of a person, and what it leaves alone.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class StudioBehaviourTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-workflow-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        StudioBehaviour.Attach(null);
        KeyMap.ActiveProfile = KeyMap.ProfileVisualStudio;
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    private StudioSettings FromFile(string json)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "settings.json");
        File.WriteAllText(path, json);
        return StudioSettings.Load(path);
    }

    [Fact]
    public void A_person_who_never_chose_has_the_AMPLE_value_of_everything()
    {
        StudioBehaviour.Attach(new StudioSettings());
        Assert.All(Workflow.Behaviours, b => Assert.Equal(b.Ample, StudioBehaviour.Of(b.Key)));
        Assert.Equal(KeyMap.ProfileVisualStudio, KeyMap.ActiveProfile);
    }

    [Fact]
    public void The_key_profile_somebody_has_today_stays_and_the_rest_stays_AMPLE()
    {
        StudioSettings settings = FromFile("{\"shortcuts\":{\"profile\":\"fl-studio\",\"keys\":{\"stop\":\"Ctrl+Alt+Q\"}}}");
        StudioBehaviour.Attach(settings);
        Assert.Equal(KeyMap.ProfileFlStudio, KeyMap.ActiveProfile);
        Assert.Equal("Ctrl+Alt+Q", settings.Shortcuts.Keys["stop"]);
        Assert.Equal("ample", StudioBehaviour.Of("layout"));
        Assert.Equal("source", StudioBehaviour.Of("block.open"));
        Assert.Null(settings.WorkflowChoice.Chosen);
    }

    [Fact]
    public void The_tip_of_New_song_names_the_key_that_saves_a_new_version_only_where_New_song_has_no_key()
    {
        Assert.Null(KeyMap.NewSongTip("Ctrl+N", string.Empty));
        Assert.Null(KeyMap.NewSongTip("Ctrl+N", "Ctrl+Alt+N"));
        Assert.Null(KeyMap.NewSongTip(string.Empty, string.Empty));
        Assert.Contains("Ctrl+N saves a new version", KeyMap.NewSongTip(string.Empty, "Ctrl+N"), StringComparison.Ordinal);
    }

    [Fact]
    public void Choosing_Nectar_sets_keys_and_mouse_keeps_the_own_keys_and_choosing_AMPLE_brings_the_mouse_back()
    {
        StudioSettings settings = FromFile("{\"shortcuts\":{\"keys\":{\"stop\":\"Ctrl+Alt+Q\"}},\"controls\":{\"boardScheme\":\"web\"}}");
        StudioBehaviour.Attach(settings);
        int told = 0;
        void Count() => told++;
        StudioBehaviour.Changed += Count;
        try
        {
            StudioBehaviour.Choose(Workflow.Nectar);
            Assert.Equal(KeyMap.ProfileFlStudio, settings.Shortcuts.Profile);
            Assert.True(settings.Controls.IsNectar);
            Assert.All(Workflow.Behaviours, b => Assert.Equal(b.Nectar, StudioBehaviour.Of(b.Key)));
            Assert.Equal(1, told);
            StudioBehaviour.Choose(Workflow.Ample);
            Assert.Equal(ControlSettings.WebScheme, settings.Controls.BoardScheme);
            Assert.Equal(KeyMap.ProfileVisualStudio, settings.Shortcuts.Profile);
            Assert.Equal("Ctrl+Alt+Q", settings.Shortcuts.Keys["stop"]);
        }
        finally
        {
            StudioBehaviour.Changed -= Count;
        }
    }

    [Fact]
    public void An_own_value_goes_before_the_workflow_and_null_gives_it_back()
    {
        StudioBehaviour.Attach(new StudioSettings());
        StudioBehaviour.Choose(Workflow.Nectar);
        StudioBehaviour.Set("block.open", "source");
        Assert.Equal("source", StudioBehaviour.Of("block.open"));
        StudioBehaviour.Set("block.open", null);
        Assert.Equal("editor", StudioBehaviour.Of("block.open"));
        Assert.Throws<ArgumentOutOfRangeException>(() => StudioBehaviour.Set("block.open", "sideways"));
    }

    [Fact]
    public void An_own_value_stays_when_the_workflow_changes_until_it_is_given_back()
    {
        StudioSettings settings = new();
        StudioBehaviour.Attach(settings);
        StudioBehaviour.Choose(Workflow.Nectar);
        StudioBehaviour.Set("block.open", "source");
        WorkflowRules.Set(settings, WorkflowRules.Keys, Workflow.Ample, StudioBehaviour.Current);
        Assert.Equal("editor", WorkflowRules.WorkflowValue(settings, "block.open"));
        Assert.Null(WorkflowRules.WorkflowValue(settings, "layout"));
        StudioBehaviour.Choose(Workflow.Ample);
        StudioBehaviour.Choose(Workflow.Nectar);
        Assert.Equal("source", StudioBehaviour.Of("block.open"));
        Assert.Equal(KeyMap.ProfileVisualStudio, WorkflowRules.ProfileNow(settings));
        Assert.Equal(Workflow.Nectar, StudioBehaviour.Of("layout"));
        WorkflowRules.GiveBack(settings, "block.open");
        WorkflowRules.GiveBack(settings, WorkflowRules.Keys);
        StudioBehaviour.Refresh();
        Assert.Equal("editor", StudioBehaviour.Of("block.open"));
        Assert.Equal(KeyMap.ProfileFlStudio, WorkflowRules.ProfileNow(settings));
        Assert.Null(WorkflowRules.WorkflowValue(settings, "block.open"));
    }

    [Fact]
    public void A_project_chooses_while_it_is_open_and_only_when_the_person_lets_it()
    {
        StudioSettings settings = new();
        StudioBehaviour.Attach(settings);
        StudioBehaviour.SetProject(Workflow.Nectar);
        Assert.Equal(Workflow.Nectar, StudioBehaviour.Current);
        Assert.Equal(Workflow.Ample, StudioBehaviour.Person);
        Assert.Null(settings.WorkflowChoice.Chosen);
        settings.WorkflowChoice.ProjectsChoose = false;
        StudioBehaviour.Refresh();
        Assert.Equal(Workflow.Ample, StudioBehaviour.Current);
        settings.WorkflowChoice.ProjectsChoose = true;
        StudioBehaviour.SetProject(null);
        Assert.Equal(Workflow.Ample, StudioBehaviour.Current);
    }

    [Fact]
    public void Only_a_person_without_a_settings_file_starts_for_the_first_time()
    {
        Assert.True(StudioSettings.Load(Path.Combine(folder, "none.json")).FirstStart);
        Assert.False(FromFile("{}").FirstStart);
    }

    // somebody who worked in AMPLE chooses Nectar and starts again: the keys, the mouse and the panels are those of Nectar, and the panels of AMPLE are kept for later
    [Fact]
    public void A_kept_layout_of_AMPLE_does_not_stay_when_Nectar_is_chosen_and_the_Studio_starts_again()
    {
        StudioSettings before = FromFile("{\"layout\":{\"dockXml\":\"<ample/>\"},\"workflowChoice\":{\"asked\":true}}");
        WorkflowRules.Choose(before, Workflow.Nectar);
        StudioSettings again = FromFile(System.Text.Json.JsonSerializer.Serialize(before));
        Assert.Empty(again.WorkflowChoice.Own);
        Assert.All(new[] { "layout", WorkflowRules.Keys, WorkflowRules.Mouse }, key => Assert.Equal(Workflow.Nectar, WorkflowRules.Holding(again, key)));
        Assert.Null(again.Layout.DockOf(WorkflowRules.Holding(again, "layout")));   // none kept yet: its default panels
        Assert.Equal("<ample/>", again.Layout.DockOf(Workflow.Ample));
    }

    [Fact]
    public void A_broken_workflow_in_the_file_is_no_workflow()
    {
        StudioSettings settings = FromFile("{\"workflowChoice\":{\"chosen\":\"pumpkin\",\"own\":{\"layout\":\"round\",\"gone\":\"x\"}}}");
        Assert.Null(settings.WorkflowChoice.Chosen);
        Assert.Empty(settings.WorkflowChoice.Own);
    }
}

/// <summary>The parts of the lanes view, the names of versions, and the texts that name a key.</summary>
public sealed class LanesAndVersionsTests
{
    [Fact]
    public void The_key_of_a_part_hides_it_at_once_and_brings_it_back_with_the_keys()
    {
        LanesLayout lanes = new();   // the rack has the keys
        lanes.Toggle(LanePart.Mixer);
        Assert.False(lanes.Mixer);
        Assert.Equal(LanePart.Rack, lanes.Active);
        Assert.True(lanes is { Rack: true, Playlist: true });
        lanes.Toggle(LanePart.Mixer);
        Assert.True(lanes.Mixer);
        Assert.Equal(LanePart.Mixer, lanes.Active);
    }

    [Fact]
    public void The_last_part_stays_and_broken_shares_are_replaced()
    {
        LanesLayout lanes = new() { Rack = false, Mixer = false, Active = LanePart.Playlist };
        lanes.Toggle(LanePart.Playlist);
        Assert.True(lanes.Playlist);
        lanes.RackShare = double.NaN;
        lanes.MixerShare = 5;
        lanes.Normalize();
        Assert.InRange(lanes.RackShare, LanesLayout.MinShare, LanesLayout.MaxShare);
        Assert.True(lanes.RackShare + lanes.MixerShare <= 0.9);
    }

    [Fact]
    public void The_panels_of_the_two_layouts_are_kept_apart()
    {
        PanelLayout layout = new() { DockXml = "<ample/>" };
        layout.KeepDock(Workflow.Nectar, "<nectar/>");
        Assert.Equal("<ample/>", layout.DockOf(Workflow.Ample));
        Assert.Equal("<nectar/>", layout.DockOf(Workflow.Nectar));
        layout.ResetPanels(Workflow.Nectar);
        Assert.Equal("<ample/>", layout.DockOf(Workflow.Ample));
        Assert.Null(layout.DockOf(Workflow.Nectar));
    }

    [Fact]
    public void The_next_version_is_the_one_of_the_web()
    {
        using JsonDocument cases = JsonDocument.Parse(File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "nectar", "next-version.json")));
        foreach (JsonElement c in cases.RootElement.GetProperty("cases").EnumerateArray())
        {
            Assert.Equal(c.GetProperty("next").GetString(), SongVersions.Next(c.GetProperty("name").GetString()!, c.GetProperty("taken").EnumerateArray().Select(t => t.GetString()!)));
        }
    }

    [Fact]
    public void A_song_without_a_name_gets_the_first_free_one() =>
        Assert.Equal("untitled-3", SongVersions.FreeUnnamed(n => n is "untitled-1" or "untitled-2"));

    [Theory]
    [InlineData("C:/music/old.flp", true)]
    [InlineData("set.ALS", true)]
    [InlineData("song.amplet", false)]
    [InlineData("notes.mid", false)]
    [InlineData("module.xm", false)]
    public void The_project_of_another_program_is_known_by_its_extension(string file, bool foreign) => Assert.Equal(foreign, MigrationWindow.IsForeignProject(file));

    [Fact]
    public void No_sentence_of_the_Studio_writes_F5_itself()
    {
        string source = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity");
        // the key map itself, the words about the views of Nectar, and the Refresh of the explorer (area 2 gives it the key that holds)
        HashSet<string> own = ["KeyMap.cs", "WorkflowTexts.cs", "SolutionExplorerPanel.cs"];
        string[] wrong = [.. Directory.EnumerateFiles(source, "*.*", SearchOption.TopDirectoryOnly)
            .Where(f => Path.GetExtension(f) is ".cs" or ".xaml" && !own.Contains(Path.GetFileName(f)))
            .SelectMany(f => File.ReadAllLines(f).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)
                && System.Text.RegularExpressions.Regex.IsMatch(l.Split("   //")[0], "\"[^\"]*\\bF5\\b[^\"]*\"")).Select(l => Path.GetFileName(f) + ": " + l.Trim()))];
        Assert.Empty(wrong);
    }

    [Fact]
    public void The_line_at_rest_and_the_tips_do_not_write_a_play_key_themselves()
    {
        string source = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity");
        foreach (string file in new[] { "TransportRules.cs", "HintPanel.cs", "DebugPanel.cs", "MainWindow.Debug.cs" })
        {
            string[] wrong = [.. File.ReadAllLines(Path.Combine(source, file)).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)
                && System.Text.RegularExpressions.Regex.IsMatch(l.Split("   //")[0], "\"[^\"]*\\b(F5|F10|F11)\\b[^\"]*\""))];
            Assert.True(wrong.Length == 0, file + ": " + string.Join(" | ", wrong));
        }
    }
}

/// <summary>What the assistant is told about the names of the notes.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class AssistantNoteNamesTests : IDisposable
{
    public void Dispose() => StudioBehaviour.Attach(null);

    [Fact]
    public void A_person_who_never_chose_sends_only_their_own_words()
    {
        StudioBehaviour.Attach(new StudioSettings());
        Assert.Equal("play a C5", new AssistantNoteNames().With("play a C5"));
    }

    [Fact]
    public void With_C5_for_middle_C_it_is_told_once_and_again_when_the_choice_changes()
    {
        StudioBehaviour.Attach(new StudioSettings());
        StudioBehaviour.Set("notes.names", "c5");
        AssistantNoteNames names = new();
        string first = names.With("play a C5");
        Assert.StartsWith("play a C5\n\nNote names:", first, StringComparison.Ordinal);
        Assert.Contains("their C5 is c4", first, StringComparison.Ordinal);
        Assert.Equal("and an A3", names.With("and an A3"));
        StudioBehaviour.Set("notes.names", "c4");
        Assert.Contains("C4 again", names.With("now"), StringComparison.Ordinal);
    }
}

/// <summary>The assistant for a song of another program keeps what the person set.</summary>
public sealed class MigrationWindowTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-bring-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static byte[] Midi()
    {
        static Ample.Audio.Midi.SmfTrack Track(string name, int channel) => new([
            new(0, Ample.Audio.Midi.SmfEventKind.Meta, 0, 0, 0, 0x03, System.Text.Encoding.UTF8.GetBytes(name)),
            new(0, Ample.Audio.Midi.SmfEventKind.NoteOn, channel, 60, 100, null, []),
            new(480, Ample.Audio.Midi.SmfEventKind.NoteOff, channel, 60, 0, null, []),
            new(480, Ample.Audio.Midi.SmfEventKind.Meta, 0, 0, 0, 0x2F, []),
        ]);
        return Ample.Audio.Midi.SmfWriter.Write(new(1, 480, [Track("Bass", 0), Track("Lead", 1), Track("Beat", 9)]), Ample.Audio.Midi.SmfLimits.Standard);
    }

    [Fact]
    public void A_file_that_comes_later_changes_no_tick_and_no_instrument()
    {
        string midi = Path.Combine(folder, "old.mid"), other = Path.Combine(folder, "read.txt");
        File.WriteAllBytes(midi, Midi());
        File.WriteAllText(other, "x");
        WpfThread.Run(() =>
        {
            Ample.Language.SpecData spec = Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
            MigrationWindow window = new(spec, _ => null);
            window.Take([midi]);
            Assert.Equal(["bass", "synth", "drums"], window.Choices.Select(c => c.Instrument));
            window.SetRow(1, bring: true, "piano");
            window.SetRow(2, bring: false, "drums");
            window.Take([other]);   // refused, and the list is drawn again
            window.Take([other]);
            Assert.Equal([(0, "bass"), (1, "piano")], window.Choices.Select(c => (c.Track, c.Instrument)));
            window.Close();
        });
    }
}

/// <summary>The window of the first start, without showing it.</summary>
public sealed class FirstStartWindowTests
{
    [Fact]
    public void No_card_is_chosen_beforehand_and_the_window_says_so()
    {
        WpfThread.Run(() =>
        {
            FirstStartWindow window = new();
            Assert.Null(window.Chosen);
            window.Close();
        });
    }
}
