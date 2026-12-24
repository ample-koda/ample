using System.IO;
using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The settings file of somebody who used AMPLE before there was a workflow, or the MIDI work before it came together with it: every choice in it is read and written again as it was, and
/// nobody gets another way of working by it.
/// </summary>
[Collection(WorkflowAlone.Name)]
public sealed class SettingsFromBeforeTests
{
    // 0.3: the other key profile with a key of the person, the mouse of the web, a second screen of choices for playing
    private const string Before = """
        {
          "RecentProjects": [],
          "Controls": { "BoardScheme": "web", "QuantizeStrength": 60 },
          "Shortcuts": { "Profile": "fl-studio", "Keys": { "build": "Ctrl+Alt+B", "stop": "" } },
          "Playback": { "LiveRebuild": false, "LoopSong": true, "ListenVolume": 0.4, "WhenTooSlow": "stutter" },
          "Midi": { "On": true, "Channel": 3 }
        }
        """;

    // the MIDI work: a take with a click and a count-in of two bars that asks what to write, a device with its own rules, a mapped volume
    private const string WithMidi = """
        {
          "Shortcuts": { "Profile": "visual-studio", "Keys": { "play-pause": "F8" } },
          "Controls": { "BoardScheme": "studio" },
          "Playback": { "KeysVolumeDb": -4, "LiveEffects": "all", "KeysPressure": "Sound", "PadsPressure": "Volume" },
          "Midi": {
            "On": true,
            "Channel": 0,
            "OwnProgram": 12,
            "KeysVelocity": "linear",
            "Take": { "CountInBars": 2, "Metronome": true, "KnobMoves": false, "PlaySong": true, "Grid": 0.5, "StrengthPercent": 80, "SwingPercent": 10, "KeepAtOnce": true, "Connect": "ask" }
          }
        }
        """;

    private static (StudioSettings Read, JsonNode Again) Through(string text)
    {
        string file = Path.Combine(Path.GetTempPath(), "ample-settings-before-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(file, text);
            StudioSettings read = StudioSettings.Load(file);
            Assert.False(File.Exists(file + ".bad"));
            Assert.False(read.FirstStart);   // so the question of the first start does not come
            Assert.True(read.Save(file));
            return (read, JsonNode.Parse(File.ReadAllText(file))!);
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static void SameIn(JsonNode? before, JsonNode? after, string path, List<string> changed)
    {
        if (before is JsonObject group)
        {
            foreach ((string name, JsonNode? value) in group) SameIn(value, after?[name], path + "." + name, changed);
        }
        else if (!JsonNode.DeepEquals(before, after))
        {
            changed.Add($"{path}: {before?.ToJsonString()} became {after?.ToJsonString() ?? "nothing"}");
        }
    }

    [Theory]
    [InlineData(Before)]
    [InlineData(WithMidi)]
    public void Every_choice_of_before_is_read_and_written_as_it_was(string text)
    {
        List<string> changed = [];
        SameIn(JsonNode.Parse(text), Through(text).Again, "settings", changed);
        Assert.True(changed.Count == 0, string.Join("\n", changed));
    }

    [Theory]
    [InlineData(Before, KeyMap.ProfileFlStudio)]
    [InlineData(WithMidi, KeyMap.ProfileVisualStudio)]
    public void Nobody_who_never_chose_gets_another_way_of_working(string text, string profile)
    {
        StudioSettings read = Through(text).Read;
        Assert.Null(read.WorkflowChoice.Chosen);
        Assert.Equal(profile, WorkflowRules.ProfileNow(read));
        // what is stored beside the workflow is the person's own; every other behaviour is that of AMPLE
        foreach (Behaviour one in Workflow.Behaviours.Where(b => b.Key is not (WorkflowRules.Keys or WorkflowRules.Mouse or WorkflowRules.TakeConnect)))
            Assert.Equal(one.Ample, WorkflowRules.Holding(read, one.Key));
        Assert.Equal(read.Midi.Take.Connect, WorkflowRules.Holding(read, WorkflowRules.TakeConnect));
        WorkflowRules.Choose(read, Workflow.Nectar);
        Assert.Equal(text == WithMidi ? "ask" : "auto", read.Midi.Take.Connect);   // a choice for takes is of no workflow
    }
}
