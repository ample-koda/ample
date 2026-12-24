using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Engine.Tracker;

namespace Ample.Core.Tests;

/// <summary>A list of commands of the assistant, the server or the command line: all of them or none, each made for the text the one before it left.</summary>
[Trait("Tracker", "K-02")]
public sealed class TrackerBatchTests
{
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    private static TrackerTarget Target(TrackerRig rig) => TrackerTarget.OfPath(BuildFiles.Of(rig.Root, null), "trackers/tiny.ampletracker", null, CancellationToken.None);

    private static TrackerBatchResult Apply(TrackerRig rig, TrackerTarget target, string commands) =>
        TrackerBatch.Apply(BuildFiles.Of(rig.Root, null), target, TrackerBatch.Read(Json(commands)), EngineRig.Parse, CancellationToken.None);

    [Fact]
    public async Task A_command_works_on_what_the_one_before_it_made()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        TrackerBatchResult made = Apply(rig, Target(rig), """
            [{"op":"pattern-add","rows":32,"name":"B"},{"op":"set","pattern":1,"row":31,"channel":4,"note":"C-6","instrument":"01"}]
            """);
        TrackerTarget after = TrackerTarget.OfPath(BuildFiles.Of(rig.Root, null), "trackers/tiny.ampletracker", made.Text, CancellationToken.None);
        Assert.Equal(2, after.Module.Patterns.Length);
        Assert.Equal(73, after.Module.Patterns[1].Cells[(31 * 4) + 3].Note);
        Assert.Empty(made.Files);
    }

    [Fact]
    public async Task One_wrong_command_leaves_everything_as_it_was_and_is_named()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        TrackerTarget target = Target(rig);
        string before = target.Document.Host;
        AmpleException refused = Assert.Throws<AmpleException>(() => Apply(rig, target, """
            [{"op":"set","pattern":0,"row":1,"channel":1,"note":"D-5"},{"op":"set","pattern":0,"row":99,"channel":1,"note":"D-5"}]
            """));
        Assert.Contains("Command 2", refused.Message, StringComparison.Ordinal);
        Assert.Equal(before, target.Document.Host);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""[{"pattern":0}]""")]
    [InlineData("""[{"op":"no-such-thing"}]""")]
    [InlineData("""[{"op":"set","pattern":0,"row":0,"channel":1,"note":"C-5","colour":"red"}]""")]
    public void What_is_no_command_is_refused_before_anything_happens(string commands) =>
        Assert.Equal("AMP5458", Assert.Throws<AmpleException>(() => TrackerBatch.Read(Json(commands))).DiagnosticCode);

    [Fact]
    public void More_than_the_most_commands_are_refused()
    {
        string many = "[" + string.Join(',', Enumerable.Repeat("""{"op":"patterns-renumber"}""", TrackerBatch.Most + 1)) + "]";
        Assert.Throws<AmpleException>(() => TrackerBatch.Read(Json(many)));
    }

    [Fact]
    public async Task A_slice_of_a_pattern_says_what_comes_next_and_the_report_has_every_part()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        TrackerTarget target = Target(rig);
        string pattern = JsonSerializer.Serialize(TrackerReport.Pattern(target, 0));
        Assert.Contains("C-5 01", pattern, StringComparison.Ordinal);
        Assert.Throws<AmpleException>(() => TrackerReport.Pattern(target, 5));
        Assert.Equal(3, TrackerReport.Samples(target.Module).Length);
        Assert.NotEmpty(TrackerReport.Effects(target.Module));
        Assert.Throws<AmpleException>(() => TrackerReport.Timeline(target, 44_100, 1, CancellationToken.None));
    }
}
