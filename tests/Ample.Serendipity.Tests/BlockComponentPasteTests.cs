using System.IO;
using Ample.Audio.Engine;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>A paste from another project with a component: it is read with the rules of the project that gets the blocks.</summary>
public sealed class BlockComponentPasteTests : IDisposable
{
    private const string Head = "composition \"a\" { ample 4  tempo 120  master-seed 1 }\n\n";
    private const string Empty = "composition \"b\" { ample 4  tempo 120  master-seed 1 }\n";

    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private static readonly SongEditContext Context = new(Spec, Parse, () => new ParseOptions());

    private readonly string temp = Directory.CreateTempSubdirectory("ample-block-files-").FullName;

    private string From => Path.Combine(temp, "one");

    private string To => Path.Combine(temp, "two");

    public BlockComponentPasteTests()
    {
        Directory.CreateDirectory(From);
        Directory.CreateDirectory(To);
    }

    public void Dispose() => Directory.Delete(temp, recursive: true);

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    private static void Put(string root, string path, string content)
    {
        string full = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    // a component file in the copy may not be a way around the rules of the project that gets the blocks
    [Theory]
    [InlineData("", null)]
    [InlineData(Ample.Testing.RuledProject.Rules, "Nothing was pasted: ")]
    public async Task Blocks_with_a_component_of_another_project_are_read_with_the_rules_of_this_one(string rules, string? refused)
    {
        Put(From, "fx.amplec", "component demo.fx.twice version 1.0.0 {\n  id \"com.demo.twice\"\n  input source: Notes\n  output notes: Notes\n  process {\n    emit source\n  }\n}\n");
        string song = Head + "import \"fx.amplec\"\n\nmidi-clip a at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\ndemo.fx.twice t {\n  from a.notes -> source\n}\n\n"
            + "synth s at 1 for 1 {\n  osc 1 { wave saw }\n  osc 2 { wave square }\n  osc 3 { wave sine }\n  from t.notes -> notes\n}\n";
        using StudioSession one = await StudioSession.OpenAsync(From, StudioSession.FindAmpleRoot()), two = await StudioSession.OpenAsync(To, StudioSession.FindAmpleRoot());
        if (rules.Length > 0) Ample.Testing.RuledProject.WriteSettings(To, rules);
        BlockClip clip = BlockClipboard.Copy(one.Parse(song), ["a", "t", "s"], _ => null, Path.Combine(From, "a.amplet"), From);
        BlockPasteResult Paste(SongEditContext context)
        {
            (BlockPasteWork? work, string? error) = BlockClipboard.Start(Empty, context, clip, Path.Combine(To, "b.amplet"), To);
            return work?.Plan(work.Usual) ?? BlockPasteResult.Refuse(error);
        }

        BlockPasteResult result = Paste(new SongEditContext(two.Spec, two.Parse, () => new ParseOptions()) { ParseWith = two.ParseWith });
        if (refused is null)
        {
            Assert.Null(result.Plan.Error);
            Assert.Equal("fx.amplec", Assert.Single(result.Copies).Destination);
            Assert.NotNull(Paste(new SongEditContext(two.Spec, two.Parse, () => new ParseOptions())).Plan.Error);   // a host that cannot read it with its rules does not paste it
        }
        else
        {
            Assert.StartsWith(refused, result.Plan.Error, StringComparison.Ordinal);
            Assert.Contains("the project allows 2", result.Plan.Error, StringComparison.Ordinal);
            Assert.Empty(result.Copies);
        }
    }
}
