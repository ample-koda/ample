using System.Text.RegularExpressions;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Engine.Modules;
using Ample.Language;
using Ample.Storage.Projects;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>
/// The one factory of the parse options of a project (<c>ModuleService.ParseOptions.cs</c>): every kind of options carries the layers of the project, the settings
/// come from the host (saved or live), and no other source file makes options of its own that a host would show or build with.
/// </summary>
public sealed partial class ParseOptionsFactoryTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-factory-").FullName;
    private readonly string song;

    public ParseOptionsFactoryTests() => song = RuledProject.Create(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static IEnumerable<(int Line, string Code, string Message)> Of(AmpleDocument doc) => doc.Diagnostics.Select(d => (d.Line, d.Code, d.Message));

    public static TheoryData<string> Kinds => ["editor", "written", "snapshot", "module body", "notes", "component file", "build"];

    private static AmpleDocument Read(ModuleService modules, string kind)
    {
        const string text = RuledProject.Song;
        SpecData spec = EngineRig.Spec;
        return kind switch
        {
            "editor" => Parser.Parse(text, spec, modules.EditorOptions(text, spec)),
            "written" => Parser.Parse(text, spec, modules.WrittenOptions(text, spec)),
            "snapshot" => Parser.Parse(text, spec, modules.SnapshotOptions(text, spec, new Dictionary<string, string>())),
            "module body" => Parser.Parse(text, spec, modules.ModuleBodyOptions()),
            "notes" => Parser.Parse(text, spec, modules.NoteOptions()),
            "component file" => Parser.Parse(text, spec, modules.ComponentFileOptions()),
            _ => modules.ParseExpanded(text, spec),
        };
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Every_kind_of_options_carries_the_layers_of_the_project(string kind)
    {
        using ModuleService modules = ModuleService.WithUserLibrary(folder, new SystemClock());
        AmpleDocument doc = Read(modules, kind);
        Assert.Empty(RuledProject.Missing(Of(doc)));
        Assert.False(doc.CapabilityPolicy.Allowed("clock"));

        using ModuleService without = ModuleService.WithUserLibrary(folder, new SystemClock(), settings: null);
        Assert.Equal(RuledProject.Problems.Count, RuledProject.Missing(Of(Read(without, kind))).Count);   // the project says it, nothing else
    }

    [Fact]
    public void The_host_says_which_settings_count_the_live_ones_or_the_saved_ones()
    {
        LiveProjectSettings live = new(folder, () => null);
        Assert.Equal("2", live.Read()!.Limits["oscillators"]);
        RuledProject.WriteSettings(folder, "\"limits\": { \"oscillators\": \"5\" }");
        Assert.Equal("5", live.Read()!.Limits["oscillators"]);

        File.WriteAllText(Path.Combine(folder, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile), "{ half a fi");
        Assert.Equal("5", live.Read()!.Limits["oscillators"]);   // a broken edit never widens the policy
        Assert.Null(ModuleService.ProjectSettingsAt(folder));

        using ModuleService modules = ModuleService.WithUserLibrary(folder, new SystemClock(), live.Read());
        Assert.Equal("5", modules.ProjectLimits!["oscillators"]);
    }

    [Fact]
    public void A_project_that_was_never_readable_gives_the_settings_the_host_started_with()
    {
        ProjectSettings started = ProjectSettings.Default with { Strict = true };
        Assert.True(new LiveProjectSettings(Path.Combine(folder, "nowhere"), () => started).Read()!.Strict);
        Assert.Null(new LiveProjectSettings(Path.Combine(folder, "nowhere"), () => null).Read());
    }

    private string ProjectFilePath => Path.Combine(folder, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile);

    private static string Allows(string oscillators) => $"\"limits\": {{ \"oscillators\": \"{oscillators}\" }}";

    // the settings were read again only when the time of the file was another one, so a second write within one tick was never seen
    [Theory]
    [InlineData("the same time")]
    [InlineData("an older time")]
    [InlineData("another file moved over it")]
    [InlineData("removed and made again")]
    [InlineData("broken in between")]
    public void The_live_settings_are_those_of_the_file_however_it_was_written(string how)
    {
        LiveProjectSettings live = new(folder, () => null);
        Assert.Equal("2", live.Read()!.Limits["oscillators"]);
        DateTime time = File.GetLastWriteTimeUtc(ProjectFilePath);
        switch (how)
        {
            case "removed and made again":
                File.Delete(ProjectFilePath);
                Assert.Equal("2", live.Read()!.Limits["oscillators"]);   // away for a moment: nothing is widened
                break;
            case "broken in between":
                File.WriteAllText(ProjectFilePath, "{ \"settings\": ");
                File.SetLastWriteTimeUtc(ProjectFilePath, time);
                Assert.Equal("2", live.Read()!.Limits["oscillators"]);
                break;
        }

        if (how == "another file moved over it")
        {
            string other = Directory.CreateDirectory(Path.Combine(folder, "other")).FullName;
            RuledProject.Create(other);
            RuledProject.WriteSettings(other, Allows("5"));
            File.SetLastWriteTimeUtc(Path.Combine(other, ".ample", "project.json"), time);
            File.Move(Path.Combine(other, ".ample", "project.json"), ProjectFilePath, overwrite: true);
        }
        else
        {
            RuledProject.WriteSettings(folder, Allows("5"));
            File.SetLastWriteTimeUtc(ProjectFilePath, how == "an older time" ? time.AddDays(-2) : time);
        }

        Assert.Equal("5", live.Read()!.Limits["oscillators"]);
        RuledProject.WriteSettings(folder, Allows("6"));
        File.SetLastWriteTimeUtc(ProjectFilePath, File.GetLastWriteTimeUtc(ProjectFilePath).AddDays(-3));
        Assert.Equal("6", live.Read()!.Limits["oscillators"]);
    }

    // a key written twice, or null for the id, came out as another exception than the readers of the settings expect: a parse of the song ended with it
    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{ \"formatVersion\": \"one\" }")]
    [InlineData("a key twice")]
    [InlineData("no id")]
    [InlineData("")]
    public void A_project_file_that_makes_no_sense_keeps_the_settings_read_last(string content)
    {
        LiveProjectSettings live = new(folder, () => null);
        Assert.Equal("2", live.Read()!.Limits["oscillators"]);
        RuledProject.WriteSettings(folder, "\"limits\": { \"oscillators\": \"5\", \"oscillators\": \"6\" }");
        if (content == "no id") File.WriteAllText(ProjectFilePath, File.ReadAllText(ProjectFilePath).Replace("\"0191f0a0-0000-7000-8000-000000000001\"", "null", StringComparison.Ordinal));
        else if (content != "a key twice") File.WriteAllText(ProjectFilePath, content);

        Assert.Equal("2", live.Read()!.Limits["oscillators"]);
        Assert.Null(ModuleService.ProjectSettingsAt(folder));
        Assert.Equal("AMP5205", Assert.Throws<AmpleException>(() => ProjectFile.Parse(File.ReadAllText(ProjectFilePath))).DiagnosticCode);
        RuledProject.WriteSettings(folder, Allows("7"));
        Assert.Equal("7", live.Read()!.Limits["oscillators"]);
    }

    [Fact]
    public async Task Reading_the_live_settings_while_they_are_written_gives_one_of_the_two_and_the_last_one_at_the_end()
    {
        LiveProjectSettings live = new(folder, () => null);
        string two = File.ReadAllText(ProjectFilePath), five = two.Replace("\"oscillators\": \"2\"", "\"oscillators\": \"5\"", StringComparison.Ordinal);
        Assert.NotEqual(two, five);
        Assert.Equal("2", live.Read()!.Limits["oscillators"]);   // read once before: a file that is half written at every look has no settings to keep
        using Barrier start = new(5);
        Task writer = Task.Factory.StartNew(() =>
        {
            start.SignalAndWait();
            for (int i = 0; i < 300; i++) Write(i % 2 == 0 ? five : two);   // written in place, not swapped: a reader can see half a file
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Task[] readers = [.. Enumerable.Range(0, 4).Select(_ => Task.Factory.StartNew(() =>
        {
            start.SignalAndWait();
            while (!writer.IsCompleted) Assert.Contains(live.Read()!.Limits["oscillators"], (string[])["2", "5"]);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default))];
        await Task.WhenAll([writer, .. readers]);
        Write(five);
        Assert.Equal("5", live.Read()!.Limits["oscillators"]);

        void Write(string text)
        {
            using FileStream file = new(ProjectFilePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
            file.Write(System.Text.Encoding.UTF8.GetBytes(text));
        }
    }

    // the language server and the Studio dispose the service before the parse uses the options: what the options call must not need it
    [Fact]
    public void The_options_work_after_the_service_and_its_library_are_gone()
    {
        Directory.CreateDirectory(Path.Combine(folder, "midi"));
        File.WriteAllText(Path.Combine(folder, "lyrics.txt"), "la la");
        File.WriteAllBytes(Path.Combine(folder, "midi", "one.mid"),
            [.. "MThd"u8, 0, 0, 0, 6, 0, 0, 0, 1, 0, 96, .. "MTrk"u8, 0, 0, 0, 12, 0, 0x90, 60, 100, 96, 0x80, 60, 0, 0, 0xFF, 0x2F, 0]);
        const string text = "composition \"x\" { ample 3  tempo 120  master-seed 1 }\n\nmidi hook {\n  file midi/one.mid\n  track all\n}\n\n"
            + "midi gone {\n  file midi/missing.mid\n  track all\n}\n\nmidi-clip a at 1 for 1 {\n  notes hook.notes |> transpose(12)\n}\n";
        SpecData spec = EngineRig.Spec;
        bool disposed = false;
        Dictionary<string, ParseOptions> all = [];
        Dictionary<string, string> state = new() { ["lyrics.txt"] = "of then" };
        using (ModuleService modules = ModuleService.ForProject(
            folder, () => disposed ? throw new ObjectDisposedException("library") : null, null, ModuleService.ProjectSettingsAt(folder)))
        {
            all["editor"] = modules.EditorOptions(text, spec);
            all["written"] = modules.WrittenOptions(text, spec);
            all["snapshot"] = modules.SnapshotOptions(text, spec, state);
            all["module body"] = modules.ModuleBodyOptions();
            all["component file"] = modules.ComponentFileOptions();
            all["notes"] = modules.NoteOptions();
        }

        disposed = true;
        foreach ((string kind, ParseOptions options) in all)
        {
            Assert.Equal(kind == "snapshot" ? "of then" : "la la", options.ReadFile!("lyrics.txt"));
            Assert.Null(options.ReadFile("nowhere.txt"));
            AmpleDocument doc = Parser.Parse(text, spec, options);
            Assert.False(doc.CapabilityPolicy.Allowed("clock"));
            Assert.Equal(kind == "editor", doc.Diagnostics.Any(d => d.Code == "AMP5501"));   // the check of the files ran
        }

        Assert.Equal(0, all["editor"].SetShift!("no/such/set", AmpleVersions.Current));
        Assert.NotNull(all["editor"].SequenceBends);   // the migration reads the file of a sequencer (TiedBends)
        Assert.NotNull(all["editor"].SfzOffsets);   // and the SFZ files (SfzKeys)
        BlockNode hook = Parser.Parse(text, spec, all["notes"]).Blocks.Single(b => b.Name == "hook");
        Assert.Equal(60, Assert.Single(all["notes"].MidiSource!(hook)!.Events).Pitch);
        Assert.Contains(":72:", NoteBake.Detach(text, spec, "a", all["notes"]).Text, StringComparison.Ordinal);
    }

    // a component file checked on its own read any file on the machine its import named (the command line joined the folder and the text)
    [Fact]
    public void Files_are_read_inside_the_project_only_and_never_from_its_private_folder()
    {
        string outside = folder + "-outside.amplec";
        File.WriteAllText(outside, "outside");
        File.WriteAllText(Path.Combine(folder, "in.amplec"), "inside");
        try
        {
            using ModuleService modules = ModuleService.WithUserLibrary(folder, new SystemClock());
            foreach (ParseOptions options in new[] { modules.ComponentFileOptions(), modules.NoteOptions(), modules.EditorOptions(RuledProject.Song, EngineRig.Spec) })
            {
                Assert.Equal("inside", options.ReadFile!("in.amplec"));
                Assert.Null(options.ReadFile("missing.amplec"));
                foreach (string path in new[] { "../" + Path.GetFileName(outside), outside, ".ample/project.json", "./.ample/project.json", ".AMPLE/project.json", "a/../.ample/project.json" })
                {
                    Assert.Null(options.ReadFile(path));
                }
            }
        }
        finally
        {
            File.Delete(outside);
        }
    }

    [Fact]
    public void Baking_does_not_run_what_the_project_does_not_allow()
    {
        using ModuleService modules = ModuleService.WithUserLibrary(folder, new SystemClock());
        NoteBakeException refused = Assert.Throws<NoteBakeException>(
            () => NoteBake.Detach(File.ReadAllText(song), EngineRig.Spec, RuledProject.Clip, modules.NoteOptions()));
        Assert.Contains("`clock` is disabled by project policy", refused.Message, StringComparison.Ordinal);

        using ModuleService without = ModuleService.WithUserLibrary(folder, new SystemClock(), settings: null);
        Assert.Equal(1, NoteBake.Detach(File.ReadAllText(song), EngineRig.Spec, RuledProject.Clip, without.NoteOptions()).Notes);
    }

    [Fact]
    public void A_song_with_modules_keeps_its_policy_after_they_are_expanded()
    {
        Directory.CreateDirectory(Path.Combine(folder, "modules"));
        File.WriteAllText(Path.Combine(folder, "modules", "lead.module"),
            "module lead version 1.0\nample 3\noutput audio tone.audio\n\nmidi-clip tune {\n  notes 1:0:1:60:100\n}\n\nsynth tone {\n  wave saw\n  from tune.notes -> notes\n}\n");
        const string text = "composition \"m\" { ample 3  tempo 120  master-seed 1 }\n\nsettings { capabilities.os-random off }\n\nuse lead as x {\n}\n\n"
            + "master m {\n  from x.audio -> audio\n}\n";
        using ModuleService modules = ModuleService.WithUserLibrary(folder, new SystemClock());
        AmpleDocument doc = modules.ParseExpanded(text, EngineRig.Spec);
        Assert.Contains(doc.Blocks, b => b.Type == "synth");   // the module was expanded
        Assert.False(doc.CapabilityPolicy.Allowed("clock"));
        Assert.False(doc.CapabilityPolicy.Allowed("os-random"));
        Assert.Contains(doc.CapabilitySettings, c => c.Name == "os-random");
        Assert.Equal("2", doc.ProjectLayers!.Limits!["oscillators"]);
    }

    // an imported song was read with no layer of the project, so a limit or a switched-off capability was walked around by importing the song
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_song_that_another_song_imports_is_held_to_the_rules_of_the_project()
    {
        using ControlRig rig = await ControlRig.CreateAsync();
        Directory.CreateDirectory(Path.Combine(rig.Root, ".ample"));
        File.WriteAllText(Path.Combine(rig.Root, "inner.amplet"), RuledProject.Song);
        const string outer = "composition \"outer\" { ample 3  tempo 120  master-seed 5 }\n\nimport-amplet intro at 1 for 1 {\n  file inner\n}\n\n"
            + "master m {\n  from intro.audio -> audio\n}\n";

        async Task<BuildReport> Build(string settings)
        {
            RuledProject.WriteSettings(rig.Root, settings);
            using ModuleService modules = ModuleService.WithUserLibrary(rig.Root, new SystemClock());
            AmpleDocument doc = modules.ParseExpanded(outer, EngineRig.Spec);
            Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
            return await rig.Engine.BuildAsync(doc, rig.Options());
        }

        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => Build(RuledProject.Rules));
        Assert.Contains("`clock`, which is disabled by project policy", refused.Message, StringComparison.Ordinal);
        refused = await Assert.ThrowsAsync<AmpleException>(() => Build("\"limits\": { \"oscillators\": \"2\" }"));
        Assert.Contains("limits.oscillators", refused.Message, StringComparison.Ordinal);

        BlockResult plain = (await Build(string.Empty)).Blocks.Single(b => b.Block == "intro");
        Assert.True(plain.Status == "rendered", plain.Status + ": " + plain.Message);
    }

    private static string Importing(string file) => "composition \"outer\" { ample 3  tempo 120  master-seed 5 }\n\nsettings { capabilities.os-random off }\n\n"
        + $"import-amplet intro at 1 for 1 {{\n  file {file}\n}}\n\nmaster m {{\n  from intro.audio -> audio\n}}\n";

    private const string Asserting = "composition \"x\" { ample 3  tempo 120  master-seed 1 }\n\n"
        + "helper checked(Notes n) -> Notes {\n  assert 1 > 2, \"never true\"\n  return n\n}\n\nmidi-clip tune at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\n"
        + "midi-clip a at 1 for 1 {\n  notes tune.notes |> checked()\n}\n\nsynth s at 1 for 1 {\n  wave saw\n  from a.notes -> notes\n}\n\n"
        + "master m {\n  from s.audio -> audio\n}\n";

    // every layer, not only the two of RuledProject: a song says the same problems when it is opened and when another song imports it
    [Theory]
    [InlineData(RuledProject.Rules)]
    [InlineData("\"strict\": true, \"experimental\": [\"no-such-feature\"]")]
    [InlineData("\"observation\": { \"diagnostics.assertions\": \"on\" }")]
    [InlineData("\"capabilities\": { \"no-such-capability\": \"off\" }")]
    [InlineData("")]
    public void An_imported_song_is_read_as_when_it_is_opened(string settings)
    {
        RuledProject.WriteSettings(folder, settings);
        foreach (Dictionary<string, string> session in new Dictionary<string, string>[]
        {
            new(StringComparer.Ordinal), new(StringComparer.Ordinal) { ["diagnostics.assertions"] = "on" }, new(StringComparer.Ordinal) { ["diagnostics.assertions"] = "off" },
        })
        {
            using ModuleService modules = ModuleService.WithUserLibrary(folder, new SystemClock());
            modules.ObservationSession = session;
            ProjectLayers? layers = modules.ParseExpanded(Importing("inner"), EngineRig.Spec).ProjectLayers;
            using ModuleService first = ModuleService.ForImportedSong(folder, layers);
            using ModuleService second = ModuleService.ForImportedSong(folder, first.ParseExpanded(Importing("inner"), EngineRig.Spec).ProjectLayers);   // an import of an import
            foreach (string text in new[] { RuledProject.Song, Asserting })
            {
                (int, string, string)[] opened = [.. Of(modules.ParseExpanded(text, EngineRig.Spec))];
                Assert.Equal(opened, Of(first.ParseExpanded(text, EngineRig.Spec)));
                Assert.Equal(opened, Of(second.ParseExpanded(text, EngineRig.Spec)));
                if (text != Asserting) continue;
                bool asked = settings.Contains("assertions", StringComparison.Ordinal) || session.ContainsValue("on");
                Assert.Equal(asked && !session.ContainsValue("off"), opened.Any(d => d.Item2 == "AMP6004"));
            }
        }
    }

    // the take of the imported song is found by what it plays: a rule that changes nothing in the sound keeps it, and a take that is there never lets a song pass
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_take_that_is_there_does_not_let_an_imported_song_pass_a_rule_and_a_rule_it_keeps_makes_no_new_take()
    {
        using ControlRig rig = await ControlRig.CreateAsync();
        const string inner = "composition \"i\" { ample 3  tempo 120  master-seed 1 }\n\nmidi-clip a at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\n"
            + "synth s at 1 for 1 {\n  osc 1 { wave saw }\n  osc 2 { wave square }\n  osc 3 { wave sine }\n  from a.notes -> notes\n}\n\nmaster m {\n  from s.audio -> audio\n}\n";
        File.WriteAllText(Path.Combine(rig.Root, "inner.amplet"), inner);
        File.WriteAllText(Path.Combine(rig.Root, "middle.amplet"), Importing("inner"));

        async Task<BlockResult> Build(string settings)
        {
            RuledProject.WriteSettings(rig.Root, settings);
            using ModuleService modules = ModuleService.WithUserLibrary(rig.Root, new SystemClock());
            return (await rig.Engine.BuildAsync(modules.ParseExpanded(Importing("middle"), EngineRig.Spec), rig.Options())).Blocks.Single(b => b.Block == "intro");
        }

        BlockResult free = await Build(string.Empty);
        Assert.Equal("rendered", free.Status);
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => Build(Allows("2")));   // two songs deep, with the take in the bank
        Assert.Contains("limits.oscillators", refused.Message, StringComparison.Ordinal);
        BlockResult raised = await Build(Allows("8"));
        Assert.Equal(("cached", free.TakeId), (raised.Status, raised.TakeId));
    }

    // what the importing song says about itself is not said about the song it imports; what the project says is
    [Fact]
    public void The_settings_of_the_importing_song_are_its_own()
    {
        using ModuleService modules = ModuleService.WithUserLibrary(folder, new SystemClock());
        AmpleDocument outer = modules.ParseExpanded(Importing("inner"), EngineRig.Spec);
        Assert.False(outer.CapabilityPolicy.Allowed("os-random"));
        using ModuleService imported = ModuleService.ForImportedSong(folder, outer.ProjectLayers);
        AmpleDocument inner = imported.ParseExpanded(RuledProject.Song, EngineRig.Spec);
        Assert.True(inner.CapabilityPolicy.Allowed("os-random"));
        Assert.False(inner.CapabilityPolicy.Allowed("clock"));
    }

    // blocks from another project bring a component file that is not here yet: only that may be missing, every rule of this project counts
    [Fact]
    public void A_song_with_a_component_that_is_still_coming_is_read_with_the_rules_of_its_project()
    {
        const string twice = "component demo.fx.twice version 1.0.0 {\n  id \"com.demo.twice\"\n  input source: Notes\n  output notes: Notes\n  process {\n    emit source\n  }\n}\n";
        string song = RuledProject.Song.Replace("synth s at", "import \"fx.amplec\"\nimport \"gone.amplec\"\n\ndemo.fx.twice t {\n  from a.notes -> source\n}\n\nsynth s at", StringComparison.Ordinal);
        ComponentRegistryResult there = ComponentRegistry.Resolve(song, "song", f => f.EndsWith("fx.amplec", StringComparison.Ordinal) ? twice : null, EngineRig.Spec);
        RuledProject.WriteSettings(folder, RuledProject.Rules);
        using ModuleService modules = ModuleService.WithUserLibrary(folder, new SystemClock());
        AmpleDocument read = Parser.Parse(song, EngineRig.Spec, modules.EditorOptions(song, EngineRig.Spec, new ComingComponents(there.Visible, ["fx.amplec"])));
        string[] errors = [.. read.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code)];
        Assert.Contains("AMP2077", errors);   // the clock is off in this project
        Assert.Contains("AMP1126", errors);   // three oscillators, two allowed
        Assert.Contains("gone.amplec", Assert.Single(read.Diagnostics, d => d.Code == "AMP2216").Message, StringComparison.Ordinal);
        Assert.DoesNotContain(read.Blocks, b => b.Name == "t" && b.Skipped);
        Assert.Contains(read.ImportedComponents, c => c.Name == "demo.fx.twice");
    }

    // the files outside the factory that may read a text with options of their own, how often, and why it is no host that shows or builds the song
    private static readonly Dictionary<string, (int Count, string Why)> Allowed = new(StringComparer.Ordinal)
    {
        ["src/Ample.Audio/Engine/BlockFileScan.cs"] = (2, "a component file of the other project is read only for the files it imports; "
            + "the blocks of a copy are found again after its files got other names (the song with the paste is read with the options of the caller)"),
        ["src/Ample.Cli/DrumVoiceCommands.cs"] = (2, "finds the block an edit writes to, once more after a block on one line is written over several lines"),
        ["src/Ample.Cli/LibraryCommands.cs"] = (1, "finds the blocks a bundle or a library item takes"),
        ["src/Ample.Cli/MidiCommands.cs"] = (1, "reads the tempo and the clips of an export"),
        ["src/Ample.Cli/QualityCreditsCommands.cs"] = (1, "lists what a song uses"),
        ["src/Ample.Cli/SynthCommands.cs"] = (1, "finds the block an edit writes to"),
        ["src/Ample.Docs/AnalyzerExampleChecker.cs"] = (1, "an example of the documentation is in no project"),
        ["src/Ample.Engine/Credits/CreditsService.cs"] = (1, "lists what a song uses"),
        ["src/Ample.Engine/Engine/ImportAmplet.cs"] = (2, "reads the blocks a recipe is written for"),
        ["src/Ample.Engine/Library/Bundles.cs"] = (1, "reads the blocks of a bundle, which is in no project yet"),
        ["src/Ample.Engine/Midi/MidiModuleExporter.cs"] = (1, "checks the module text it just wrote"),
        ["src/Ample.Engine/Modules/ComponentCatalog.cs"] = (3, "lists the components of a file"),
        ["src/Ample.Engine/Modules/LatencyCompensation.cs"] = (1, "finds the block an edit writes to"),
        ["src/Ample.Engine/Tracker/TrackerSoundOfSong.cs"] = (1, "finds the blocks an edit of its own copy of the song writes to"),
        ["src/Ample.Language/AmpleMigration.cs"] = (2, "the options of a host, or what a plan is given of them, for the parses of a migration (ForMigration)"),
        ["src/Ample.Language/ComponentEdits.cs"] = (1, "finds the component an edit writes to"),
        ["src/Ample.Language/ComponentEmbedding.cs"] = (6, "finds the component an edit writes to"),
        ["src/Ample.Language/ComponentExpander.cs"] = (2, "finds the instances; the expanded text is read again with the options of the caller"),
        ["src/Ample.Language/ComponentMigrations.cs"] = (1, "finds the instances an edit writes to"),
        ["src/Ample.Language/ComponentRegistry.cs"] = (1, "lists the components of a file"),
        ["src/Ample.Language/Edits.cs"] = (4, "finds the lines an edit writes to"),
        ["src/Ample.Language/Modules.cs"] = (3, "finds the exports and the blocks of a module whose formulas got their names; the expanded text is read again with the options of the caller"),
        ["src/Ample.Language/NoteBake.cs"] = (3, "finds the clip an edit writes to; what runs notes takes the options of the caller"),
        ["src/Ample.Language/Parser.cs"] = (1, "the reader itself: no options means the language's own"),
        ["src/Ample.Language/SongEdits/BlockPaste.cs"] = (1, "finds the blocks and names of a copy again after its text changed; the song with the paste is read with the options of the caller"),
        ["src/Ample.Language/SongEdits/BlockPasteOutside.cs"] = (1, "finds the blocks of a text from the clipboard; the song with the paste is read with the options of the caller"),
        ["src/Ample.Lsp/LspServer.cs"] = (1, "a language server without a project (every host with one passes the factory)"),
        ["src/Ample.Plugins/Package/TxExport.cs"] = (2, "lists the files a package takes"),
        ["src/Ample.Plugins/Package/TxFiles.cs"] = (1, "lists the files a package takes"),
        ["src/Ample.Plugins/Package/TxImport.cs"] = (1, "compares the errors of a song before and after a change of its file names"),
        ["src/Ample.Plugins/Package/TxTrackers.cs"] = (1, "lists the files a package takes"),
        ["src/Ample.Serendipity/AssistantTools.Song.cs"] = (1, "finds the block an edit writes to"),
        ["src/Ample.Serendipity/Bench.cs"] = (1, "measures the reader alone"),
        ["src/Ample.Serendipity/BlockGraph.cs"] = (1, "finds the block it just added"),
        ["src/Ample.Serendipity/ComponentMenus.cs"] = (1, "lists the components of a file"),
        ["src/Ample.Serendipity/ComponentSourceActions.cs"] = (1, "finds the component an edit writes to"),
        ["src/Ample.Serendipity/RollBake.cs"] = (2, "finds the clip an edit writes to"),
        ["src/Ample.Serendipity/SolutionExplorerPanel.Outline.cs"] = (1, "lists the names in a file"),
        ["src/Ample.Serendipity/StudioSession.Libraries.cs"] = (1, "reads the imports of a song"),
        ["src/Ample.Serendipity/StudioSession.Tx.cs"] = (1, "lists the files a package takes"),
        ["src/Ample.Serendipity/StudioSession.cs"] = (1, "reads the imports of a song"),
        ["src/Ample.Serendipity/Tracker/TrackerHosts.cs"] = (1, "a module played on its own, in a song it makes itself"),
        ["src/Ample.Server/AiEdit.cs"] = (7, "finds the lines and the notes an edit writes to; the result is checked with the factory"),
        ["src/Ample.Server/AiService.cs"] = (2, "reads the tempo of a song"),
        ["src/Ample.Server/ComponentsApi.cs"] = (1, "finds the component an edit writes to"),
        ["src/Ample.Server/DocumentsApi.cs"] = (1, "lists the names in a file"),
        ["src/Ample.Server/LibraryApi.cs"] = (1, "finds the blocks a library item takes"),
        ["src/Ample.Server/ProjectFilesApi.cs"] = (1, "finds what names a file"),
        ["src/Ample.Server/Routes.cs"] = (2, "finds the lines an edit writes to"),
        ["src/Ample.Server/TrackerEditors.cs"] = (1, "finds the block an edit writes to"),
    };

    private static readonly Dictionary<string, (int Count, string Why)> AllowedServices = new(StringComparer.Ordinal)
    {
        ["src/Ample.Cli/LibraryCommands.cs"] = (1, "expands the modules of a song for its text only"),
        ["src/Ample.Cli/ModuleCommands.cs"] = (1, "lists and expands modules, the text is not read"),
        ["src/Ample.Engine/Credits/CreditsService.cs"] = (1, "lists what a song uses"),
        ["src/Ample.Engine/Engine/ImportAmplet.cs"] = (1, "expands the modules of a song for its text; the song is read with ForImportedSong"),
        ["src/Ample.Plugins/Package/TxFiles.cs"] = (1, "lists the files of the songs a song imports, the text is not read"),
        ["src/Ample.Server/Lite/LiteBuilder.cs"] = (1, "a song in the browser is in no project on this machine"),
    };

    [Fact]
    public void No_host_makes_parse_options_of_its_own() => Compare(OwnOptions(), Allowed, "parse options");

    [Fact]
    public void No_host_makes_a_module_service_without_the_settings_of_the_project() => Compare(OwnServices(), AllowedServices, "a module service");

    private static void Compare(Regex shape, Dictionary<string, (int Count, string Why)> allowed, string what)
    {
        Dictionary<string, int> found = new(StringComparer.Ordinal);
        foreach (string top in new[] { "src", "metrics" })
        {
            if (top == "metrics" && !Directory.Exists(Path.Combine(RepoRoot.Folder, top))) continue;   // not in every copy of the sources
            foreach (string file in Directory.EnumerateFiles(Path.Combine(RepoRoot.Folder, top), "*.cs", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(RepoRoot.Folder, file).Replace('\\', '/');
                if (relative.Contains("/obj/", StringComparison.Ordinal) || relative.Contains("/bin/", StringComparison.Ordinal)) continue;
                if (relative.StartsWith("src/Ample.Engine/Modules/ModuleService", StringComparison.Ordinal)) continue;   // the factory itself
                int count = File.ReadLines(file).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)).Sum(l => shape.Count(l));
                if (count > 0) found[relative] = count;
            }
        }

        Assert.NotEmpty(found);   // the scan reads something
        string[] wrong =
        [
            .. found.Where(f => !allowed.TryGetValue(f.Key, out (int Count, string Why) a) || a.Count != f.Value)
                .Select(f => $"{f.Key}: makes {what} {f.Value}x, {(allowed.TryGetValue(f.Key, out (int Count, string Why) a) ? a.Count : 0)} allowed. "
                    + "Take them from the factory (ModuleService.ParseOptions.cs), or list the place here with its reason."),
            .. allowed.Where(a => !found.ContainsKey(a.Key)).Select(a => $"{a.Key}: is listed here and makes none any more; remove it."),
        ];
        Assert.True(wrong.Length == 0, string.Join('\n', wrong));
    }

    // a save that is half done when the file is read: the rules of the project are not missed for that moment
    [Fact]
    public void A_project_file_that_is_half_saved_is_read_again()
    {
        string whole = File.ReadAllText(ProjectFilePath);
        File.WriteAllText(ProjectFilePath, whole[..(whole.Length / 2)]);
        List<int> pauses = [];
        ProjectManifest read = ProjectFile.Load(ProjectFilePath, ms =>
        {
            pauses.Add(ms);
            if (pauses.Count == 2) File.WriteAllText(ProjectFilePath, whole);
        });
        Assert.Equal("2", read.Settings.Limits["oscillators"]);
        Assert.Equal([2, 8], pauses);
        File.WriteAllText(ProjectFilePath, "{");
        pauses.Clear();
        Assert.Equal("AMP5205", Assert.Throws<AmpleException>(() => ProjectFile.Load(ProjectFilePath, pauses.Add)).DiagnosticCode);   // a broken file is not waited for without end
        Assert.Equal([2, 8, 18], pauses);
    }

    // what stands in for a file that cannot be read is not kept: the next read has the rules, also when the file did not change
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Settings_that_could_not_be_read_are_read_when_the_file_is_free_again(bool known)
    {
        LiveProjectSettings live = new(folder, () => null);
        if (known) Assert.Equal("2", live.Read()!.Limits["oscillators"]);
        using (new FileStream(ProjectFilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(known ? "2" : null, live.Read()?.Limits["oscillators"]);
        }

        Assert.Equal("2", live.Read()!.Limits["oscillators"]);
    }

    // project.json is read at every parse and saved by hand: a reader that locks it makes the save of a person fail on Windows
    [Fact]
    public void Nobody_reads_the_project_file_with_a_lock_on_it()
    {
        string[] wrong =
        [
            .. Directory.EnumerateFiles(Path.Combine(RepoRoot.Folder, "src"), "*.cs", SearchOption.AllDirectories)
                .Select(f => (Name: Path.GetRelativePath(RepoRoot.Folder, f).Replace('\\', '/'), File: f))
                .Where(f => !f.Name.Contains("/obj/", StringComparison.Ordinal) && !f.Name.Contains("/bin/", StringComparison.Ordinal))
                .SelectMany(f => File.ReadLines(f.File).Select((line, i) => (f.Name, Line: i + 1, Text: line)))
                .Where(l => LockedRead().IsMatch(l.Text)).Select(l => $"{l.Name}:{l.Line}: use ProjectFile.Load or AtomicFile.ReadShared."),
        ];
        Assert.True(wrong.Length == 0, string.Join('\n', wrong));
        Assert.Matches(LockedRead(), "ProjectFile.Parse(await File.ReadAllTextAsync(file, ct))");   // the pattern finds the old form
        Assert.Matches(LockedRead(), "File.ReadAllText(Path.Combine(root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile))");
    }

    [GeneratedRegex(@"ProjectFile\.Parse\((?:await\s+)?(?:System\.IO\.)?File\.|\bFile\.(?:ReadAll\w+|Open\w*)\(.*ProjectLayout\.ProjectFile\b")]
    private static partial Regex LockedRead();

    // new ParseOptions, ParseOptions x = new, ParseOptions.Editor, and a parse that names no options at all
    [GeneratedRegex(@"new\s+(Ample\.Language\.)?ParseOptions\b|\bParseOptions\s+\w+\s*=\s*new\b|\bParseOptions\.Editor\b"
        + @"|\bParser\.Parse\((?:[^(),]|\((?:[^()]|\([^()]*\))*\))+,\s*(?:\w+\.)*[Ss]pec\)")]
    private static partial Regex OwnOptions();

    [GeneratedRegex(@"new\s+(?:Ample\.Engine\.Modules\.)?ModuleService\s*\(|\bModuleService\s+\w+(?:\([^)]*\))?\s*(?:=|=>)\s*new\s*\(")]
    private static partial Regex OwnServices();
}
