using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// A baked import-amplet block (plan/amplet-render-block, P3, engine part): the recipe is worked out without rendering, and a baked block says whether
/// the song it imports changed since the bake (fresh, stale, pinned with override, missing).
/// </summary>
public sealed class ImportAmpletBakeTests : IDisposable
{
    private const string Inner = "composition \"Inner\" { ample 3  tempo 96  master-seed 20261017 }\n\nmidi-clip phrase {\n  chords C Am\n  bars 2\n}\n\n"
        + "synth pad {\n  wave triangle\n  gain -12 dB\n  from phrase.notes -> notes\n}\n\nmaster output {\n  from pad.audio -> audio\n}\n";

    private readonly ControlRig rig = ControlRig.CreateAsync().GetAwaiter().GetResult();

    public ImportAmpletBakeTests() => Write("songs/inner", Inner);

    public void Dispose() => rig.Dispose();

    private void Write(string song, string text)
    {
        string full = Path.Combine(rig.Root, song + ".amplet");
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private static string Outer(string body, string flags = "") =>
        $"composition \"Outer\" {{ ample 3  tempo 120  master-seed 5 }}\n\nimport-amplet intro at 1 for 2{flags} {{\n{body}\n}}\n\nmaster master {{\n  from intro.audio -> audio\n}}\n";

    private static BlockNode Block(string text) => EngineRig.Parse(text).Blocks.Single(b => b.Name == "intro");

    private string Recipe(string body = "  file songs/inner") => ImportAmplet.Recipe(rig.Root, EngineRig.Spec, Block(Outer(body)));

    [Fact]
    public void The_recipe_follows_the_song_text_its_imports_and_the_output_and_not_the_line_ends()
    {
        string first = Recipe();
        Assert.StartsWith("sha256:", first, StringComparison.Ordinal);
        Assert.Equal(first, Recipe());
        Write("songs/inner", Inner.Replace("\n", "\r\n", StringComparison.Ordinal));
        Assert.Equal(first, Recipe());
        Assert.NotEqual(first, Recipe("  file songs/inner\n  output pad.audio"));
        Write("songs/inner", Inner.Replace("wave triangle", "wave saw", StringComparison.Ordinal));
        string changed = Recipe();
        Assert.NotEqual(first, changed);

        // a song it imports in turn is part of the recipe
        Write("songs/mid", Outer("  file songs/inner"));
        string mid = Recipe("  file songs/mid");
        Write("songs/inner", Inner);
        Assert.NotEqual(mid, Recipe("  file songs/mid"));
    }

    // review of ample#704: each parameter that picks the part that plays makes a baked block stale when it changes
    [Theory]
    [InlineData("left", "pad.audio", "output.audio")]
    [InlineData("right", "pad.audio", "output.audio")]
    [InlineData("bars", "1..2", "2..3")]
    [InlineData("section", "\"A\"", "\"B\"")]
    public void The_recipe_follows_the_part_that_plays(string name, string first, string second)
    {
        string plain = Recipe();
        string one = Recipe($"  file songs/inner\n  {name} {first}");
        string other = Recipe($"  file songs/inner\n  {name} {second}");
        Assert.NotEqual(plain, one);
        Assert.NotEqual(one, other);
        Assert.Equal(one, Recipe($"  file songs/inner\n  {name} {first}"));
    }

    [Theory]
    [InlineData("  file ../outside", "AMP5201")]
    [InlineData("  file songs/nothing", "AMP5400")]
    public void The_recipe_refuses_what_the_build_refuses(string body, string code)
    {
        Ample.Core.Abstractions.AmpleException ex = Assert.Throws<Ample.Core.Abstractions.AmpleException>(() => Recipe(body));
        Assert.Equal(code, ex.DiagnosticCode);
    }

    [Fact]
    public async Task A_baked_block_says_whether_the_song_changed_since_the_bake()
    {
        BuildReport built = await rig.Engine.BuildAsync(EngineRig.Parse(Outer("  file songs/inner")), rig.Options());
        await rig.Control.SelectTakeAsync("intro", built.Blocks.Single(b => b.Block == "intro").TakeId!);
        string recipe = Recipe();

        async Task<BlockResult> Baked(string recipeLine)
        {
            BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(Outer($"  file songs/inner\n{recipeLine}", " bake")), rig.Options());
            return report.Blocks.Single(b => b.Block == "intro");
        }

        BlockResult fresh = await Baked($"  recipe \"{recipe}\"");
        Assert.Equal("frozen", fresh.Status);
        Assert.Null(fresh.Message);

        Write("songs/inner", Inner.Replace("wave triangle", "wave saw", StringComparison.Ordinal));
        BlockResult stale = await Baked($"  recipe \"{recipe}\"");
        Assert.Equal("frozen", stale.Status);
        Assert.Equal(fresh.TakeId, stale.TakeId);
        Assert.StartsWith("AMP5405:", stale.Message, StringComparison.Ordinal);
        Assert.Contains("re-bake", stale.Message, StringComparison.Ordinal);

        BlockResult pinned = await Baked($"  recipe \"{recipe}\" override");
        Assert.StartsWith("AMP5405:", pinned.Message, StringComparison.Ordinal);
        Assert.Contains("on purpose", pinned.Message, StringComparison.Ordinal);

        File.Delete(Path.Combine(rig.Root, "songs", "inner.amplet"));
        BlockResult missing = await Baked($"  recipe \"{recipe}\"");
        Assert.Equal("frozen", missing.Status);
        Assert.StartsWith("AMP5400:", missing.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("loop", "AMP5403")]
    [InlineData("outside", "AMP5201")]
    public async Task A_baked_block_whose_song_can_no_longer_be_checked_still_plays_and_says_why(string how, string code)
    {
        Write("songs/a", Inner);
        BuildReport built = await rig.Engine.BuildAsync(EngineRig.Parse(Outer("  file songs/a")), rig.Options());
        await rig.Control.SelectTakeAsync("intro", built.Blocks.Single(b => b.Block == "intro").TakeId!);
        string recipe = Recipe("  file songs/a");

        // the song is changed later so that it loops (a -> b -> a) or reaches outside the project
        Write("songs/a", how == "loop" ? Outer("  file songs/b") : Outer("  file ../outside"));
        Write("songs/b", Outer("  file songs/a"));
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(Outer($"  file songs/a\n  recipe \"{recipe}\"", " bake")), rig.Options());
        BlockResult intro = report.Blocks.Single(b => b.Block == "intro");
        Assert.Equal("frozen", intro.Status);
        Assert.StartsWith(code + ":", intro.Message, StringComparison.Ordinal);
        Assert.NotNull(report.MasterTakeId);
    }

