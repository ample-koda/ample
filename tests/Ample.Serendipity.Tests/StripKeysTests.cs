using System.Windows.Input;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Alt+Left and Alt+Right in the mixer, and the routing in the menu of a strip.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class StripKeysTests
{
    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nsynth lead at 1 for 4 {\n  wave saw\n}\nsynth low at 1 for 4 {\n  wave sine\n}\n"
        + "mixer mix {\n  from lead.audio -> audio1\n  from low.audio -> audio2\n}\nbus room {\n}\nmaster out {\n  from mix.audio -> audio\n}\n";

    [Fact]
    public void The_arrows_move_a_strip_only_with_the_nectar_keys_and_only_a_chosen_input() => WpfThread.Run(() =>
    {
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        try
        {
            MixerView mixer = new();
            mixer.Show(Parser.Parse(Song, spec));
            StudioBehaviour.Attach(new StudioSettings());
            StudioBehaviour.Choose(Workflow.Nectar);
            Assert.False(mixer.Owns(Key.Left, ModifierKeys.Alt));   // no strip is chosen: it goes back
            mixer.KeyboardControl(Key.Right, ModifierKeys.None);
            Assert.True(mixer.Owns(Key.Left, ModifierKeys.Alt));
            Assert.False(mixer.Owns(Key.Left, ModifierKeys.None));
            Assert.False(mixer.Owns(Key.Up, ModifierKeys.Alt));
            StudioBehaviour.Choose(Workflow.Ample);
            Assert.False(mixer.Owns(Key.Left, ModifierKeys.Alt));
        }
        finally
        {
            StudioBehaviour.Attach(null);
        }
    });

    [Fact]
    public void The_menu_of_a_strip_has_the_routing_of_its_line() => WpfThread.Run(() =>
    {
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        PlaylistView view = new();
        view.Show(Parser.Parse(Song, spec), spec, []);
        Assert.Equal(["Route into", "Add a send to"], view.RoutingOf("lead").Select(i => (string)i.Header));
        Assert.Empty(view.RoutingOf("gone"));
    });
}
