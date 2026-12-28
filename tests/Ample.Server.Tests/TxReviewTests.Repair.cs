using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Plugins.Package;
using Ample.Storage.Package;
using Ample.Storage.Takes;

namespace Ample.Server.Tests;

/// <summary>What the repair of the package format holds next to the findings themselves.</summary>
public sealed partial class TxReviewTests
{
    private const string Small = "composition \"x\" { ample 4  tempo 100  master-seed 1 }\n";

    [Theory]
    [InlineData("journal")]
    [InlineData("moving data/a.txt")]
    [InlineData("moved data/a.txt")]
    [InlineData("moved data/sub/b.txt")]
    [InlineData("moved in.amplet")]
    [InlineData("record")]
    public async Task An_import_that_stops_after_any_step_is_finished_or_taken_back_whole(string step)
    {
        foreach (bool finish in (bool[])[false, true])
        {
            ProjectSession s = await ProjectAsync("stop" + finish, 220);
            string path = Write([Source("data/a.txt", "a\n"), Source("data/sub/b.txt", "b\n")], Small, "in.amplet");
            string[] before = Files(s.Root);
            await Assert.ThrowsAsync<TxStopped>(() => StepAsync(s, path, "anyway", step, () => new TxStopped()));
            JsonObject pending = Assert.Single(TxImportJournal.Pending(s.Root))!.AsObject();
            Assert.True(pending["canFinish"]!.GetValue<bool>());
            string id = pending["id"]!.GetValue<string>();
            if (finish)
            {
                TxImportJournal.Finish(s.Root, id);
                Assert.Equal("b\n", await File.ReadAllTextAsync(At(s, "data/sub/b.txt")));
                Assert.Equal(Small, await File.ReadAllTextAsync(At(s, "in.amplet")));
                Assert.Equal(before.Length + 4, Files(s.Root).Length);   // two files, the song and the record
            }
            else
            {
                TxImportJournal.TakeBack(s.Root, id);
                Assert.Equal(before, Files(s.Root));
                Assert.False(Directory.Exists(At(s, "data")));
            }

            Assert.Empty(TxImportJournal.Pending(s.Root));
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("journal", "anyway")]
    [InlineData("moved data/a.txt", "anyway")]
    [InlineData("moved in.amplet", "anyway")]
    [InlineData("record", "anyway")]
    [InlineData("moved data/a.txt", "new-project")]
    public async Task An_import_that_fails_after_any_step_takes_itself_back(string step, string mode)
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string path = Write([Source("data/a.txt", "a\n")], Small, "in.amplet");
        string[] before = Files(s.Root), beside = Directory.GetFileSystemEntries(work);
        await Assert.ThrowsAsync<IOException>(() => StepAsync(s, path, mode, step, () => new IOException("the disk is full")));
        Assert.Equal(before, Files(s.Root));
        Assert.Equal(beside, Directory.GetFileSystemEntries(work));
        Assert.Empty(TxImportJournal.Pending(s.Root));
    }

