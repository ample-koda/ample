using System.Collections.Concurrent;
using System.Globalization;

namespace Ample.Language.Tests;

/// <summary>The conditions of breakpoints and the watch lookup of a Debug build (BL6).</summary>
public sealed class DebugConditionTests
{
    private static NotePipeline.DebugVariable V(string name, string value) => new(name, value, "x");

    [Theory]
    [InlineData("i == 3", "3", true)]
    [InlineData("i == 3", "4", false)]
    [InlineData("i != 3", "4", true)]
    [InlineData("i > 2", "3", true)]
    [InlineData("i >= 3", "3", true)]
    [InlineData("i < 3", "3", false)]
    [InlineData("i <= 3.5", "3", true)]
    [InlineData("i == 3.0", "3", true)]
    [InlineData("i", "0", false)]
    [InlineData("i", "7", true)]
    [InlineData("", "0", true)]
    public void A_condition_compares_a_variable_with_a_value(string condition, string value, bool expected) =>
        Assert.Equal(expected, DebugCondition.Holds(condition, [V("i", value)]));

    [Fact]
    public void Text_compares_as_text_with_or_without_quotes_and_clauses_are_joined_by_and()
    {
        NotePipeline.DebugVariable[] vars = [V("kind", "\"minor\""), V("n", "4")];
        Assert.True(DebugCondition.Holds("kind == minor", vars));
        Assert.True(DebugCondition.Holds("kind == \"minor\" && n > 3", vars));
        Assert.False(DebugCondition.Holds("kind == \"minor\" && n > 4", vars));
    }

    [Fact]
    public void A_variable_that_is_not_in_scope_does_not_hold_and_a_bad_condition_stops_so_the_person_sees_it()
    {
        Assert.False(DebugCondition.Holds("missing == 1", [V("i", "1")]));
        Assert.NotNull(DebugCondition.Check("i ==="));
        Assert.True(DebugCondition.Holds("i ===", [V("i", "1")]));
        Assert.Null(DebugCondition.Check("i == 1 && j"));
        Assert.Equal("5", DebugCondition.Value("x", [V("x", "5")]));
        Assert.Null(DebugCondition.Value("y", [V("x", "5")]));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_breakpoint_with_a_condition_only_waits_when_it_holds()
    {
        const string file = "C:/project/song.amplet";
        BlockingCollection<DebugPause> pauses = [];
        using BuildDebugger debugger = new(o => o == "song" ? file : o, pauses.Add);
        debugger.SetBreakpoints(file, [5]);
        debugger.SetConditions(file, new Dictionary<int, string> { [5] = "i == 3" });
        NotePipeline.DebugStop At(int i) => new(0, 1, new SourceSite("song", 5, 1, 5), []) { Variables = [new NotePipeline.DebugVariable("i", i.ToString(CultureInfo.InvariantCulture), "number")] };
        Task running = Task.Run(() => { for (int i = 1; i <= 4; i++) debugger.Hook(At(i)); });

        Assert.True(pauses.TryTake(out DebugPause? pause, TimeSpan.FromSeconds(10)));
        Assert.Equal("3", pause!.Frames[0].Variables.Single().Value);
        debugger.Resume(DebugResume.Continue);
        await running.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(pauses.TryTake(out _, TimeSpan.FromMilliseconds(200)));   // i = 1, 2 and 4 did not stop
    }
}