    [Fact]
    public void Baking_writes_the_recipe_of_the_song_as_it_is_and_unbaking_takes_it_away()
    {
        string baked = ImportAmplet.StampRecipes(Outer("  file songs/inner", " bake"), rig.Root, EngineRig.Spec);
        string recipe = ImportAmplet.Recipe(rig.Root, EngineRig.Spec, Block(baked));
        Assert.Contains("recipe \"" + recipe + "\"", baked, StringComparison.Ordinal);
        Assert.Null(ImportAmplet.Baked(rig.Root, EngineRig.Spec, Block(baked)));   // fresh right after the bake

        // a written recipe stays: that is how the bake turns stale when the song changes
        Write("songs/inner", Inner.Replace("wave triangle", "wave saw", StringComparison.Ordinal));
        Assert.Equal(baked, ImportAmplet.StampRecipes(baked, rig.Root, EngineRig.Spec));
        Assert.StartsWith("AMP5405:", ImportAmplet.Baked(rig.Root, EngineRig.Spec, Block(baked)), StringComparison.Ordinal);

        // unbaked: the recipe goes; a block that is not baked and has none stays as it is
        string unbaked = baked.Replace("for 2 bake", "for 2", StringComparison.Ordinal);
        Assert.DoesNotContain("recipe", ImportAmplet.StampRecipes(unbaked, rig.Root, EngineRig.Spec), StringComparison.Ordinal);
        string plain = Outer("  file songs/inner");
        Assert.Same(plain, ImportAmplet.StampRecipes(plain, rig.Root, EngineRig.Spec));

        // a song that cannot be read: the block stays without a recipe, the build says why
        string gone = Outer("  file songs/nothing", " bake");
        Assert.Same(gone, ImportAmplet.StampRecipes(gone, rig.Root, EngineRig.Spec));
    }
}
