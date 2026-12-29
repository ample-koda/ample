using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Plugins.Package;
using Ample.Storage.Package;
using Ample.Storage.Projects;
using Ample.Testing;

namespace Ample.Server.Tests;

/// <summary>
/// The findings of the review of the package format (plan/ampletx-review/REVIEW.md): each test says how it should be, and carries the number of its finding.
/// What the repair added on top of the review is in <c>TxReviewTests.Repair.cs</c>.
/// </summary>
public sealed partial class TxReviewTests : IAsyncLifetime
{
    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n"
        + "import-audio a at 1 for 2 {\n  file audio/a.wav\n}\nreverb room {\n  from a.audio -> audio\n}\n"
        + "mixer mix {\n  from room.audio -> audio1\n}\nmaster m {\n  from mix.audio -> audio\n}\n";

    private readonly string work = Path.Combine(Path.GetTempPath(), "ample-txreview-" + Guid.NewGuid().ToString("N"));
    private readonly List<ProjectSession> sessions = [];

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(work);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        foreach (ProjectSession session in sessions) await session.DisposeAsync();
        try { Directory.Delete(work, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // ---- TXR-01: what an approval of FLAC stands for ----

    [FfmpegTheory]
    [InlineData("sample")]
    [InlineData("module")]
    [InlineData("project")]
    public async Task TXR01_an_approval_of_FLAC_is_not_valid_for_other_sound(string change)
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string song = Song;
        if (change == "module")
        {
            Directory.CreateDirectory(At(s, "modules"));
            await File.WriteAllTextAsync(At(s, "modules/hall.module"), Module(20));
            song = Song.Replace("reverb room {\n  from a.audio -> audio\n}\n", "use hall as h {\n  from a.audio -> sound\n}\n", StringComparison.Ordinal)
                .Replace("from room.audio", "from h.audio", StringComparison.Ordinal);
        }

        await File.WriteAllTextAsync(At(s, "song.amplet"), song);
        TxPrepared before = await PrepareAsync(s, "derived");
        FlacPreview test = await TxFlac.PreviewAsync(s, before, TxFlac.Ask(), CancellationToken.None);
        TxFlac.Approve(s, test.Id);

        ProjectSession then = s;
        if (change == "sample") await File.WriteAllBytesAsync(At(s, "audio/a.wav"), Wav(330));
        if (change == "module") await File.WriteAllTextAsync(At(s, "modules/hall.module"), Module(90));
        if (change == "project")
        {
            then = await ProjectAsync("two", 330);
            await File.WriteAllTextAsync(At(then, "song.amplet"), song);
        }

        TxPrepared after = await TxExport.PrepareAsync(then, new TxExportRequest("song.amplet", "derived", false, false, null, "x", false, true, test.Id), CancellationToken.None);
        Assert.NotEqual(before.DerivedAssets.Select(a => a.Sha256), after.DerivedAssets.Select(a => a.Sha256));   // the sound did change
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => TxExport.WriteAsync(then, after, CancellationToken.None));
        Assert.Equal("AMP5460", refused.DiagnosticCode);
    }

    // ---- TXR-02: one state from the build to the package ----

