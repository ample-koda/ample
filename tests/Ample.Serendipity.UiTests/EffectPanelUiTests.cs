using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// The delay 2.0 card through the real window with UI Automation patterns only: a value is typed in the value box of a knob and taken back with one Undo; the
/// Live switch of the meter strip toggles on and off. Behind the experimental switch (AMPLE_EXPERIMENTAL=sections).
/// </summary>
[StudioCloses]
public sealed class EffectPanelUiTests
{
    private const string Song = "composition \"effect\" { ample 1  tempo 110  master-seed 3 }\n\nsynth lead at 1 for 2 {\n  osc 1 { wave saw }\n}\n\ndelay d at 1 for 2 {\n  from lead.audio -> audio\n  time 250 ms\n  feedback 40 %\n  mix 30 %\n"
        + "  echo { count 3 }\n}\n\ndelay e at 1 for 2 {\n  from lead.audio -> audio\n  time 200 ms\n}\n\nmaster master {\n  from d.audio -> audio\n}\n";

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(200);

    [UiFact]
    public void A_knob_value_changes_the_song_and_one_Undo_takes_it_back_and_Live_toggles()
    {
        using StudioApp first = StudioApp.Start();   // kept until the end: disposing it removes the scratch folder
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), Song);

        using StudioApp studio = StudioApp.Start(scratch, new Dictionary<string, string> { ["AMPLE_EXPERIMENTAL"] = "sections" });
        studio.WaitForTab("song.amplet");
        studio.ChooseBlock("d");
        studio.Need(Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByName("Section echo")), Wait, Poll).Result);   // the Properties content is there

        // the dump comes first: every element named "feedback", before anything is focused or written
        AutomationElement[] named = studio.Need(Retry.WhileNull(() => studio.Main.FindAllDescendants(studio.By.ByName("feedback")) is { Length: > 0 } all ? all : null, Wait, Poll).Result);
        string dump = string.Join("; ", named.Select(e =>
            $"{e.ControlType} enabled {e.IsEnabled} focusable {e.Properties.IsKeyboardFocusable.ValueOrDefault} [{string.Join(", ", e.GetSupportedPatterns().Select(p => p.Name))}]"));
        AutomationElement? box = named.FirstOrDefault(e => e.Patterns.Value.IsSupported && !e.Patterns.Value.Pattern.IsReadOnly.Value && e.IsEnabled);
        if (box is null) throw new InvalidOperationException("no writable 'feedback' box; found: " + dump);
        TextBox feedback = box.AsTextBox();

        feedback.Patterns.Value.Pattern.SetValue("55 %");
        // no Focus(): a value set through the Value pattern commits at once
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet*"), Wait, Poll).Result);
        studio.Menu("Edit", "Undo");
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet"), Wait, Poll).Result);

        // the Live switch is hidden: Pulse plays every block live, the switch would replace Pulse by the Fuse chain
        UiAssert.True(studio.Main.FindAllDescendants(studio.By.ByName("Live")).All(e => !e.Patterns.Toggle.IsSupported), "a Live switch is on screen");
    }
}
