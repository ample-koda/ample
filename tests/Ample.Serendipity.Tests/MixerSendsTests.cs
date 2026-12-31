using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The sends of a mixer lane (plan/native-studio-gaps.md E4, spec gui-4-mixer-sends): the knobs under a strip. The edits are in SendEditsTests of Ample.Language.Tests.</summary>
public sealed class MixerSendsTests
{
    private static readonly SpecData Spec = LoadSpec();

    private const string Song = "composition \"mix\" { ample 1  tempo 100  master-seed 1 }\n\n"
        + "drums beat at 1 for 4 {\n  pattern kick:x...x...x...x...\n}\n\n"
        + "drums bass at 1 for 4 {\n  pattern hat:x.x.x.x.x.x.x.x.\n}\n\n"
        + "mixer mix {\n  inputs 2\n  gains \"0 -3\"\n  from beat.audio -> audio1\n  from bass.audio -> audio2\n}\n\n"
        + "master out {\n  from mix.audio -> audio\n}\n";

    [Fact]
    public void The_row_under_the_strips_has_a_send_knob_per_kind_that_tells_its_level_and_chips_for_the_effects()
    {
        string sent = SendEdits.Level(Song, new SongEditContext(Spec, Parse, () => new ParseOptions()), "mix", 1, "reverb", -12).Text!;
        List<string> told = [];
        string? made = null;
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try
            {
                MixerView mixer = new() { Spec = Spec };
                AmpleDocument doc = Parse(sent);
                mixer.Show(doc);
                MixerFxRow row = new(mixer);
                row.SongEdited += (edit, done) =>
                {
                    told.Add(done);
                    made = edit(sent, new SongEditContext(Spec, Parse, () => new ParseOptions())).Text;
                };
                row.Show(() => doc, Spec);
                List<Knob> knobs = [.. Find<Knob>(row)];
                Assert.Equal(4, knobs.Count);   // reverb and delay on beat and bass; none on the reverb return or on the input of the bus (no loops)
                Knob bassReverb = knobs.Single(k => System.Windows.Automation.AutomationProperties.GetName(k) == "mix input 2 reverb send");
                Assert.Equal(-12, bassReverb.Value);
                bassReverb.SetAndCommit(-20);
                Assert.Equal(["reverb send of input 2 of mix: -20 dB"], told);
                Assert.Contains("levels \"-20 -60 -60 -60\"", made, StringComparison.Ordinal);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        Assert.Null(failure);
    }

    private static IEnumerable<T> Find<T>(System.Windows.DependencyObject root)
        where T : System.Windows.DependencyObject
    {
        foreach (object child in System.Windows.LogicalTreeHelper.GetChildren(root))
        {
            if (child is not System.Windows.DependencyObject d) continue;
            if (d is T t) yield return t;
            foreach (T inner in Find<T>(d)) yield return inner;
        }
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec);

    private static SpecData LoadSpec()
    {
        return SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    }
}
