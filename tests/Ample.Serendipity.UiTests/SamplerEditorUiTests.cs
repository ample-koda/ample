using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// The sampler through the real window with UI Automation patterns only: the editor opens from the Properties header; the key range of a zone is set on its
/// strip, the loop part of a zone is opened and its mode changed, "+ loop" adds a loop to a zone that has none; each change is taken back with one Undo.
/// Behind the experimental switch (AMPLE_EXPERIMENTAL=sections).
/// </summary>
[StudioCloses]
public sealed class SamplerEditorUiTests
{
    private const string Song = "composition \"sampler\" { ample 1  tempo 110  master-seed 3 }\n\nsampler s at 1 for 2 {\n"
        + "  zone 1 { file samples/a.wav  keys 36-59 }\n  zone 2 { file samples/b.wav  keys 60-84  loop { mode forward } }\n}\n\n"
        + "master master {\n  from s.audio -> audio\n}\n";

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(200);

    [UiFact]
    public void The_zone_range_the_loop_part_and_the_loop_button_change_the_song_and_each_is_taken_back_with_one_Undo()
    {
        using StudioApp first = StudioApp.Start();   // kept until the end: disposing it removes the scratch folder
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), Song);

        using StudioApp studio = StudioApp.Start(scratch, new Dictionary<string, string> { ["AMPLE_EXPERIMENTAL"] = "sections" });
        studio.WaitForTab("song.amplet");
        studio.ChooseBlock("s");

        // the editor opens from the header of the Properties panel
        studio.WaitFor("Sampler editor").Patterns.Invoke.Pattern.Invoke();
        studio.Need(Retry.WhileNull(() => studio.FindAnywhere("Sampler: s"), Wait, Poll).Result);   // left open, as the synth test does: the element has no Window pattern to close it with

        // the key range of zone 1: set on the strip (the same call a drag or an arrow key ends with)
        AutomationElement keys = studio.Need(Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByName("keys of zone1")), Wait, Poll).Result);
        keys.Patterns.Value.Pattern.SetValue("40-60");
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet*"), Wait, Poll).Result);
        UiAssert.True(Retry.WhileFalse(() => studio.Main.FindFirstDescendant(studio.By.ByName("keys of zone1"))?.Patterns.Value.Pattern.Value.Value == "40-60", Wait, Poll).Result);
        studio.Menu("Edit", "Undo");
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet"), Wait, Poll).Result);
        UiAssert.True(Retry.WhileFalse(() => studio.Main.FindFirstDescendant(studio.By.ByName("keys of zone1"))?.Patterns.Value.Pattern.Value.Value == "36-59", Wait, Poll).Result);

        // the loop part of zone 2: open it, change the mode
        // several elements can carry the name (the expander and what the UI tree makes of it): take the one that expands, and list all if none does
        AutomationElement[] named = studio.Need(Retry.WhileNull(() => studio.Main.FindAllDescendants(studio.By.ByName("Section zone2.loop")) is { Length: > 0 } all ? all : null, Wait, Poll).Result);
        AutomationElement? part = named.FirstOrDefault(e => e.Patterns.ExpandCollapse.IsSupported);
        if (part is null)
        {
            throw new InvalidOperationException("no 'Section zone2.loop' expands; found: " + string.Join("; ",
                named.Select(e => $"{e.ControlType} [{string.Join(", ", e.GetSupportedPatterns().Select(p => p.Name))}]")));
        }

        part.Patterns.ExpandCollapse.Pattern.Expand();
        AutomationElement mode = studio.Need(Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByName("mode of zone2.loop ping-pong")), Wait, Poll).Result);
        mode.Patterns.Toggle.Pattern.Toggle();
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet*"), Wait, Poll).Result);
        studio.Menu("Edit", "Undo");
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet"), Wait, Poll).Result);

        // "+ loop" on zone 1, which has none
        studio.Need(Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByName("Add loop to zone1")), Wait, Poll).Result).Patterns.Invoke.Pattern.Invoke();
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet*"), Wait, Poll).Result);
        studio.Need(Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByName("Section zone1.loop")), Wait, Poll).Result);
        studio.Menu("Edit", "Undo");
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet"), Wait, Poll).Result);
        UiAssert.True(Retry.WhileFalse(() => studio.Main.FindFirstDescendant(studio.By.ByName("Section zone1.loop")) is null, Wait, Poll).Result);
    }
}
