using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Plugins.Package;
using Ample.Storage.Package;
using Ample.Storage.Projects;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Server.Tests;

/// <summary>Songs with trackers in an <c>.ampletx</c>: the module, its texts and its samples come back as they were, in the places where the tracker looks for them.</summary>
public sealed class TrackerPackageTests : IAsyncLifetime
{
    private const string Two = """
        composition "t" { ample 4  tempo 125  master-seed 1 }
        tracker a {
          file trackers/tune.it
        }
        tracker b {
          file trackers/tiny.ampletracker
        }
        mixer mix {
          from a.audio -> audio1
          from b.audio -> audio2
        }
        master m {
          from mix.audio -> audio
        }

        """;

    private const string Notes = "midi-clip n {\n  bars 1\n  notes 1:0:1:60:100 1:1:1:62:100\n}\n";
    private const string Master = "master m {\n  from t.audio -> audio\n}\n";

    // the three files that tiny.ampletracker names, by their place next to it
    private static readonly string[] Samples = ["trackers/samples/pluck.wav", "trackers/samples/saw.wav", "trackers/samples/tick.wav"];

    private readonly string work = Path.Combine(Path.GetTempPath(), "ample-trackerpkg-" + Guid.NewGuid().ToString("N"));
    private readonly List<ProjectSession> open = [];

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(work);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        foreach (ProjectSession session in open) await session.DisposeAsync();
        try { Directory.Delete(work, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    [Theory]
    [Trait("Tracker", "P-01")]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Speed", "Slow")]
    public async Task A_song_with_a_module_and_a_tracker_text_comes_back_the_same(bool compressed)
    {
        ProjectSession from = await ProjectAsync("from", "tiny");
        byte[] module = TrackerSongs.ModuleFile(s => s.Format == TrackerFormat.It);
        await File.WriteAllBytesAsync(At(from, "trackers/tune.it"), module);
        await File.WriteAllTextAsync(At(from, "song.amplet"), Two);
        (string package, string? sound) = await ExportAsync(from, "full", compressed);
        Assert.NotNull(sound);
        Assert.Equal(compressed, package.EndsWith(".zip", StringComparison.Ordinal));

        ProjectSession to = await ImportNewAsync(from, package, "back");
        Assert.Equal(module, await File.ReadAllBytesAsync(At(to, "trackers/tune.it")));
        Assert.Equal(await File.ReadAllBytesAsync(At(from, "trackers/tiny.ampletracker")), await File.ReadAllBytesAsync(At(to, "trackers/tiny.ampletracker")));
        Assert.Equal(Two, await File.ReadAllTextAsync(At(to, "song.amplet")));
        foreach (string sample in Samples) Assert.Equal(await File.ReadAllBytesAsync(At(from, sample)), await File.ReadAllBytesAsync(At(to, sample)));
        Assert.Equal(sound, (await PrepareAsync(to, "full")).MasterDataId);   // the id of a sound is the hash of its bytes
    }

    [Fact]
    [Trait("Tracker", "P-02")]
    [Trait("Speed", "Slow")]
    public async Task A_package_holds_the_module_the_text_and_every_sample_once()
    {
        ProjectSession from = await ProjectAsync("from", "tiny", "two");
        await File.WriteAllBytesAsync(At(from, "trackers/tune.it"), TrackerSongs.ModuleFile(s => s.Format == TrackerFormat.It));
        // two texts name the same three samples
        await File.WriteAllTextAsync(At(from, "song.amplet"), Two.Replace(
            "mixer mix {", "tracker c {\n  file trackers/two.ampletracker\n}\nmixer mix {\n  from c.audio -> audio3", StringComparison.Ordinal));
        (string package, _) = await ExportAsync(from, "full");
        string[] entries = [.. TxImport.Open(from, package).Entries.Where(e => e.Role == AmpleTx.Roles.Source).Select(e => e.Path).Order(StringComparer.Ordinal)];
        string[] wanted = [.. Samples, "trackers/tiny.ampletracker", "trackers/tune.it", "trackers/two.ampletracker"];
        Assert.Equal(wanted.Order(StringComparer.Ordinal), entries);   // sine.ogg, kick.wav and tick.flac lie there too, and nothing plays them
    }

    [Fact]
    [Trait("Tracker", "P-03")]
    public async Task A_derived_package_cut_at_a_lane_holds_the_lane_and_no_tracker()
    {
        ProjectSession from = await ProjectAsync("from", "tiny");
        await File.WriteAllTextAsync(At(from, "song.amplet"), TrackerSongs.Song("tiny", "  lanes lane1=1 lane2=2+3\n", more: Master.Replace("t.audio", "t.lane1", StringComparison.Ordinal)));
        TxPrepared prepared = await PrepareAsync(from, "derived");
        TxDerivedAsset lane = Assert.Single(prepared.DerivedAssets);
        Assert.Equal(("t", "lane1", false), (lane.Cut.Block, lane.Cut.Port, lane.Frozen));
        Assert.DoesNotContain("tracker t", prepared.SongText, StringComparison.Ordinal);

        TxPackage package = TxImport.Open(from, await WriteAsync(from, prepared));
        Assert.DoesNotContain(package.Entries, e => e.Path.StartsWith("trackers/", StringComparison.Ordinal));
        TxEntry stem = Assert.Single(package.Entries, e => e.Role == AmpleTx.Roles.Derived);
        Assert.Equal(lane.Sha256, stem.Sha256);
    }

    [Fact]
    [Trait("Tracker", "P-04")]
    public async Task An_export_refuses_a_sample_that_is_gone_unless_the_song_says_it_stays_silent()
    {
        ProjectSession from = await ProjectAsync("from", "tiny");
        File.Delete(At(from, "trackers/samples/tick.wav"));
        await File.WriteAllTextAsync(At(from, "song.amplet"), TrackerSongs.Song("tiny", more: Master));
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => PrepareAsync(from, "full"));
        Assert.Equal("AMP5817", refused.DiagnosticCode);
        Assert.Contains("samples/tick.wav", refused.Message, StringComparison.Ordinal);

        await File.WriteAllTextAsync(At(from, "quiet.amplet"), TrackerSongs.Song("tiny", "  missing silent\n", more: Master));
        TxPrepared quiet = await PrepareAsync(from, "full", "quiet.amplet");
        Assert.Contains(quiet.Warnings, w => w.Contains("samples/tick.wav", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Tracker", "P-04")]
    public async Task An_import_says_which_sample_a_package_lacks()
    {
        ProjectSession to = await ProjectAsync("to");
        TxPackage package = Package(TrackerSongs.Song("tiny", more: Master), [Text("tiny"), Wav("pluck"), Wav("saw")]);
        JsonNode lacks = Assert.Single(TxImport.Compare(to, package, to.Root), d => d!["code"]!.GetValue<string>() == "AMP5817")!;
        Assert.Equal("warning", lacks["severity"]!.GetValue<string>());
        Assert.Contains("tick.wav", lacks.ToJsonString(), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tracker", "P-05")]
    [InlineData("../x.it")]
    [InlineData("trackers/../../x.it")]
    [InlineData(".ample/x.it")]
    public async Task A_module_that_wants_to_go_outside_the_project_is_refused(string path)
    {
        ProjectSession to = await ProjectAsync("to");
        byte[] module = TrackerSongs.ModuleFile(s => s.Format == TrackerFormat.It);
        string made = Path.Combine(work, "made", "inner");
        await Assert.ThrowsAnyAsync<AmpleException>(async () =>
        {
            TxPackage package = Package(TrackerSongs.Song("tiny", more: Master), [new TxSource(path, AmpleTx.Roles.Source, "application/octet-stream", "x.it", path, Bytes: module)]);
            await TxImport.ApplyAsync(to, package, NewProject(made), CancellationToken.None);
        });
        Assert.Empty(Directory.GetFiles(work, "x.it", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task When_the_place_of_a_sample_is_taken_the_tracker_moves_with_all_its_samples()
    {
        ProjectSession to = await ProjectAsync("to");
        Directory.CreateDirectory(At(to, "trackers/samples"));
        await File.WriteAllTextAsync(At(to, "trackers/samples/saw.wav"), "another file");
        TxPackage package = Package(TrackerSongs.Song("tiny", more: Master), [Text("tiny"), Wav("pluck"), Wav("saw"), Wav("tick")]);
        await TxImport.ApplyAsync(to, package, Into(to), CancellationToken.None);

        string song = await File.ReadAllTextAsync(At(to, "in.amplet"));
        Assert.Contains("file imported/pkg/trackers/tiny.ampletracker", song, StringComparison.Ordinal);
        Assert.Equal(TrackerSongs.Text("tiny"), await File.ReadAllTextAsync(At(to, "imported/pkg/trackers/tiny.ampletracker")));   // the text itself never changes
        string[] names = ["pluck", "saw", "tick"];
        foreach (string name in names) Assert.Equal(Bytes(name), await File.ReadAllBytesAsync(At(to, $"imported/pkg/trackers/samples/{name}.wav")));
        Assert.Equal("another file", await File.ReadAllTextAsync(At(to, "trackers/samples/saw.wav")));
        Assert.NotNull((await PrepareAsync(to, "full", "in.amplet")).MasterDataId);
    }

    [Fact]
    public async Task A_tracker_goes_to_the_chosen_folder_with_all_its_samples()
    {
        ProjectSession to = await ProjectAsync("to");
        Directory.CreateDirectory(At(to, "sounds"));
        await File.WriteAllBytesAsync(At(to, "sounds/saw.wav"), Bytes("saw"));   // the same sound under another name: the tracker still finds its own next to it
        using TxPackage p = Package("composition \"t\" { ample 4  tempo 125  master-seed 1 }\ntracker t {\n  file trackers/tiny.ampletracker\n}\n" + Master,
            [Text("tiny"), Wav("pluck"), Wav("saw"), Wav("tick")]);
        await TxImport.ApplyAsync(to, p, Into(to) with { SamplesFolder = "music/new" }, CancellationToken.None);
        Assert.Contains("file music/new/tiny.ampletracker\n", await File.ReadAllTextAsync(At(to, "in.amplet")), StringComparison.Ordinal);
        foreach (string sample in (string[])["pluck", "saw", "tick"]) Assert.True(File.Exists(At(to, $"music/new/samples/{sample}.wav")), sample);
        Assert.False(Directory.Exists(At(to, "trackers")));
        await PrepareAsync(to, "full", "in.amplet");
    }

    [Fact]
    public async Task Samples_a_tracker_finds_by_its_own_name_keep_their_place()
    {
        ProjectSession to = await ProjectAsync("to");
        TxSource own = new("t-samples/hat.wav", AmpleTx.Roles.Source, "audio/wav", "hat.wav", "t-samples/hat.wav", Bytes: Bytes("tick"));
        TxSource other = new("audio/b.wav", AmpleTx.Roles.Source, "audio/wav", "b.wav", "audio/b.wav", Bytes: Bytes("saw"));
        string song = "composition \"t\" { ample 4  tempo 125  master-seed 1 }\ntracker t {\n}\nimport-audio b at 1 for 1 {\n  file audio/b.wav\n}\n" + Master;
        using TxPackage p = Package(song, [own, other]);
        await TxImport.ApplyAsync(to, p, Into(to) with { SamplesFolder = "music/new" }, CancellationToken.None);
        Assert.True(File.Exists(At(to, "t-samples/hat.wav")));
        Assert.True(File.Exists(At(to, "music/new/b.wav")));
    }

    [Fact]
    public async Task A_sample_the_project_has_under_another_name_is_still_put_next_to_its_tracker()
    {
        ProjectSession to = await ProjectAsync("to");
        Directory.CreateDirectory(At(to, "own"));
        await File.WriteAllBytesAsync(At(to, "own/my-saw.wav"), Bytes("saw"));
        TxPackage package = Package(TrackerSongs.Song("tiny", more: Master), [Text("tiny"), Wav("pluck"), Wav("saw"), Wav("tick")]);
        await TxImport.ApplyAsync(to, package, Into(to), CancellationToken.None);
        Assert.Equal(Bytes("saw"), await File.ReadAllBytesAsync(At(to, "trackers/samples/saw.wav")));
        Assert.Contains("file trackers/tiny.ampletracker", await File.ReadAllTextAsync(At(to, "in.amplet")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Two_trackers_that_share_a_sample_both_find_it_when_one_of_them_moves()
    {
        ProjectSession to = await ProjectAsync("to");
        Directory.CreateDirectory(At(to, "trackers"));
        await File.WriteAllTextAsync(At(to, "trackers/tiny.ampletracker"), "tracker 1\n");   // only the place of the first text is taken
        string song = "composition \"t\" { ample 4  tempo 125  master-seed 1 }\n"
            + "tracker a {\n  file trackers/tiny.ampletracker\n}\ntracker b {\n  file trackers/two.ampletracker\n}\n"
            + "mixer mix {\n  from a.audio -> audio1\n  from b.audio -> audio2\n}\nmaster m {\n  from mix.audio -> audio\n}\n";
        JsonObject both = new() { ["usedBy"] = new JsonArray("a", "b") };
        string[] names = ["pluck", "saw", "tick"];
        TxSource[] shared = [.. names.Select(n => Wav(n) with { Info = both.DeepClone().AsObject() })];
        await TxImport.ApplyAsync(to, Package(song, [Text("tiny"), Text("two"), .. shared]), Into(to), CancellationToken.None);
        foreach (string name in names)
        {
            Assert.Equal(Bytes(name), await File.ReadAllBytesAsync(At(to, $"trackers/samples/{name}.wav")));
            Assert.Equal(Bytes(name), await File.ReadAllBytesAsync(At(to, $"imported/pkg/trackers/samples/{name}.wav")));
        }

        Assert.NotNull((await PrepareAsync(to, "full", "in.amplet")).MasterDataId);
    }

    private static string At(ProjectSession session, string path) => Path.Combine(session.Root, path.Replace('/', Path.DirectorySeparatorChar));

    [Theory]
    [InlineData(null, "<global> default_path=../Samples/\n")]
    [InlineData("music/new", "<global> default_path=../Samples/\n")]
    [InlineData(null, "<control> default_path=../Samples/\n")]
    [InlineData("music/new", "<control> default_path=../Samples/\n")]
    public async Task The_samples_of_an_sfz_map_go_where_the_map_looks_for_them(string? folder, string header)
    {
        ProjectSession to = await ProjectAsync("to");
        Directory.CreateDirectory(At(to, "own"));
        await File.WriteAllBytesAsync(At(to, "own/my-saw.wav"), Bytes("saw"));   // the project has the sound already, but the map does not look there
        const string Map = "#include \"map/keys.sfz\"\n<region> sample=pluck.wav key=62\n";
        static TxSource File_(string path, string? text, byte[]? bytes) =>
            new(path, AmpleTx.Roles.Source, text is null ? "audio/wav" : "text/plain", Path.GetFileName(path), path, Text: text, Bytes: bytes);
        using TxPackage p = Package("composition \"t\" { ample 4  tempo 125  master-seed 1 }\npiano t {\n  set kit/Programs/i.sfz\n  from n.notes -> notes\n}\n" + Notes + Master,
        [
            File_("kit/Programs/i.sfz", Map, null),
            File_("kit/Programs/map/keys.sfz", header + "<region> sample=saw.wav key=60\n", null),
            File_("kit/Samples/saw.wav", null, Bytes("saw")),
            File_("kit/Samples/pluck.wav", null, Bytes("pluck")),
        ]);
        await TxImport.ApplyAsync(to, p, Into(to) with { SamplesFolder = folder }, CancellationToken.None);
        string at = folder ?? "kit";
        Assert.Contains($"set {at}/Programs/i.sfz\n", await File.ReadAllTextAsync(At(to, "in.amplet")), StringComparison.Ordinal);
        Assert.Equal(Map, await File.ReadAllTextAsync(At(to, at + "/Programs/i.sfz")));
        Assert.Equal(Bytes("saw"), await File.ReadAllBytesAsync(At(to, at + "/Samples/saw.wav")));
        Assert.Equal(Bytes("pluck"), await File.ReadAllBytesAsync(At(to, at + "/Samples/pluck.wav")));
        Assert.True(File.Exists(At(to, at + "/Programs/map/keys.sfz")));
        await PrepareAsync(to, "full", "in.amplet");   // it builds
    }

    // security finding 271: what an import keeps of a map is the files, not every way the map writes their paths
    [Theory]
    [InlineData("<control>", 200_000)]
    [InlineData("<global>", 200_000)]
    [InlineData("<control>", 4_000)]
    [InlineData("<global>", 4_000)]
    public void The_paths_of_an_sfz_map_do_not_fill_the_memory_of_an_import(string header, int length)
    {
        string map = $"{header} default_path={string.Concat(Enumerable.Repeat("./", length / 2))}\n"
            + string.Concat(Enumerable.Range(0, 5_000).Select(i => $"<region>sample={i:x}/../saw.wav key=60\n"));
        using TxPackage p = Package("composition \"t\" { ample 4  tempo 125  master-seed 1 }\npiano t {\n  set kit/i.sfz\n  from n.notes -> notes\n}\n" + Notes + Master,
        [
            new("kit/i.sfz", AmpleTx.Roles.Source, "text/plain", "i.sfz", "kit/i.sfz", Text: map),
            new("kit/saw.wav", AmpleTx.Roles.Source, "audio/wav", "saw.wav", "kit/saw.wav", Bytes: Bytes("saw")),
        ]);
        Dictionary<string, TxImportItem> byPath = p.Entries.ToDictionary(TxTrackers.Logical, e => new TxImportItem { Entry = e });
        Assert.InRange(TxTrackers.MapPaths(p, new TxTrackers.PackagePaths(byPath), "kit/i.sfz").Sum(path => (long)path.Length), 0, 1_000);
    }

    // a map may write a name in other letters, and Linux needs a file for each; without a limit a package of 2 MB wrote gigabytes (security finding 272)
    [Theory]
    [InlineData(16, 1, "<control>", true)]
    [InlineData(17, 1, "<control>", false)]
    [InlineData(17, 1, "<global>", false)]
    [InlineData(4_000, 1, "<control>", false)]
    [InlineData(8, 2, "<control>", true)]
    [InlineData(8, 40, "<control>", false)]
    public async Task One_file_goes_to_a_few_places_at_most(int ways, int maps, string header, bool taken)
    {
        ProjectSession to = await ProjectAsync("to");
        static string Name(int i) => string.Concat("abcdefghijklmnop".Select((c, bit) => (i >> bit & 1) == 1 ? char.ToUpperInvariant(c) : c));
        Directory.CreateDirectory(At(to, "kit"));
        await File.WriteAllTextAsync(At(to, "kit/" + Name(0) + ".wav"), "another file");   // the places are taken, so all of them move
        for (int m = 0; m < maps; m++) await File.WriteAllTextAsync(At(to, $"kit/i{m}.sfz"), "another map");
        TxSource[] sources =
        [
            .. Enumerable.Range(0, maps).Select(m => new TxSource($"kit/i{m}.sfz", AmpleTx.Roles.Source, "text/plain", $"i{m}.sfz", $"kit/i{m}.sfz",
                Text: header + " default_path=./\n" + string.Concat(Enumerable.Range(m * ways, ways).Select(i => $"<region> sample={Name(i)}.wav key=60\n")))),
            new($"kit/{Name(0)}.wav", AmpleTx.Roles.Source, "audio/wav", "saw.wav", $"kit/{Name(0)}.wav", Bytes: Bytes("saw")),
        ];
        using TxPackage p = Package(
            "composition \"t\" { ample 4  tempo 125  master-seed 1 }\npiano t {\n  set kit/i0.sfz\n  from n.notes -> notes\n}\n" + Notes + Master, sources);
        Task Import() => TxImport.ApplyAsync(to, p, Into(to), CancellationToken.None);
        bool oneFile = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();   // there every way is the same file
        taken |= oneFile && ways <= TxTrackers.MaxPlaces;
        if (taken) await Import();
        else Assert.Contains("16 places", (await Assert.ThrowsAsync<AmpleException>(Import)).Message, StringComparison.Ordinal);
        string made = At(to, "imported");
        int files = Directory.Exists(made) ? Directory.GetFiles(made, "*.wav", SearchOption.AllDirectories).Length : 0;
        Assert.Equal(!taken ? 0 : oneFile ? 1 : ways * maps, files);   // every way finds its sample
    }

    [Fact]
    public async Task When_the_place_of_a_sample_is_taken_the_sfz_map_moves_with_all_its_samples()
    {
        ProjectSession to = await ProjectAsync("to");
        Directory.CreateDirectory(At(to, "kit"));
        await File.WriteAllTextAsync(At(to, "kit/saw.wav"), "another file");
        TxSource map = new("kit/i.sfz", AmpleTx.Roles.Source, "text/plain", "i.sfz", "kit/i.sfz", Text: "<region> sample=saw.wav key=60\n");
        TxSource saw = new("kit/saw.wav", AmpleTx.Roles.Source, "audio/wav", "saw.wav", "kit/saw.wav", Bytes: Bytes("saw"));
        using TxPackage p = Package("composition \"t\" { ample 4  tempo 125  master-seed 1 }\npiano t {\n  set kit/i.sfz\n  from n.notes -> notes\n}\n" + Notes + Master, [map, saw]);
        await TxImport.ApplyAsync(to, p, Into(to), CancellationToken.None);
        Assert.Contains("set imported/pkg/kit/i.sfz\n", await File.ReadAllTextAsync(At(to, "in.amplet")), StringComparison.Ordinal);
        Assert.Equal(Bytes("saw"), await File.ReadAllBytesAsync(At(to, "imported/pkg/kit/saw.wav")));
        Assert.Equal("another file", await File.ReadAllTextAsync(At(to, "kit/saw.wav")));
        await PrepareAsync(to, "full", "in.amplet");
    }

    private static byte[] Bytes(string sample) => File.ReadAllBytes(Path.Combine(TrackerSongs.Folder, "samples", sample + ".wav"));

    private static TxSource Text(string name) =>
        new($"trackers/{name}.ampletracker", AmpleTx.Roles.Source, "text/plain", name + ".ampletracker", $"trackers/{name}.ampletracker", Text: TrackerSongs.Text(name));

    private static TxSource Wav(string name) => new($"trackers/samples/{name}.wav", AmpleTx.Roles.Source, "audio/wav", name + ".wav", $"trackers/samples/{name}.wav", Bytes: Bytes(name));

    private TxPackage Package(string song, TxSource[] files)
    {
        string path = Path.Combine(work, "pkg.ampletx");
        TxWriter.Write(path, "full", new JsonObject(), [new TxSource("song.amplet", AmpleTx.Roles.Song, "text/plain", "song.amplet", "song.amplet", Text: song), .. files]);
        return TxPackage.Open(path);
    }

    private static TxImportRequest Into(ProjectSession to) => new("pkg.ampletx", "convert", to.Root, null, null, "in.amplet", false, null);

    private static TxImportRequest NewProject(string folder) => new("pkg.ampletx", "new-project", null, folder, null, null, false, null);

    private static async Task<TxPrepared> PrepareAsync(ProjectSession s, string mode, string song = "song.amplet") =>
        await TxExport.PrepareAsync(s, new TxExportRequest(song, mode, false, false, null, null), CancellationToken.None);

    // the zip when there is one: the package next to it is the same
    private static async Task<string> WriteAsync(ProjectSession s, TxPrepared prepared)
    {
        JsonObject written = await TxExport.WriteAsync(s, prepared, CancellationToken.None);
        return At(s, (written["zip"] ?? written["path"])!.GetValue<string>());
    }

    private static async Task<(string Package, string? Sound)> ExportAsync(ProjectSession s, string mode, bool compressed = false)
    {
        TxPrepared prepared = await TxExport.PrepareAsync(s, new TxExportRequest("song.amplet", mode, false, compressed, null, null), CancellationToken.None);
        return (await WriteAsync(s, prepared), prepared.MasterDataId);
    }

    private async Task<ProjectSession> ImportNewAsync(ProjectSession from, string package, string name)
    {
        string folder = Path.Combine(work, name);
        await TxImport.ApplyAsync(from, TxImport.Open(from, package), NewProject(folder), CancellationToken.None);
        return await OpenAsync(folder);
    }

    private async Task<ProjectSession> ProjectAsync(string name, params string[] texts)
    {
        string folder = Path.Combine(work, name);
        using (await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, name, null, CancellationToken.None))
        {
        }

        if (texts.Length > 0) TrackerSongs.CopyTo(folder, texts);
        return await OpenAsync(folder);
    }

    private async Task<ProjectSession> OpenAsync(string folder)
    {
        ProjectSession session = await ProjectSession.OpenAsync(new ServerOptions(folder, RepoRoot.Folder, LibraryHome: folder + "-library"), new EventBus(), CancellationToken.None);
        open.Add(session);
        return session;
    }
}