    [Fact]
    public async Task TXR02_a_file_that_changes_after_the_build_stops_the_export()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        TxPrepared prepared = await PrepareAsync(s, "full");
        await File.WriteAllBytesAsync(At(s, "audio/a.wav"), Wav(330));
        await Assert.ThrowsAsync<AmpleException>(() => TxExport.WriteAsync(s, prepared, CancellationToken.None));   // else the manifest names the old bytes and the entry has the new
    }

    // ---- TXR-03: an import happens whole or not at all ----

    [Theory]
    [InlineData("anyway")]
    [InlineData("new-project")]
    public async Task TXR03_a_damaged_file_halfway_leaves_the_project_as_it_was(string mode)
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string path = Write([Source("data/a.txt", "good\n"), Source("data/b.txt", "bad!\n")], "composition \"x\" { ample 4  tempo 100 }\n");
        await File.WriteAllTextAsync(path, (await File.ReadAllTextAsync(path)).Replace("|bad!", "|BAD!", StringComparison.Ordinal));
        string[] before = Files(s.Root);
        string fresh = Path.Combine(work, "fresh");
        await Assert.ThrowsAsync<AmpleException>(() => ImportAsync(s, path, mode, folder: fresh));
        Assert.Equal(before, Files(s.Root));
        Assert.False(Directory.Exists(fresh) && Files(fresh).Length > 0, "the new project is half there");
    }

    [Fact]
    public async Task TXR03_a_cancelled_import_stops_and_leaves_nothing()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string path = Write([Source("data/a.txt", "a\n")], "composition \"x\" { ample 4  tempo 100 }\n", "in.amplet");
        string[] before = Files(s.Root);
        using TxPackage p = TxPackage.Open(path);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => TxImport.ApplyAsync(s, p, Request(path, "anyway"), new CancellationToken(true)));
        Assert.Equal(before, Files(s.Root));
    }

    [Fact]
    public async Task TXR03_a_record_that_cannot_be_written_is_no_failed_import_with_all_files_in_place()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        await File.WriteAllTextAsync(At(s, ".ample/imports"), "in the way");
        string path = Write([Source("data/a.txt", "a\n")], "composition \"x\" { ample 4  tempo 100 }\n", "in.amplet");
        string[] before = Files(s.Root);
        Exception? thrown = await Record.ExceptionAsync(() => ImportAsync(s, path, "anyway"));
        if (thrown is not null) Assert.Equal(before, Files(s.Root));   // refused whole, or done and said so
    }

    // ---- TXR-04: a mode that changes no references does not need one changed ----

    [Theory]
    [InlineData("pack")]
    [InlineData("moved")]
    public async Task TXR04_import_anyway_never_leaves_the_song_without_its_file(string kind)
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string name = kind == "pack" ? "pack:nobody/has-this.wav" : "audio/elsewhere.wav";
        TxSource file = kind == "pack"
            ? new("packs/nobody/has-this.wav", AmpleTx.Roles.Source, "audio/wav", "has-this.wav", name, Bytes: Wav(440), Info: new JsonObject { ["kind"] = "pack" })
            : new(name, AmpleTx.Roles.Source, "audio/wav", "elsewhere.wav", name, Bytes: Wav(220));   // the project has these bytes at audio/a.wav
        string path = Write([file], Song.Replace("audio/a.wav", name, StringComparison.Ordinal), "in.amplet");
        using TxPackage p = TxPackage.Open(path);
        JsonObject plan = TxImport.Plan(s, p, Request(path, "anyway"));
        Task<JsonObject> Import() => TxImport.ApplyAsync(s, p, Request(path, "anyway"), CancellationToken.None);
        if (plan["options"]!["anyway"]!.GetValue<bool>())
        {
            await Import();
            await PrepareAsync(s, "full", "in.amplet");   // builds, or says what is missing
        }
        else
        {
            await Assert.ThrowsAsync<AmpleException>(Import);   // what is not offered is refused too
        }
    }

    // ---- TXR-05: only references are rewritten ----

    [Fact]
    public async Task TXR05_moving_a_file_out_of_the_folder_audio_leaves_the_port_audio_alone()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string path = Write([new TxSource("audio/a.wav", AmpleTx.Roles.Source, "audio/wav", "a.wav", "audio/a.wav", Bytes: Wav(330))], Song, "in.amplet");
        await ImportAsync(s, path, "convert");
        string text = await File.ReadAllTextAsync(At(s, "in.amplet"));
        Assert.Contains("file imported/pkg/audio/a.wav", text, StringComparison.Ordinal);
        Assert.Contains("from a.audio -> audio\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public void TXR05_words_in_quotes_and_after_code_are_no_references()
    {
        string text = "speech v {\n  text \"play the audio now\"\n}\nimport-audio a {\n  file audio/a.wav   # from audio of the band\n}\n";
        string expected = text.Replace("file audio/a.wav", "file imported/p/audio/a.wav", StringComparison.Ordinal);
        Assert.Equal(expected, TxImport.Rewrite(text, [("audio/a.wav", "imported/p/audio/a.wav"), ("audio", "imported/p/audio")]));
    }

    // ---- TXR-06: every file has a place of its own ----

    [Theory]
    [InlineData("override")]
    [InlineData("two packs")]
    [InlineData("twice")]
    public async Task TXR06_two_files_are_never_planned_for_one_place(string kind)
    {
        ProjectSession s = await ProjectAsync("one", 220);
        Dictionary<string, string>? chosen = null;
        TxSource[] files = [Source("data/a.txt", "a\n"), Source("data/b.txt", "b\n")];
        if (kind == "override") chosen = new() { ["data/a.txt"] = "x/same.txt", ["data/b.txt"] = "x/same.txt" };
        if (kind == "two packs") files = [Pack("packs/one/Piano.sf2", 1), Pack("packs/two/Piano.sf2", 2)];
        if (kind == "twice") files = [new("audio/a.wav", AmpleTx.Roles.Source, "audio/wav", "a.wav", "audio/a.wav", Bytes: Wav(330))];
        string path = Write(files, "composition \"x\" { ample 4  tempo 100 }\n", "in.amplet");
        if (kind == "twice") await ImportAsync(s, path, "convert");   // the same package again: its file already has its other place
        using TxPackage p = TxPackage.Open(path);
        List<TxImportItem> items = TxImport.PlanItems(s, p, s.Root, true, Request(path, "convert") with { Overrides = chosen });
        string[] places = [.. items.Where(i => i.Action is "extract" or "relocate").Select(i => i.Destination)];
        Assert.Equal(places.Distinct(StringComparer.OrdinalIgnoreCase), places);
        Assert.DoesNotContain(places, place => File.Exists(At(s, place)));
    }

    [Fact]
    public async Task TXR06_another_place_for_a_FLAC_input_changes_the_song()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        TxSource flac = new("derived/x.flac", AmpleTx.Roles.Derived, "audio/flac", "x.flac", "a.audio", Bytes: [1, 2, 3],
            Info: new JsonObject { ["codec"] = "flac", ["decodedPath"] = "derived/x.wav" });
        string path = Write([flac], "composition \"x\" { ample 4  tempo 100 }\n", "in.amplet");
        using TxPackage p = TxPackage.Open(path);
        List<TxImportItem> items = TxImport.PlanItems(s, p, s.Root, true, Request(path, "convert") with { Overrides = new Dictionary<string, string> { ["derived/x.flac"] = "stems/y.wav" } });
        Assert.Contains(("derived/x.wav", "stems/y.wav"), TxImport.References(items));
    }

    // ---- TXR-07: the settings of the plugins of the project ----

    [Fact]
    public async Task TXR07_own_plugin_settings_do_not_stop_an_import_and_their_name_is_not_rewritten()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        await File.WriteAllTextAsync(At(s, ".ample/plugin-settings.json"), "{\"mine\":{\"a\":1}}\n");
        TxSource settings = new("settings/plugin-settings.json", AmpleTx.Roles.Settings, "text/plain", "plugin-settings.json", ".ample/plugin-settings.json", Text: "{\"theirs\":{\"b\":2}}\n");
        string path = Write([settings], "composition \"x\" { ample 4  tempo 100 }\n", "in.amplet");
        using TxPackage p = TxPackage.Open(path);
        JsonObject plan = TxImport.Plan(s, p, Request(path, "anyway"));
        Assert.True(plan["options"]!["anyway"]!.GetValue<bool>(), "import anyway is refused");
        Assert.DoesNotContain("settings becomes", plan["conversions"]!.ToJsonString(), StringComparison.Ordinal);
    }

    // ---- TXR-08: a Derived package asks only for what is left in it ----

    [Fact]
    public async Task TXR08_the_manifest_of_a_Derived_package_lists_the_blocks_that_are_in_it()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        TxPrepared prepared = await PrepareAsync(s, "derived");
        JsonObject written = await TxExport.WriteAsync(s, prepared, CancellationToken.None);
        using TxPackage p = TxPackage.Open(At(s, written["path"]!.GetValue<string>()));
        string[] listed = [.. p.Manifest["dependencies"]!["blocks"]!.AsArray().Select(b => b!["name"]!.GetValue<string>())];
        string[] dropped = [.. p.Manifest["derived"]!["droppedBlocks"]!.AsArray().Select(b => b!.GetValue<string>())];
        Assert.NotEmpty(dropped);
        Assert.Empty(listed.Intersect(dropped));
    }

    // ---- TXR-09: the reader ----

    [Theory]
    [InlineData("version")]
    [InlineData("trailing")]
    [InlineData("same path")]
    [InlineData("same path but for case")]
    [InlineData("two songs")]
    [InlineData("encoding")]
    public void TXR09_a_package_that_cannot_be_right_is_refused_when_it_is_opened(string fault)
    {
        string path = Write([Source("data/a.txt", "a\n"), Source("data/b.txt", "b\n")], "composition \"x\" { ample 4  tempo 100 }\n");
        string text = File.ReadAllText(path);
        File.WriteAllText(path, fault switch
        {
            "version" => text.Replace("#AMPLETX 1", "#AMPLETX -7", StringComparison.Ordinal),
            "trailing" => text + "more\n",
            "same path" => text.Replace("data/b.txt", "data/a.txt", StringComparison.Ordinal),
            "same path but for case" => text.Replace("data/b.txt", "data/A.txt", StringComparison.Ordinal),
            "two songs" => text.Replace("\"path\":\"data/b.txt\",\"role\":\"source\"", "\"path\":\"data/b.txt\",\"role\":\"song\"", StringComparison.Ordinal),
            _ => text.Replace("\"path\":\"data/b.txt\",\"role\":\"source\",\"encoding\":\"text\"", "\"path\":\"data/b.txt\",\"role\":\"source\",\"encoding\":\"rot13\"", StringComparison.Ordinal),
        });
        Assert.NotEqual(text, File.ReadAllText(path));
        Assert.Throws<AmpleException>(() => { using TxPackage p = TxPackage.Open(path); });
    }

    [Theory]
    [InlineData("""{"dependencies":{"blocks":[1]}}""")]
    [InlineData("""{"dependencies":{"renderers":[{}]}}""")]
    [InlineData("""{"dependencies":{"models":[{"file":"x"}]}}""")]
    [InlineData("""{"format":{"amplet":"four"}}""")]
    public async Task TXR09_a_manifest_with_other_kinds_of_values_is_a_damaged_package_and_no_error_of_the_program(string manifest)
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string path = Write([], "composition \"x\" { ample 4  tempo 100 }\n", "in.amplet", manifest);
        using TxPackage p = TxPackage.Open(path);
        Exception? thrown = Record.Exception(() => TxImport.Plan(s, p, Request(path, "anyway")));
        Assert.True(thrown is null or AmpleException, thrown?.GetType().Name);
    }

    // ---- TXR-10: the master that is taken out to be heard ----

    [Fact]
    public async Task TXR10_a_kept_master_is_checked_before_it_is_used_again()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string path = Write([new TxSource("master/m.wav", AmpleTx.Roles.Master, "audio/wav", "m.wav", "master", Bytes: Wav(440))], "composition \"x\" { ample 4  tempo 100 }\n");
        using TxPackage p = TxPackage.Open(path);
        await File.WriteAllBytesAsync(TxImport.MasterFile(s, p), Wav(330));
        Assert.Equal(Wav(440), await File.ReadAllBytesAsync(TxImport.MasterFile(s, p)));
    }

    // ---- TXR-11: temporary files ----

    [Fact]
    public async Task TXR11_an_export_that_is_refused_leaves_no_rendered_audio_behind()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        await TxExport.WriteAsync(s, await PrepareAsync(s, "derived"), CancellationToken.None);
        await Assert.ThrowsAsync<AmpleException>(async () => await TxExport.WriteAsync(s, await PrepareAsync(s, "derived"), CancellationToken.None));   // the name is taken
        Assert.Empty(Directory.GetDirectories(At(s, ".ample/tmp"), "tx-*"));
    }

    // ---- TXR-12: two files whose names differ only in case (Linux) ----

    [LinuxFact("two files whose names differ only in case")]
    public async Task TXR12_files_that_differ_only_in_case_both_go_in()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        await File.WriteAllBytesAsync(At(s, "audio/A.wav"), Wav(330));
        await File.WriteAllTextAsync(At(s, "song.amplet"), Song.Replace(
            "mixer mix {", "import-audio b at 1 for 2 {\n  file audio/A.wav\n}\nmixer mix {\n  from b.audio -> audio2", StringComparison.Ordinal));
        TxPrepared prepared = await PrepareAsync(s, "full");
        Assert.Equal(["audio/A.wav", "audio/a.wav"], prepared.Assets.Select(a => a.EntryPath));
    }

    // ---- TXR-13: a Derived song sounds as the song it was made from ----

    [Theory]
    [InlineData("plain")]
    [InlineData("later")]
    [InlineData("disabled")]
    [InlineData("same name")]
    [InlineData("tempo")]
    [InlineData("sidechain")]
    public async Task TXR13_a_Derived_song_builds_to_the_same_sound(string kind)
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string more = "import-audio b at 3 for 2 {\n  file audio/a.wav\n}\ndelay echo {\n  from b.audio -> audio\n}\n";
        string song = kind switch
        {
            "later" => Song.Replace("mixer mix {", more + "mixer mix {\n  from echo.audio -> audio2", StringComparison.Ordinal),
            "disabled" => Song.Replace("mixer mix {", more + "mixer mix {\n  from echo.audio -> audio2 disabled", StringComparison.Ordinal),
            "same name" => Song.Replace("mixer mix {", "import-audio derived_room at 1 for 2 {\n  file audio/a.wav\n}\nmixer mix {\n  from derived_room.audio -> audio2", StringComparison.Ordinal),
            "tempo" => Song.Replace("tempo 120", "tempo 120  tempo 90 at 2", StringComparison.Ordinal)
                .Replace("mixer mix {", more + "mixer mix {\n  from echo.audio -> audio2", StringComparison.Ordinal),
            "sidechain" => Song
                .Replace("mixer mix {", more + "compressor press {\n  from room.audio -> audio\n  from echo.audio -> key\n}\nmixer mix {", StringComparison.Ordinal)
                .Replace("from room.audio -> audio1", "from press.audio -> audio1", StringComparison.Ordinal),
            _ => Song,
        };
        await File.WriteAllTextAsync(At(s, "song.amplet"), song);
        TxPrepared prepared = await PrepareAsync(s, "derived");
        byte[] original = Sound(s, prepared);
        JsonObject written = await TxExport.WriteAsync(s, prepared, CancellationToken.None);
        string fresh = Path.Combine(work, "fresh");
        await ImportAsync(s, At(s, written["path"]!.GetValue<string>()), "new-project", folder: fresh);
        ProjectSession back = await OpenAsync(fresh);
        byte[] again = Sound(back, await PrepareAsync(back, "full"));
        int shared = Math.Min(original.Length, again.Length);
        Assert.True(Largest(original, again) == 0, $"largest difference {Largest(original, again)} of 65535");
        Assert.True(original.AsSpan(shared).IndexOfAnyExcept((byte)0) < 0 && again.AsSpan(shared).IndexOfAnyExcept((byte)0) < 0, "the longer one still sounds");
    }

    [Fact]
    public async Task TXR15_a_Derived_song_is_as_long_as_the_song_it_was_made_from()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        TxPrepared prepared = await PrepareAsync(s, "derived");
        JsonObject written = await TxExport.WriteAsync(s, prepared, CancellationToken.None);
        string fresh = Path.Combine(work, "fresh");
        await ImportAsync(s, At(s, written["path"]!.GetValue<string>()), "new-project", folder: fresh);
        ProjectSession back = await OpenAsync(fresh);
        Assert.Equal(Sound(s, prepared).Length, Sound(back, await PrepareAsync(back, "full")).Length);
    }

    // ---- TXR-14: an existing package is never overwritten ----

    [Fact]
    public void TXR14_the_writer_does_not_replace_a_package_that_appeared_meanwhile()
    {
        string path = Write([], "composition \"x\" { ample 4  tempo 100 }\n");
        string first = File.ReadAllText(path);
        Record.Exception(() => Write([], "composition \"other\" { ample 4  tempo 100 }\n"));
        Assert.Equal(first, File.ReadAllText(path));
    }

    // ---- helpers ----

    private static string At(ProjectSession session, string path) => Path.Combine(session.Root, path.Replace('/', Path.DirectorySeparatorChar));

    private static string[] Files(string root) => [.. Directory.GetFiles(root, "*", SearchOption.AllDirectories)
        .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).Where(f => !f.StartsWith(".ample/tmp/", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

    private static string Module(int percent) =>
        "module hall version 1.0\nample 4\ninput sound\noutput audio room.audio\n\nreverb room {\n  mix " + percent + "\n  from in.sound -> audio\n}\n";

    private static TxSource Source(string path, string text) => new(path, AmpleTx.Roles.Source, "text/plain", Path.GetFileName(path), path, Text: text);

    private static TxSource Pack(string path, byte value) =>
        new(path, AmpleTx.Roles.Source, "audio/x-soundfont", "Piano.sf2", "pack:" + path["packs/".Length..], Bytes: [value, 0, value], Info: new JsonObject { ["kind"] = "pack" });

    private string Write(TxSource[] files, string song, string name = "song.amplet", string manifest = "{}")
    {
        string path = Path.Combine(work, "pkg.ampletx");
        TxWriter.Write(path, "full", (JsonObject)JsonNode.Parse(manifest)!, [new TxSource(name, AmpleTx.Roles.Song, "text/plain", name, name, Text: song), .. files]);
        return path;
    }

    private static TxImportRequest Request(string path, string mode, string? folder = null) =>
        new(path, mode, null, mode == "new-project" ? folder : null, null, null, false, null);

    private static async Task ImportAsync(ProjectSession s, string path, string mode, string? folder = null)
    {
        using TxPackage p = TxPackage.Open(path);
        await TxImport.ApplyAsync(s, p, Request(path, mode, folder), CancellationToken.None);
    }

    private static Task<TxPrepared> PrepareAsync(ProjectSession s, string mode, string song = "song.amplet") =>
        TxExport.PrepareAsync(s, new TxExportRequest(song, mode, false, false, null, null), CancellationToken.None);

    private static byte[] Sound(ProjectSession s, TxPrepared prepared)
    {
        using Stream data = ((ITxProject)s).Bank.OpenData(prepared.MasterDataId!);
        using MemoryStream held = new();
        data.CopyTo(held);
        return held.ToArray();
    }

    private static int Largest(byte[] a, byte[] b)
    {
        int most = 0;
        for (int i = 44; i + 1 < Math.Min(a.Length, b.Length); i += 2) most = Math.Max(most, Math.Abs(BitConverter.ToInt16(a, i) - BitConverter.ToInt16(b, i)));
        return most;
    }

    // two seconds of a sine, 16 bits, stereo
    private static byte[] Wav(double hertz)
    {
        const int Frames = 88200;
        using MemoryStream m = new();
        using BinaryWriter w = new(m);
        w.Write("RIFF"u8); w.Write(36 + (Frames * 4)); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(44100); w.Write(44100 * 4);
        w.Write((short)4); w.Write((short)16);
        w.Write("data"u8); w.Write(Frames * 4);
        for (int i = 0; i < Frames; i++)
        {
            short v = (short)(8000 * Math.Sin(2 * Math.PI * hertz * i / 44100));
            w.Write(v); w.Write(v);
        }

        return m.ToArray();
    }

    private async Task<ProjectSession> ProjectAsync(string name, double hertz)
    {
        string folder = Path.Combine(work, name);
        using (await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, name, null, CancellationToken.None)) { }
        Directory.CreateDirectory(Path.Combine(folder, "audio"));
        await File.WriteAllBytesAsync(Path.Combine(folder, "audio", "a.wav"), Wav(hertz));
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), Song);
        return await OpenAsync(folder);
    }

    private async Task<ProjectSession> OpenAsync(string folder)
    {
        ProjectSession session = await ProjectSession.OpenAsync(new ServerOptions(folder, RepoRoot.Folder, LibraryHome: folder + "-library"), new EventBus(), CancellationToken.None);
        sessions.Add(session);
        return session;
    }
}