    [Fact]
    public async Task Taking_an_import_back_leaves_a_file_that_was_changed_since()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string path = Write([Source("data/a.txt", "a\n")], Small, "in.amplet");
        await Assert.ThrowsAsync<TxStopped>(() => StepAsync(s, path, "anyway", "moved data/a.txt", () => new TxStopped()));
        await File.WriteAllTextAsync(At(s, "data/a.txt"), "mine\n");
        await File.WriteAllTextAsync(At(s, "in.amplet"), "mine too\n");   // the song did not move yet, and now its place is taken
        string id = TxImportJournal.Pending(s.Root)[0]!["id"]!.GetValue<string>();
        Assert.Equal("AMP5446", Assert.Throws<AmpleException>(() => TxImportJournal.Finish(s.Root, id)).DiagnosticCode);
        TxImportJournal.TakeBack(s.Root, id);
        Assert.Equal("mine\n", await File.ReadAllTextAsync(At(s, "data/a.txt")));
        Assert.Equal("mine too\n", await File.ReadAllTextAsync(At(s, "in.amplet")));
    }

    // a day later the person cleans up the storage, and then finishes the import or takes it back
    [Theory]
    [InlineData("journal")]
    [InlineData("moving data/a.txt")]
    [InlineData("moved data/a.txt")]
    [InlineData("record")]
    public async Task A_storage_clean_up_leaves_the_files_of_an_import_that_stopped(string step)
    {
        foreach (bool finish in (bool[])[false, true])
        {
            ProjectSession s = await ProjectAsync("clean" + finish, 220);
            string path = Write([Source("data/a.txt", "a\n"), Source("data/b.txt", "b\n")], Small, "in.amplet");
            string[] before = Files(s.Root);
            await Assert.ThrowsAsync<TxStopped>(() => StepAsync(s, path, "anyway", step, () => new TxStopped()));
            string stage = Directory.GetDirectories(At(s, ".ample/tmp"), "import-*").Single();
            DateTime later = DateTime.UtcNow.AddDays(3);
            Assert.DoesNotContain(StorageTemp.List(s.Root, later, _ => false), t => t.Path == stage);
            Assert.False(StorageTemp.Delete(s.Root, stage));   // a list from before the import
            JsonObject pending = TxImportJournal.Pending(s.Root)[0]!.AsObject();
            Assert.True(pending["canFinish"]!.GetValue<bool>());
            string id = pending["id"]!.GetValue<string>();
            _ = finish ? TxImportJournal.Finish(s.Root, id) : TxImportJournal.TakeBack(s.Root, id);
            if (finish) Assert.Equal("b\n", await File.ReadAllTextAsync(At(s, "data/b.txt")));
            else Assert.Equal(before, Files(s.Root));
            Assert.Empty(Directory.GetFiles(At(s, ".ample/imports"), "*.moves"));
            File.Delete(path);
        }
    }

    [Fact]
    public async Task A_storage_clean_up_leaves_an_import_that_makes_its_files_and_removes_what_a_killed_one_left()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string stage = At(s, ".ample/tmp/import-x1"), busy = At(s, ".ample/imports/x1.busy");
        DateTime later = DateTime.UtcNow.AddDays(3);
        using (TxImportJournal making = new(s.Root, "x1"))
        {
            await File.WriteAllTextAsync(making.Stage("data/a.txt"), "a");
            Assert.DoesNotContain(StorageTemp.List(s.Root, later, _ => false), t => Path.GetFileName(t.Path) == "import-x1");
            Assert.False(StorageTemp.Delete(s.Root, stage));
        }

        Directory.CreateDirectory(stage);
        await File.WriteAllTextAsync(busy, string.Empty);   // nobody holds it and there is no journal: nothing can be finished
        Assert.Contains(StorageTemp.List(s.Root, later, _ => false), t => Path.GetFileName(t.Path) == "import-x1");
        Assert.True(StorageTemp.Delete(s.Root, stage));
    }

    // the folder is gone all the same (somebody emptied .ample/tmp by hand, or 0.3.2 did it): the person's own file with the same content is no file of the import
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Taking_back_without_the_stage_removes_only_what_the_import_is_known_to_have_moved(bool oldJournal)
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string path = Write([Source("data/a.txt", "a\n"), Source("data/b.txt", "b\n")], Small, "in.amplet");
        await Assert.ThrowsAsync<TxStopped>(() => StepAsync(s, path, "anyway", "moved data/a.txt", () => new TxStopped()));
        string id = TxImportJournal.Pending(s.Root)[0]!["id"]!.GetValue<string>(), file = At(s, $".ample/imports/{id}.pending.json");
        if (oldJournal)
        {
            JsonObject journal = JsonNode.Parse(await File.ReadAllTextAsync(file))!.AsObject();
            Assert.True(journal.Remove("moves"));
            await File.WriteAllTextAsync(file, journal.ToJsonString());
            File.Delete(At(s, $".ample/imports/{id}.moves"));
        }

        Directory.Delete(At(s, ".ample/tmp/import-" + id), recursive: true);
        await File.WriteAllTextAsync(At(s, "data/b.txt"), "b\n");
        JsonObject back = TxImportJournal.TakeBack(s.Root, id);
        Assert.Equal("b\n", await File.ReadAllTextAsync(At(s, "data/b.txt")));
        Assert.Equal(oldJournal, File.Exists(At(s, "data/a.txt")));   // an old journal cannot tell, so both stay
        Assert.Equal(oldJournal ? ["data/a.txt", "data/b.txt"] : ["data/b.txt"], back["kept"]!.AsArray().Select(k => k!.GetValue<string>()).Order(StringComparer.Ordinal));
        Assert.Empty(TxImportJournal.Pending(s.Root));
    }

    [Theory]
    [InlineData("place", "../outside.txt")]
    [InlineData("place", ".ample/project.json")]
    [InlineData("staged", "../../project.json")]
    [InlineData("recordFile", ".ample/imports/../project.json")]
    [InlineData("id", "")]
    public async Task A_journal_from_somebody_else_leads_nowhere(string field, string value)
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string path = Write([Source("data/a.txt", "a\n")], Small, "in.amplet");
        await Assert.ThrowsAsync<TxStopped>(() => StepAsync(s, path, "anyway", "journal", () => new TxStopped()));
        string id = TxImportJournal.Pending(s.Root)[0]!["id"]!.GetValue<string>(), file = At(s, $".ample/imports/{id}.pending.json");
        JsonObject journal = JsonNode.Parse(await File.ReadAllTextAsync(file))!.AsObject();
        if (field == "recordFile") journal[field] = value;
        else if (field != "id") journal["files"]![0]![field] = value;
        string text = journal.ToJsonString();
        await File.WriteAllTextAsync(file, field == "id" ? text.Insert(1, $"\"id\":\"{id}\",") : text);   // a key twice
        string[] before = Files(work);
        Assert.Throws<AmpleException>(() => TxImportJournal.Finish(s.Root, id));
        Assert.Throws<AmpleException>(() => TxImportJournal.TakeBack(s.Root, id));
        Assert.Throws<AmpleException>(() => TxImportJournal.TakeBack(s.Root, "../" + id));
        Assert.Equal(before, Files(work));
    }

    [Theory]
    [InlineData("journal")]
    [InlineData("moved data/a.txt")]
    [InlineData("moved in.amplet")]
    [InlineData("record")]
    public async Task An_import_that_is_still_busy_is_no_import_that_stopped(string step)
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string path = Write([Source("data/a.txt", "a\n")], Small, "in.amplet");
        int looked = 0;
        TxImportJournal.AfterStep.Value = at =>
        {
            if (at != step) return;
            looked++;   // another window, the web Studio or the command line, at this moment
            Assert.Empty(TxImportJournal.Pending(s.Root));
            string id = Path.GetFileName(Directory.GetFiles(At(s, ".ample/imports"), "*.pending.json").Single())[..^".pending.json".Length];
            Assert.Equal("AMP5446", Assert.Throws<AmpleException>(() => TxImportJournal.TakeBack(s.Root, id)).DiagnosticCode);
            Assert.Equal("AMP5446", Assert.Throws<AmpleException>(() => TxImportJournal.Finish(s.Root, id)).DiagnosticCode);
        };
        try { await ImportAsync(s, path, "anyway", Path.Combine(work, "fresh")); }
        finally { TxImportJournal.AfterStep.Value = null; }

        Assert.Equal(1, looked);
        Assert.Equal("a\n", await File.ReadAllTextAsync(At(s, "data/a.txt")));
        Assert.Equal(Small, await File.ReadAllTextAsync(At(s, "in.amplet")));
        Assert.Empty(Directory.GetFiles(At(s, ".ample/tmp"), "import-*"));
    }

    [Fact]
    public async Task A_look_at_the_imports_does_not_make_one_busy_for_who_takes_it_back()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string path = Write([Source("data/a.txt", "a\n")], Small, "in.amplet");
        await Assert.ThrowsAsync<TxStopped>(() => StepAsync(s, path, "anyway", "moved data/a.txt", () => new TxStopped()));
        string id = TxImportJournal.Pending(s.Root)[0]!["id"]!.GetValue<string>();
        await File.WriteAllTextAsync(At(s, $".ample/imports/{id}.busy"), string.Empty);   // a program that was killed can leave it; a look opens only a file that is there
        using ManualResetEventSlim refused = new(), closed = new();
        Task<JsonObject>? back = null;
        TxImportJournal.Looking.Value = () =>
        {
            TxImportJournal.Looking.Value = null;
            back = Task.Run(() =>
            {
                TxImportJournal.Waits.Value = _ =>
                {
                    refused.Set();
                    Assert.True(closed.Wait(TimeSpan.FromSeconds(20)));
                };
                try { return TxImportJournal.TakeBack(s.Root, id); }
                finally { refused.Set(); }
            });
            Assert.True(refused.Wait(TimeSpan.FromSeconds(20)));   // the look still has the file open while the other one is refused
        };
        try { TxImportJournal.Pending(s.Root); }
        finally
        {
            TxImportJournal.Looking.Value = null;
            closed.Set();
        }

        Assert.NotNull(back);
        Assert.Equal("rolled-back", (await back)["state"]!.GetValue<string>());
        Assert.False(File.Exists(At(s, "data/a.txt")));
    }

    [Fact]
    public void A_folder_with_links_goes_and_what_they_lead_to_stays()
    {
        string real = Path.Combine(work, "real"), stage = Path.Combine(work, "stage");
        Directory.CreateDirectory(real);
        Directory.CreateDirectory(Path.Combine(stage, "before", "sub"));
        File.WriteAllText(Path.Combine(real, "a.txt"), "a");
        Ample.Tests.Common.TestLinks.Folder(Path.Combine(stage, "before", "audio"), real);
        Ample.Tests.Common.TestLinks.Folder(Path.Combine(stage, "before", "sub", "kit"), real);
        Ample.Audio.IO.LinkWalk.DeleteTree(stage);
        Assert.False(Directory.Exists(stage));
        Assert.True(File.Exists(Path.Combine(real, "a.txt")));
    }

    [Fact]
    public async Task A_journal_that_names_the_record_of_another_import_does_not_remove_it()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string path = Write([Source("data/a.txt", "a\n")], Small, "in.amplet");
        await Assert.ThrowsAsync<TxStopped>(() => StepAsync(s, path, "anyway", "journal", () => new TxStopped()));
        string id = TxImportJournal.Pending(s.Root)[0]!["id"]!.GetValue<string>(), file = At(s, $".ample/imports/{id}.pending.json");
        await File.WriteAllTextAsync(At(s, ".ample/imports/other.json"), "{}\n");
        JsonObject journal = JsonNode.Parse(await File.ReadAllTextAsync(file))!.AsObject();
        journal["recordFile"] = ".ample/imports/other.json";
        await File.WriteAllTextAsync(file, journal.ToJsonString());
        Assert.Equal("AMP5421", Assert.Throws<AmpleException>(() => TxImportJournal.TakeBack(s.Root, id)).DiagnosticCode);
        Assert.True(File.Exists(At(s, ".ample/imports/other.json")));
    }

    [FfmpegFact]
    public async Task Of_two_listening_tests_at_once_the_one_that_was_asked_last_stays()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        TxPrepared prepared = await PrepareAsync(s, "derived");
        FlacPreview? second = null;
        TxFlac.Made.Value = async () =>
        {
            TxFlac.Made.Value = null;
            second = await TxFlac.PreviewAsync(s, prepared, TxFlac.Ask(), CancellationToken.None);   // asked later and ready first
        };
        AmpleException late = await Assert.ThrowsAsync<AmpleException>(() => TxFlac.PreviewAsync(s, prepared, TxFlac.Ask(), CancellationToken.None));
        Assert.Equal("AMP5460", late.DiagnosticCode);
        Assert.Same(second, TxFlac.Get(s, second!.Id));
        Assert.True(File.Exists(second.Before));
        Assert.Equal([second.Folder], FlacFolders(s));   // the late one took its own files away and nothing else

        TxFlac.Made.Value = null;   // what the hook set is not seen here
        FlacPreview third = await TxFlac.PreviewAsync(s, prepared, TxFlac.Ask(), CancellationToken.None);
        Assert.Equal([third.Folder], FlacFolders(s));
        Assert.Equal("AMP5460", Assert.Throws<AmpleException>(() => TxFlac.Get(s, second.Id)).DiagnosticCode);
    }

    [FfmpegFact]
    public async Task A_listening_test_that_stops_leaves_the_one_before_it_that_is_still_made()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        TxPrepared prepared = await PrepareAsync(s, "derived");
        TxFlac.Made.Value = async () =>
        {
            TxFlac.Made.Value = null;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => TxFlac.PreviewAsync(s, prepared, TxFlac.Ask(), new CancellationToken(true)));
        };
        FlacPreview first = await TxFlac.PreviewAsync(s, prepared, TxFlac.Ask(), CancellationToken.None);
        TxFlac.Made.Value = null;
        Assert.Same(first, TxFlac.Get(s, first.Id));
        Assert.Equal([first.Folder], FlacFolders(s));
    }

    [FfmpegFact]
    public async Task A_listening_test_of_a_project_that_closed_meanwhile_leaves_nothing()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        TxPrepared prepared = await PrepareAsync(s, "derived");
        TxFlac.Made.Value = () =>
        {
            TxFlac.Made.Value = null;
            TxFlac.EndProject(s.Root);
            return Task.CompletedTask;
        };
        try { Assert.Equal("AMP5460", (await Assert.ThrowsAsync<AmpleException>(() => TxFlac.PreviewAsync(s, prepared, TxFlac.Ask(), CancellationToken.None))).DiagnosticCode); }
        finally { TxFlac.Made.Value = null; }
        Assert.Empty(FlacFolders(s));
        FlacPreview next = await TxFlac.PreviewAsync(s, prepared, TxFlac.Ask(), CancellationToken.None);   // the project is open again
        Assert.Same(next, TxFlac.Get(s, next.Id));
    }

    private static string[] FlacFolders(ProjectSession s) => Directory.GetDirectories(At(s, ".ample/tmp"), "flac-*");

    [Fact]
    public void A_derived_song_at_another_rate_or_with_samples_that_are_no_numbers_is_not_the_same()
    {
        float[] sound = [0, 0.5f, 0], broken = [0, float.NaN, 0];
        Assert.Null(TxDerivedCheck.Compare((sound, sound, 44100), ([.. sound, 0], [.. sound, 0], 44100)));
        Assert.Contains("48000", TxDerivedCheck.Compare((sound, sound, 44100), (sound, sound, 48000)), StringComparison.Ordinal);
        Assert.Contains("not a number", TxDerivedCheck.Compare((sound, sound, 44100), (sound, broken, 44100)), StringComparison.Ordinal);
        Assert.Contains("not a number", TxDerivedCheck.Compare((broken, sound, 44100), (broken, sound, 44100)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_sounds_of_a_kit_stay_in_one_folder_when_one_of_them_has_to_move()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        foreach ((string name, double hertz) in (ValueTuple<string, double>[])[("kick", 100), ("snare", 200)]) await WriteWavAsync(s, $"samples/kit/{name}.wav", hertz);
        TxSource[] files = [WavOf("samples/kit/kick.wav", 101), WavOf("samples/kit/snare.wav", 200), WavOf("samples/kit/hat.wav", 300)];
        await ImportAsync(s, Write(files, Small + "drums d at 1 for 1 {\n  kit samples/kit\n  pattern \"kick:x...\"\n}\n", "in.amplet"), "convert");
        Assert.Contains("kit imported/pkg/samples/kit\n", await File.ReadAllTextAsync(At(s, "in.amplet")), StringComparison.Ordinal);
        Assert.Equal(["hat.wav", "kick.wav", "snare.wav"], Directory.GetFiles(At(s, "imported/pkg/samples/kit")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(["kick.wav", "snare.wav"], Directory.GetFiles(At(s, "samples/kit")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_module_that_is_there_already_gets_a_changed_copy_when_its_file_moves()
    {
        const string Module = "module tape version 1.0\nample 4\noutput audio clip.audio\n\nimport-audio clip at 1 for 2 {\n  file audio/a.wav\n}\n";
        ProjectSession s = await ProjectAsync("one", 220);
        Directory.CreateDirectory(At(s, "modules"));
        await File.WriteAllTextAsync(At(s, "modules/tape.module"), Module);
        string song = Small + "use tape@1.0 as t {\n}\nmaster m {\n  from t.audio -> audio\n}\n";
        await ImportAsync(s, Write([WavOf("audio/a.wav", 330), Source("modules/tape.module", Module)], song, "in.amplet"), "convert");
        Assert.Equal(Module, await File.ReadAllTextAsync(At(s, "modules/tape.module")));
        Assert.Contains("file imported/pkg/audio/a.wav\n", await File.ReadAllTextAsync(At(s, "imported/pkg/modules/tape.module")), StringComparison.Ordinal);
        Assert.Contains("use imported/pkg/modules/tape@1.0 as t", await File.ReadAllTextAsync(At(s, "in.amplet")), StringComparison.Ordinal);
        await PrepareAsync(s, "full", "in.amplet");   // builds
    }

    [Fact]
    public async Task A_package_goes_in_as_a_new_project_under_its_own_name_only()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string path = Write([Source("data/a.txt", "a\n")], Small, "in.amplet"), fresh = Path.Combine(work, "fresh");
        Directory.CreateDirectory(fresh);   // an empty folder is fine
        await ImportAsync(s, path, "new-project", fresh);
        Assert.True(File.Exists(Path.Combine(fresh, "in.amplet")));
        Assert.DoesNotContain(Directory.GetDirectories(work), d => d.Contains("importing", StringComparison.Ordinal));
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => ImportAsync(s, path, "new-project", fresh));
        Assert.Equal("AMP5445", refused.DiagnosticCode);
    }

    [Fact]
    public async Task A_full_package_holds_the_modules_components_and_imported_songs_with_their_files()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        await WriteWavAsync(s, "audio/inner.wav", 330);
        await File.WriteAllTextAsync(At(s, "hall.module"), Module(40));   // next to the song, not in the folder modules
        Directory.CreateDirectory(At(s, "songs"));
        await File.WriteAllTextAsync(At(s, "songs/inner.amplet"), Song.Replace("audio/a.wav", "audio/inner.wav", StringComparison.Ordinal));
        await File.WriteAllTextAsync(At(s, "songs/middle.amplet"), Small + "import-amplet i at 1 for 2 {\n  file songs/inner.amplet\n}\nmaster m {\n  from i.audio -> audio\n}\n");
        await File.WriteAllTextAsync(At(s, "song.amplet"), Small + "import-amplet i at 1 for 2 {\n  file songs/middle.amplet\n}\n"
            + "use hall@1.0 as h {\n  from i.audio -> sound\n}\nmaster m {\n  from h.audio -> audio\n}\n");
        TxPrepared prepared = await PrepareAsync(s, "full");
        string[] paths = [.. prepared.Assets.Select(a => a.EntryPath)];
        foreach (string wanted in (string[])["hall.module", "songs/middle.amplet", "songs/inner.amplet", "audio/inner.wav"]) Assert.Contains(wanted, paths);

        JsonObject written = await TxExport.WriteAsync(s, prepared, CancellationToken.None);
        string fresh = Path.Combine(work, "fresh");
        await ImportAsync(s, At(s, written["path"]!.GetValue<string>()), "new-project", fresh);
        ProjectSession other = await OpenAsync(fresh);
        Assert.Equal(Sound(s, prepared), Sound(other, await PrepareAsync(other, "full")));
    }

    [Fact]
    public async Task The_settings_that_name_files_are_those_of_the_templates()
    {
        SpecData spec = (await ProjectAsync("one", 220)).Spec;
        string[] named = [.. spec.Templates.Values.SelectMany(t => t.ParameterSpecs.Values).Where(p => p.Kind is "file" or "sampleset").Select(p => p.Name).Distinct()];
        Assert.NotEmpty(named);
        Assert.Empty(named.Except(TxReferences.Settings));
    }

    [Theory]
    [InlineData("  file \"audio/a.wav\"", "  file \"new/a.wav\"")]
    [InlineData("  file audio/a.wav disabled", "  file new/a.wav disabled")]
    [InlineData("  kit samples/kit.kick", "  kit there/kit.kick")]
    [InlineData("  kit samples/kit/kick.wav", "  kit samples/kit/kick.wav")]
    [InlineData("  kit samples/kits", "  kit samples/kits")]
    [InlineData("  clip audio/a.wav", "  clip new/a.wav")]
    [InlineData("  text \"play audio/a.wav now\"", "  text \"play audio/a.wav now\"")]
    [InlineData("  from audio.audio -> audio", "  from audio.audio -> audio")]
    [InlineData("  /* file audio/a.wav */", "  /* file audio/a.wav */")]
    [InlineData("osc 1 { wave saw; sample audio/a.wav }", "osc 1 { wave saw; sample new/a.wav }")]
    [InlineData("channel kick drum sample=audio/a.wav vol=80", "channel kick drum sample=new/a.wav vol=80")]
    [InlineData("  map { kick = audio/a.wav, snare = audio/b.wav }", "  map { kick = new/a.wav, snare = audio/b.wav }")]
    [InlineData("import \"parts\" as p", "import \"new/components/parts\" as p")]
    public void Only_what_names_a_file_changes(string line, string expected)
    {
        (string, string)[] changes = [("components/parts.amplec", "new/components/parts.amplec"), ("audio/a.wav", "new/a.wav"), ("samples/kit", "there/kit"), ("audio", "new")];
        Assert.Equal("x\n" + expected + "\r\ny", TxImport.Rewrite("x\n" + line + "\r\ny", changes));
    }

    private static TxSource WavOf(string path, double hertz) => new(path, AmpleTx.Roles.Source, "audio/wav", Path.GetFileName(path), path, Bytes: Wav(hertz));

    private static async Task WriteWavAsync(ProjectSession s, string path, double hertz)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(s, path))!);
        await File.WriteAllBytesAsync(At(s, path), Wav(hertz));
    }

    private async Task StepAsync(ProjectSession s, string path, string mode, string step, Func<Exception> fault)
    {
        TxImportJournal.AfterStep.Value = at => { if (at == step) throw fault(); };
        try { await ImportAsync(s, path, mode, Path.Combine(work, "fresh")); }
        finally { TxImportJournal.AfterStep.Value = null; }
    }
}
