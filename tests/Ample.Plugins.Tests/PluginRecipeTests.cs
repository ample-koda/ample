using System.Text;
using Ample.Audio.Engine;
using Ample.Language;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>
/// The reproducibility check of a plugin block belongs to one recipe: all that a build tells the plugin (PLA-4). Every row changes one thing the render uses, and the check
/// must see another identity; the rows of the second test change the text only, and nothing the plugin is told.
/// </summary>
public sealed class PluginRecipeTests : IDisposable
{
    private const string Notes = """{"notes":[{"bar":1,"beat":0,"beats":1,"pitch":60,"velocity":96}]}""";
    private static readonly SpecData Spec = SpecData.FromFiles(
        Directory.GetFiles(Path.Combine(Ample.Testing.RepoRoot.Folder, "spec"), "*.json", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(Path.Combine(Ample.Testing.RepoRoot.Folder, "spec"), f).Replace('\\', '/'), File.ReadAllText));

    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-recipe-" + Guid.NewGuid().ToString("N"));
    private readonly InstalledPlugin plugin;

    public PluginRecipeTests() => plugin = new InstalledPlugin(
        "test.synth", "Synth", "1.0", "MIT", Directory.CreateDirectory(Path.Combine(root, "plugin")).FullName, "program", [new PluginParam("tone", "Tone", 0, 1, 0.5)],
        new Dictionary<string, IReadOnlyDictionary<string, double>>(), null);

    public void Dispose() => Directory.Delete(root, true);

    private RenderRequest Request(params string[] lines)
    {
        BlockNode block = new() { Type = "plugin-instrument", Name = "lead" };
        foreach (string line in lines)
        {
            int space = line.IndexOf(' ', StringComparison.Ordinal);
            block.Parameters.Add(new Parameter(line[..space], line[(space + 1)..], 0));
        }

        return new RenderRequest(
            block, Spec.Templates["plugin-instrument"], 44100, 88200, 1, 2, new HashSet<int> { 1, 2 },
            new Dictionary<string, byte[]> { ["notes"] = Encoding.UTF8.GetBytes(Notes) }, 1, root);
    }

    private string Identity(RenderRequest request, float[]? input = null, float[]? key = null) => PluginRender.Identity(
        new StandardRenderer(plugin), PluginRecipe.Of(plugin, request, request.BarCount * request.SamplesPerBar), request, input, key);

    [Fact]
    public void Everything_a_render_uses_is_in_the_identity()
    {
        string state = PluginState.WriteFile(root, [1, 2, 3], "test.synth"), other = PluginState.WriteFile(root, [4], "test.synth");
        RenderRequest plain = Request();
        Dictionary<string, string> made = new()
        {
            ["plain"] = Identity(plain),
            ["tempo"] = Identity(plain with { SamplesPerBar = 44100, BarCount = 4, ActiveBars = new HashSet<int> { 1, 2, 3, 4 } }),
            ["meter"] = Identity(plain with { BeatsPerBar = 3 }),
            ["place"] = Identity(plain with
            {
                FirstBar = 5,
                ActiveBars = new HashSet<int> { 5, 6 },
                Inputs = new Dictionary<string, byte[]> { ["notes"] = Encoding.UTF8.GetBytes(Notes.Replace("\"bar\":1", "\"bar\":5", StringComparison.Ordinal)) },
            }),
            ["length"] = Identity(plain with { BarCount = 1 }),
            ["rate"] = Identity(plain with { SampleRate = 48000 }),
            ["seed"] = Identity(plain with { Seed = 2 }),
            ["notes"] = Identity(plain with { Inputs = new Dictionary<string, byte[]> { ["notes"] = Encoding.UTF8.GetBytes(Notes.Replace("96", "95", StringComparison.Ordinal)) } }),
            ["value"] = Identity(Request("tone 0.7")),
            ["another value"] = Identity(Request("tone 0.8")),
            ["state"] = Identity(Request("state " + state)),
            ["other state"] = Identity(Request("state " + other)),
            ["a line at its default over a state"] = Identity(Request("state " + state, "tone 0.5")),
            ["tail"] = Identity(Request("tail 1")),
            ["gain"] = Identity(Request("gain -3")),
            ["take form"] = Identity(plain with { FloatTakes = true, FloatAll = true }),
            ["input"] = Identity(plain, input: [0.5f]),
            ["key"] = Identity(plain, input: [0.5f], key: [0.5f]),
        };
        Assert.Empty(made.GroupBy(m => m.Value).Where(g => g.Count() > 1).Select(g => string.Join(" = ", g.Select(m => m.Key))));
    }

