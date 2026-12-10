using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>The map between a component instance as written and its parts in the song as it plays (plan/pulse/component-graph-live.md).</summary>
public sealed class ComponentPartsTests
{
    [Fact]
    public void A_part_names_its_instance_and_a_plain_block_names_none()
    {
        Assert.Equal("verb", ComponentParts.InstanceOf("verb__wet"));
        Assert.Null(ComponentParts.InstanceOf("verb"));
        Assert.Null(ComponentParts.InstanceOf("low_pass"));   // one underscore is a name, not a part
    }

    [Fact]
    public void The_output_of_an_instance_is_its_part_heard_last()
    {
        string[] live = ["lead", "verb__pre", "verb__wet", "verbose", "out"];
        Assert.Equal("verb__wet", ComponentParts.Output(live, "verb"));   // "verbose" is another block of a similar name
        Assert.Null(ComponentParts.Output(live, "lead"));
    }

    [Fact]
    public void The_board_shows_an_instance_with_the_most_urgent_state_of_its_parts()
    {
        Dictionary<string, FuseKind> states = new(StringComparer.Ordinal)
        {
            ["lead"] = FuseKind.Realtime,
            ["verb__pre"] = FuseKind.Realtime,
            ["verb__wet"] = FuseKind.Rendering,
        };
        IReadOnlyDictionary<string, FuseKind> shown = ComponentParts.WithInstances(states);
        Assert.Equal(FuseKind.Rendering, shown["verb"]);
        Assert.Equal(FuseKind.Realtime, shown["lead"]);
        Dictionary<string, FuseKind> plain = new(StringComparer.Ordinal) { ["a"] = FuseKind.Cached };
        Assert.Same(plain, ComponentParts.WithInstances(plain));   // no parts: nothing is added
    }
}
