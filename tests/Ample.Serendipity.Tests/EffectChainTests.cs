using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The effect chips under a fader of the mixer (plan/native-studio-gaps.md E3, spec gui-4-mixer-fx): the lanes the chips belong to. The edits are in ChainEditsTests of
/// Ample.Language.Tests.
/// </summary>
public sealed class EffectChainTests
{
    private static readonly SpecData Spec = LoadSpec();

    private const string Song = "composition \"mix\" { ample 1  tempo 100  master-seed 1 }\n\n"
        + "drums beat at 1 for 4 {\n  pattern kick:x...x...x...x...\n}\n\n"
        + "drums bass at 1 for 4 {\n  pattern hat:x.x.x.x.x.x.x.x.\n}\n\n"
        + "mixer mix {\n  inputs 2\n  from beat.audio -> audio1\n  from bass.audio -> audio2\n}\n\n"
        + "master out {\n  from mix.audio -> audio\n}\n";

    [Fact]
    public void A_lane_strip_is_named_after_its_source_and_its_column_is_told_to_the_chips()
    {
        string one = ChainEdits.Add(Song, new SongEditContext(Spec, Parse, () => new ParseOptions()), "mix", 1, "compressor").Text!;
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try
            {
                MixerView mixer = new() { Spec = Spec };
                mixer.Show(Parse(one));
                Assert.Contains(mixer.StripStates, s => s.Name.StartsWith("bass", StringComparison.Ordinal) && !s.Name.Contains("compressor", StringComparison.Ordinal));
                Assert.Equal([("mix", 0), ("mix", 1)], mixer.LaneColumns.Select(c => (c.Mixer, c.Index)));
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        Assert.Null(failure);
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec);

    private static SpecData LoadSpec()
    {
        return SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    }
}
