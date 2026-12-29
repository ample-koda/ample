using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Plugins.Package;
using Ample.Storage.Package;
using Ample.Storage.Projects;
using Ample.Testing;

namespace Ample.Server.Tests;

/// <summary>
/// A song with a plugin block in an <c>.ampletx</c>: the export names the block and carries its sound, a computer without the plugin plays it, and a block that is changed there
/// still needs the plugin. The plugin here is a renderer of the test, so this holds the way of the sound and not a real plugin.
/// </summary>
[Collection("Plugin host")]
public sealed class PluginPackageTests : IAsyncLifetime
{
    private const string Id = "maker.tone";

    private const string Song = """
        composition "t" { ample 4  tempo 120  master-seed 1 }
        midi-clip n at 1 for 2 {
          notes {
            note C3  at 1:0  len 1  vel 100
            note E3  at 1:1  len 1  vel 100
          }
          bars 2
        }
        plugin-instrument p {
          plugin "maker.tone"
          version "1"
          from n.notes -> notes
        }
        master m {
          from p.audio -> audio
        }

        """;

    private readonly string work = Path.Combine(Path.GetTempPath(), "ample-pluginpkg-" + Guid.NewGuid().ToString("N"));
    private readonly List<ProjectSession> open = [];
    private readonly IPluginInstrumentHost? before = PluginInstrumentRenderer.Host;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(work);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        PluginInstrumentRenderer.Host = before;
        foreach (ProjectSession session in open) await session.DisposeAsync();
        try { Directory.Delete(work, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // a plugin that gives one tone, with what the real host keeps of it
    private sealed class Tone(bool notes = true) : IPluginInstrumentHost, IBlockRenderer
    {
        public IReadOnlyCollection<string> Installed => [Id];

        public string BlockType => "plugin-instrument";

        public string Version => "1.0.0";

        public string Determinism => "unverified";

        public string ToolprintJson => "{\"plugin\":\"maker.tone\"}";

        string IBlockRenderer.Id => "plugin." + Id;

        public PluginSchema? Schema(string id, string requirement) => null;

        public IBlockRenderer RendererFor(BlockNode block) => this;

        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken)
        {
            short[] tone = new short[request.BarCount * request.SamplesPerBar];
            for (int i = 0; i < tone.Length; i++) tone[i] = (short)(8000 * Math.Sin(i * 0.05));
            PluginToolprints.Write(request.ProjectRoot, Id, new StoredToolprint(Id, "plugin." + Id, "1.0.0", "unverified", ToolprintJson, "Tone", "1.0.0"));
            IReadOnlyList<RenderOutput> made = [new RenderOutput("audio", Wav.Encode(tone, request.SampleRate, cancellationToken: cancellationToken))];
            return ValueTask.FromResult(notes ? PluginSounds.Noted(request, made) : made);
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_song_with_a_plugin_block_plays_where_the_plugin_is_not()
    {
        ProjectSession from = await ProjectAsync("from");
        PluginInstrumentRenderer.Host = new Tone();
        TxPrepared prepared = await PrepareAsync(from);
        TxPluginBlock block = Assert.Single(prepared.PluginBlocks);
        Assert.Equal(("p", Id, "audio"), (block.Block, block.Plugin, Assert.Single(block.Sounds).Role));
        Assert.Contains(prepared.Warnings, w => w.Contains("p (maker.tone)", StringComparison.Ordinal) && w.Contains("sound is in the package", StringComparison.Ordinal));
        string? sound = prepared.MasterDataId;
        string package = await WriteAsync(from, prepared);
        TxPackage made = TxImport.Open(from, package);
        TxEntry entry = Assert.Single(made.Entries, e => e.Role == AmpleTx.Roles.PluginSound);
        Assert.Equal("true", made.Manifest["dependencies"]!["blockPlugins"]![0]!["sound"]!.ToJsonString());

        PluginInstrumentRenderer.Host = null;   // the other computer
        ProjectSession to = await ImportNewAsync(from, package, "back");
        Assert.False(File.Exists(At(to, entry.Path)));   // it is no file of the song
        Assert.Equal(sound, (await PrepareAsync(to)).MasterDataId);

        // the package of that computer carries it on
        Assert.Single(Assert.Single((await PrepareAsync(to)).PluginBlocks).Sounds);

        // a changed block needs the plugin
        ProjectSession changed = await ImportNewAsync(from, package, "changed");
        await File.WriteAllTextAsync(At(changed, "song.amplet"), Song.Replace("note E3", "note F3", StringComparison.Ordinal));
        Exception refused = await Assert.ThrowsAnyAsync<Exception>(() => PrepareAsync(changed));
        Assert.Contains("AMP5001", refused is AmpleException a ? a.DiagnosticCode + a.Message : refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task An_export_says_when_the_sound_cannot_go_along()
    {
        ProjectSession from = await ProjectAsync("from");
        PluginInstrumentRenderer.Host = new Tone(notes: false);   // a take of an AMPLE that noted nothing
        TxPrepared prepared = await PrepareAsync(from);
        Assert.Empty(Assert.Single(prepared.PluginBlocks).Sounds);
        Assert.Contains(prepared.Warnings, w => w.Contains("p (maker.tone)", StringComparison.Ordinal) && w.Contains("not in the package", StringComparison.Ordinal));
        Assert.DoesNotContain(TxImport.Open(from, await WriteAsync(from, prepared)).Entries, e => e.Role == AmpleTx.Roles.PluginSound);
    }

    [Theory]
    [InlineData("../../x", "audio", Id, Id, "1.0.0", "{}")]
    [InlineData(null, "../audio", Id, Id, "1.0.0", "{}")]
    [InlineData(null, "audio", "../x", "../x", "1.0.0", "{}")]
    [InlineData(null, "audio", Id, "other.id", "1.0.0", "{}")]
    [InlineData(null, "audio", Id, Id, "one", "{}")]
    [InlineData(null, "audio", Id, Id, "1.0.0", "no json")]
    [InlineData(null, "audio", Id, Id, "1.0.0", "[]")]
    public async Task A_package_that_names_another_place_or_print_is_refused(string? key, string output, string name, string plugin, string version, string toolprint)
    {
        ProjectSession to = await ProjectAsync("to");
        string file = Path.Combine(work, "pkg.ampletx");
        StoredToolprint print = new(plugin, "plugin." + plugin, version, "unverified", toolprint, "Tone", "1");
        TxWriter.Write(file, "full", new JsonObject(),
        [
            new TxSource("song.amplet", AmpleTx.Roles.Song, "text/plain", "song.amplet", "song.amplet", Text: Song),
            new TxSource("plugin-sounds/x.wav", AmpleTx.Roles.PluginSound, "audio/wav", "x.wav", "p", Bytes: [1, 2, 3], Info: new JsonObject
            {
                ["key"] = key ?? new string('a', 64),
                ["output"] = output,
                ["printName"] = name,
                ["print"] = System.Text.Json.JsonSerializer.SerializeToNode(print),
            }),
        ]);
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(
            () => TxImport.ApplyAsync(to, TxPackage.Open(file), new TxImportRequest("pkg.ampletx", "convert", to.Root, null, null, "in.amplet", false, null), CancellationToken.None));
        Assert.Equal("AMP5421", refused.DiagnosticCode);
        Assert.False(File.Exists(At(to, "in.amplet")));
        Assert.False(Directory.Exists(At(to, ".ample/plugin-sounds")));
    }

    [Theory]
    [InlineData("none", true)]
    [InlineData("text", false)]
    [InlineData("header", false)]
    [InlineData("short", false)]
    [InlineData("long", false)]
    [InlineData("rate", false)]
    [InlineData("nan", false)]
    [InlineData("out2", false)]
    public void A_carried_sound_that_is_not_one_of_the_block_is_not_played(string wrong, bool plays)
    {
        const int Rate = 44100, Bar = 1000;
        BlockNode block = new() { Type = "plugin-instrument", Name = "p" };
        RenderRequest request = new(
            block, Ample.Docs.SpecRoot.At(RepoRoot.Folder).LoadSpecData().Templates["plugin-instrument"], Rate, Bar, 1, 2, new HashSet<int> { 1, 2 }, new Dictionary<string, byte[]>(), 1, work);
        string key = PluginSounds.KeyOf(request)!;
        byte[] Sound(int frames, int rate = Rate) => Wav.Encode(new short[frames], rate);
        float[] broken = new float[2 * Bar];
        broken[7] = float.NaN;
        byte[] audio = wrong switch
        {
            "text" => "no sound"u8.ToArray(),
            "header" => Sound(2 * Bar)[..50],
            "short" => Sound((2 * Bar) - 1),
            "long" => Sound((2 * Bar) + 1),
            "rate" => Sound(2 * Bar, 48000),
            "nan" => FloatTake.Encode(broken, null, Rate),
            _ => Sound(2 * Bar),
        };
        Directory.CreateDirectory(Path.Combine(work, ".ample", PluginSounds.Folder));
        File.WriteAllBytes(Path.Combine(work, PluginSounds.PathOf(key, "audio")), audio);
        if (wrong == "out2") File.WriteAllBytes(Path.Combine(work, PluginSounds.PathOf(key, "out2")), Sound(3));
        Assert.Equal(plays, PluginSounds.Find(request) is not null);
    }

    [Fact]
    public void Only_the_places_that_a_plugin_sound_gets_are_open_in_the_private_folder()
    {
        string key = new('a', 64);
        Assert.True(PluginSounds.IsPlace(PluginSounds.PathOf(key, "audio")));
        Assert.True(PluginSounds.IsPlace(PluginSounds.PathOf(key, "out2")));
        Assert.True(PluginSounds.IsPlace(PluginSounds.PrintPathOf(Id)));
        foreach (string place in new[]
        {
            ".ample/project.json", ".ample/plugin-sounds/../project.json", ".ample/plugin-sounds/" + key + ".wav", ".ample/plugin-sounds/" + key + ".x/../audio.wav",
            ".AMPLE/plugin-sounds/a.json", ".ample/plugin-sounds/a/b.json", ".ample/plugin-sounds/A.json", ".ample\\plugin-sounds\\a.json", ".ample/plugin-sounds/" + key + ".audio.exe",
        })
        {
            Assert.False(PluginSounds.IsPlace(place), place);
        }
    }

    private static string At(ProjectSession session, string path) => Path.Combine(session.Root, path.Replace('/', Path.DirectorySeparatorChar));

    private static Task<TxPrepared> PrepareAsync(ProjectSession s) =>
        TxExport.PrepareAsync(s, new TxExportRequest("song.amplet", "full", false, false, null, null), CancellationToken.None);

    private static async Task<string> WriteAsync(ProjectSession s, TxPrepared prepared) =>
        At(s, (await TxExport.WriteAsync(s, prepared, CancellationToken.None))["path"]!.GetValue<string>());

    private async Task<ProjectSession> ImportNewAsync(ProjectSession from, string package, string name)
    {
        string folder = Path.Combine(work, name);
        await TxImport.ApplyAsync(from, TxImport.Open(from, package), new TxImportRequest("pkg.ampletx", "new-project", null, folder, null, null, false, null), CancellationToken.None);
        return await OpenAsync(folder);
    }

    private async Task<ProjectSession> ProjectAsync(string name)
    {
        string folder = Path.Combine(work, name);
        using (await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, name, null, CancellationToken.None))
        {
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), Song);
        return await OpenAsync(folder);
    }

    private async Task<ProjectSession> OpenAsync(string folder)
    {
        ProjectSession session = await ProjectSession.OpenAsync(new ServerOptions(folder, RepoRoot.Folder, LibraryHome: folder + "-library"), new EventBus(), CancellationToken.None);
        open.Add(session);
        return session;
    }
}
