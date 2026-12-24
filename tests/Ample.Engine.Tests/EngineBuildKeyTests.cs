using Ample.Audio.Engine;
using Ample.Engine.Engine;

namespace Ample.Core.Tests;

/// <summary>A take is found by its plan: a new renderer version renders that block again, a new engine build renders every block again.</summary>
[Trait("Category", "Engine")]
public sealed class EngineBuildKeyTests
{
    private sealed class Versioned(IBlockRenderer inner, string version) : IBlockRenderer
    {
        public string BlockType => inner.BlockType;

        public string Id => inner.Id;

        public string Version => version;

        public string Determinism => inner.Determinism;

        public string ToolprintJson => inner.ToolprintJson;

        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken) =>
            inner.RenderAsync(request, cancellationToken);
    }

    private const string Song =
        "composition \"demo\" { ample 1  tempo 120  master-seed 7 }\nmidi-clip chords at 1 for 2 {\n  chords Am F\n}\n"
        + "piano keys at 1 for 2 {\n  from chords.notes -> notes\n}\n"
        + "reverb wet {\n  from keys.audio -> audio\n}\n"
        + "filter dark {\n  from keys.audio -> audio\n}\n"
        + "mixer mix {\n  from wet.audio -> audio1\n  from dark.audio -> audio2\n}\n"
        + "master master bake {\n  from mix.audio -> audio\n}\n";

    private static Versioned Effect(string type, string version) =>
        new Versioned(BuiltInRenderers.All.Concat(AudioEffects.All).First(x => x.BlockType == type), version);

    private static string Status(BuildReport report, string block) => report.Blocks.Single(b => b.Block == block).Status;

    [Fact]
    public async Task A_new_renderer_version_renders_that_block_again_and_only_what_reads_it()
    {
        using EngineRig r = await EngineRig.CreateAsync();
        EngineBuild.Override = "build-a";
        try
        {
            await r.Engine.BuildAsync(EngineRig.Parse(Song), new BuildOptions(ExtraRenderers: [Effect("reverb", "1"), Effect("filter", "1")]));
            BuildReport same = await r.Engine.BuildAsync(EngineRig.Parse(Song), new BuildOptions(ExtraRenderers: [Effect("reverb", "1"), Effect("filter", "1")]));
            Assert.All(same.Blocks, b => Assert.NotEqual("rendered", b.Status));

            BuildReport bumped = await r.Engine.BuildAsync(EngineRig.Parse(Song), new BuildOptions(ExtraRenderers: [Effect("reverb", "2"), Effect("filter", "1")]));
            Assert.Equal("rendered", Status(bumped, "wet"));
            Assert.NotEqual("rendered", Status(bumped, "dark"));
            Assert.NotEqual("rendered", Status(bumped, "keys"));
            Assert.NotEqual("rendered", Status(bumped, "chords"));
        }
        finally
        {
            EngineBuild.Override = null;
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_new_engine_build_renders_every_block_again()
    {
        using EngineRig r = await EngineRig.CreateAsync();
        try
        {
            EngineBuild.Override = "build-a";
            await r.Engine.BuildAsync(EngineRig.Parse(Song), new BuildOptions());
            BuildReport same = await r.Engine.BuildAsync(EngineRig.Parse(Song), new BuildOptions());
            Assert.DoesNotContain(same.Blocks, b => b.Status == "rendered");

            EngineBuild.Override = "build-b";
            BuildReport rebuilt = await r.Engine.BuildAsync(EngineRig.Parse(Song), new BuildOptions());
            Assert.Equal("rendered", Status(rebuilt, "keys"));
            Assert.Equal("rendered", Status(rebuilt, "wet"));
            Assert.Equal("rendered", Status(rebuilt, "dark"));
        }
        finally
        {
            EngineBuild.Override = null;
        }
    }

    [Fact]
    public void The_real_id_is_stable_in_one_build_and_short()
    {
        IBlockRenderer reverb = BuiltInRenderers.All.Concat(AudioEffects.All).First(x => x.BlockType == "reverb");
        string id = EngineBuild.For(reverb);
        Assert.Equal(20, id.Length);
        Assert.Equal(id, EngineBuild.For(reverb));
    }

    // the maths left Ample.Audio and Ample.Speech for Ample.Math (#2717): a change there changes no MVID of the audio library, so the plan id names it itself
    [Fact]
    public void The_plan_id_covers_the_deterministic_maths()
    {
        IBlockRenderer reverb = BuiltInRenderers.All.Concat(AudioEffects.All).First(x => x.BlockType == "reverb");
        string[] names = [.. EngineBuild.PlanAssemblies(reverb.GetType().Assembly).Select(a => a.GetName().Name!)];
        Assert.Equal(["Ample.Engine", "Ample.Audio", "Ample.Language", "Ample.Math"], names);
        Assert.Equal("Ample.Math", typeof(Ample.Speech.DeterministicMath).Assembly.GetName().Name);
        Assert.Equal("Ample.Math", typeof(EngineMath).Assembly.GetName().Name);
    }
}