    // only a build with a CLAP plugin says it, and the older reading has the identity it had
    [Theory]
    [InlineData("clap", "", true)]
    [InlineData("clap", "ample-legacy-v0.3.2", false)]
    [InlineData("vst3", "", false)]
    [InlineData("vst2", "", false)]
    public void A_build_tells_a_clap_plugin_that_it_renders(string format, string word, bool told)
    {
        InstalledPlugin foreign = plugin with { Id = format + ".maker.synth", Foreign = new ForeignPlugin(format, "file", "hash", 0, "uid", "1.0", "maker", 64, true, true, []) };
        RenderRequest request = word.Length == 0 ? Request("plugin \"" + foreign.Id + "\"") : Request("plugin \"" + foreign.Id + "\"", "clap-render " + word);
        PluginRecipe recipe = PluginRecipe.Of(foreign, request, 88200);
        Assert.Equal(told, recipe.Setup.Offline);
        string silent = PluginRender.Identity(new StandardRenderer(foreign), recipe with { Setup = recipe.Setup with { Offline = false } }, request, null, null);
        Assert.Equal(!told, silent == PluginRender.Identity(new StandardRenderer(foreign), recipe, request, null, null));
    }

    [Fact]
    public void A_sound_from_a_package_is_only_for_the_same_block_at_the_same_place()
    {
        RenderRequest plain = Request();
        string?[] keys =
        [
            PluginSounds.KeyOf(plain),
            PluginSounds.KeyOf(plain with { SamplesPerBar = 44100, BarCount = 4, ActiveBars = new HashSet<int> { 1, 2, 3, 4 } }),
            PluginSounds.KeyOf(plain with { BeatsPerBar = 3 }),
            PluginSounds.KeyOf(plain with { BarCount = 1 }),
            PluginSounds.KeyOf(plain with { FirstBar = 5, ActiveBars = new HashSet<int> { 5, 6 } }),
            PluginSounds.KeyOf(plain with { SampleRate = 48000 }),
            PluginSounds.KeyOf(plain with { Inputs = new Dictionary<string, byte[]> { ["notes"] = Encoding.UTF8.GetBytes(Notes.Replace("96", "95", StringComparison.Ordinal)) } }),
            PluginSounds.KeyOf(Request("tone 0.7")),
            PluginSounds.KeyOf(Request("tone 0.8")),
            PluginSounds.KeyOf(Request("gain -3")),
        ];
        Assert.All(keys, k => Assert.True(PluginSounds.IsKey(k!)));
        Assert.Equal(keys.Length, keys.Distinct().Count());
        Assert.Equal(keys[0], PluginSounds.KeyOf(Request()));
    }

    [Fact]
    public void A_line_that_changes_nothing_for_the_plugin_needs_no_new_check()
    {
        string plain = Identity(Request());
        Assert.Equal(plain, Identity(Request("tone 0.5")));   // its default, and there is no state it would win over
        Assert.Equal(plain, Identity(Request("gain 0")));
        Assert.Equal(plain, Identity(Request("tail 0")));
    }

    [Fact]
    public void No_plugin_claims_that_it_renders_the_same_twice()
    {
        Assert.Equal("unverified", new StandardRenderer(plugin).Determinism);
        Assert.Equal("unverified", new StandardEffectRenderer(plugin).Determinism);
    }
}
