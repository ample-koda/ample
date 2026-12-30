using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// The native synth 2.0 editor (#1805) through the real window, with UI Automation patterns only (no mouse, no keys): open it from the Properties of a synth block,
/// see the sections, the matrix and the options the song does not write yet, change one value and take it back with one Undo, then apply a preset and take that
/// back with one Undo too. Behind the experimental switch (AMPLE_EXPERIMENTAL=sections). Pictures: AMPLE_STUDIO_UITEST_SHOTS=&lt;folder&gt; (PrintWindow of the editor).
/// </summary>
[StudioCloses]
public sealed class SynthEditorUiTests
{
    private const string Song = "composition \"synth\" { ample 1  tempo 110  master-seed 3 }\n\nsynth lead at 1 for 2 {\n  osc 1 { wave saw }\n"
        + "  filter 1 { type lowpass  cutoff 800 Hz }\n  lfo 1 { shape sine  rate 2 Hz }\n  mod 1 { from lfo1  to filter1.cutoff  amount 20 % }\n}\n\n"
        + "master master {\n  from lead.audio -> audio\n}\n";

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(200);

    [UiFact]
    public void A_value_and_a_preset_change_the_song_and_each_is_taken_back_with_one_Undo()
    {
        using StudioApp first = StudioApp.Start();   // kept until the end: disposing it removes the scratch folder
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), Song);

        using StudioApp studio = StudioApp.Start(scratch, new Dictionary<string, string> { ["AMPLE_EXPERIMENTAL"] = "sections" });
        studio.WaitForTab("song.amplet");
        studio.ChooseBlock("lead");
        studio.WaitFor("Synth editor").Patterns.Invoke.Pattern.Invoke();
        AutomationElement window = Retry.WhileNull(() => studio.FindAnywhere("Synth lead"), Wait, Poll).Result ?? throw new TimeoutException("the editor did not open");
        studio.Need(Retry.WhileNull(() => window.FindFirstDescendant(studio.By.ByName("Section osc1")), Wait, Poll).Result);
        Assert.NotNull(window.FindFirstDescendant(studio.By.ByName("Modulation matrix")));
        // the curves are drawn frames, which UI Automation does not list as elements: the pictures show them
        Assert.NotNull(window.FindFirstDescendant(studio.By.ByName("curve of mod1")));   // options the song does not write are offered (#1811)
        Assert.NotNull(window.FindFirstDescendant(studio.By.ByName("smooth of mod1")));
        // the editable destination box shows the written destination (the theme's ComboBox template had no text part, so it stayed empty)
        AutomationElement to = window.FindFirstDescendant(studio.By.ByName("to of mod1")) ?? throw new TimeoutException("no to box");
        // the Value pattern reads ComboBox.Text, which held the value all along: the drawn text box is what was missing
        AutomationElement typed = to.FindFirstChild(c => c.ByControlType(FlaUI.Core.Definitions.ControlType.Edit)) ?? throw new InvalidOperationException("the to box has no text box");
        Assert.Equal("filter1.cutoff", typed.Patterns.Value.Pattern.Value.Value);
        Assert.NotNull(window.FindFirstDescendant(studio.By.ByName("mod1 moves filter1.cutoff")));   // the route shows at its destination
        studio.Picture(window, "synth-native-open");
        studio.Picture(studio.Main, "studio-main-default");

        TextBox cutoff = (window.FindFirstDescendant(studio.By.ByName("cutoff of filter1")) ?? throw new TimeoutException("no cutoff box")).AsTextBox();
        cutoff.Text = "2 kHz";
        // no Focus(): a value set through the Value pattern commits at once
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet*"), Wait, Poll).Result);
        UiAssert.True(Retry.WhileFalse(() => window.FindFirstDescendant(studio.By.ByName("cutoff of filter1"))?.AsTextBox().Text.StartsWith('2') == true, Wait, Poll).Result);
        studio.Picture(window, "synth-native-cutoff");
        studio.Menu("Edit", "Undo");
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet"), Wait, Poll).Result);   // one Undo: the saved text is back

        ComboBox presets = (window.FindFirstDescendant(studio.By.ByName("Patch preset")) ?? throw new TimeoutException("no preset box")).AsComboBox();
        _ = presets.Select("Pluck");
        (window.FindFirstDescendant(studio.By.ByName("Use preset")) ?? throw new TimeoutException("no preset button")).Patterns.Invoke.Pattern.Invoke();
        UiAssert.True(Retry.WhileFalse(() => window.FindFirstDescendant(studio.By.ByName("Section env1")) is not null, Wait, Poll).Result);
        Assert.NotNull(window.FindFirstDescendant(studio.By.ByName("attack fader of env1")));   // an envelope has a fader per stage
        studio.Picture(window, "synth-native-preset");
        studio.Menu("Edit", "Undo");
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet"), Wait, Poll).Result);   // one Undo takes the whole preset back
        UiAssert.True(Retry.WhileFalse(() => window.FindFirstDescendant(studio.By.ByName("Section env1")) is null, Wait, Poll).Result);

        // the arrow next to the preset display uses the next preset at once; one Undo takes it back
        (window.FindFirstDescendant(studio.By.ByName("Next preset")) ?? throw new TimeoutException("no next preset")).Patterns.Invoke.Pattern.Invoke();
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet*"), Wait, Poll).Result);
        UiAssert.True(Retry.WhileFalse(() => window.FindFirstDescendant(studio.By.ByName("Section amp")) is not null, Wait, Poll).Result);   // Slow pad has an amp
        studio.Picture(window, "synth-native-next-preset");
        studio.Menu("Edit", "Undo");
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet"), Wait, Poll).Result);

        // view C: the list shows one section at a time; the first is shown, a click on another shows that one instead
        (window.FindFirstDescendant(studio.By.ByName("List view")) ?? throw new TimeoutException("no list view toggle")).Patterns.Toggle.Pattern.Toggle();
        UiAssert.True(Retry.WhileFalse(() => window.FindFirstDescendant(studio.By.ByName("Show filter1")) is not null, Wait, Poll).Result);
        Assert.NotNull(window.FindFirstDescendant(studio.By.ByName("Section osc1")));
        Assert.Null(window.FindFirstDescendant(studio.By.ByName("Section filter1")));
        window.FindFirstDescendant(studio.By.ByName("Show filter1"))!.Patterns.Invoke.Pattern.Invoke();
        UiAssert.True(Retry.WhileFalse(() => window.FindFirstDescendant(studio.By.ByName("Section filter1")) is not null, Wait, Poll).Result);
        Assert.Null(window.FindFirstDescendant(studio.By.ByName("Section osc1")));
        studio.Picture(window, "synth-native-list");
        window.FindFirstDescendant(studio.By.ByName("Show modulation"))!.Patterns.Invoke.Pattern.Invoke();
        UiAssert.True(Retry.WhileFalse(() => window.FindFirstDescendant(studio.By.ByName("Modulation matrix")) is not null, Wait, Poll).Result);
        studio.Picture(window, "synth-native-list-mod");
    }

    /// <summary>
    /// A knob that is turned slowly keeps the mouse to the end and the value is written. A left button that is held still opens no menu; the right one opens it, with
    /// the lines of the option.
    /// </summary>
    [RealInputUiFact]
    public void A_knob_that_is_turned_slowly_is_not_let_go()
    {
        using StudioApp first = StudioApp.Start();
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), Song);

        using StudioApp studio = StudioApp.Start(scratch, new Dictionary<string, string> { ["AMPLE_EXPERIMENTAL"] = "sections" });
        studio.WaitForTab("song.amplet");
        studio.ChooseBlock("lead");
        studio.WaitFor("Synth editor").Patterns.Invoke.Pattern.Invoke();
        AutomationElement window = Retry.WhileNull(() => studio.FindAnywhere("Synth lead"), Wait, Poll).Result ?? throw new TimeoutException("the editor did not open");
        AutomationElement Find(string name) => studio.Need(Retry.WhileNull(() => window.FindFirstDescendant(studio.By.ByName(name)), Wait, Poll).Result);
        string Shown() => Find("cutoff of filter1").AsTextBox().Text;
        System.Drawing.Rectangle place = studio.PlaceOf(Find("cutoff of filter1 knob"));
        System.Drawing.Point middle = new(place.X + (place.Width / 2), place.Y + (place.Height / 2));
        studio.Hold([middle, middle], () => Assert.Null(studio.FindMenuItem("Raw value")), jump: true, paceMs: 1200);
        Assert.Null(studio.FindMenuItem("Raw value"));
        string held = string.Empty;
        studio.Hold([.. Enumerable.Range(0, 25).Select(i => new System.Drawing.Point(middle.X, middle.Y - i))], () => held = Shown(), jump: true, paceMs: 90);
        Assert.Null(studio.FindMenuItem("Raw value"));
        Assert.Equal(2, held.Split(' ').Length);   // a number and its unit
        Assert.True(double.Parse(held.Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture) > 1000, held);   // 24 pixels from 800 Hz
        studio.MoveTo(new System.Drawing.Point(middle.X, middle.Y + 20));   // the button is up: nothing turns
        Assert.Equal(held, Shown());
        studio.Click(middle, FlaUI.Core.Input.MouseButton.Right);   // the editor is in front: a save brings the main window there
        foreach (string line in new[] { "Remove option", "Raw value" })
        {
            studio.Need(Retry.WhileNull(() => studio.FindMenuItem(line), Wait, Poll).Result);
        }

        studio.Keys(FlaUI.Core.WindowsAPI.VirtualKeyShort.ESCAPE);
        studio.Menu("File", "Save");
        string file = Path.Combine(scratch, "project", "song.amplet");
        UiAssert.True(Retry.WhileFalse(() => StudioApp.TextOf(file).Contains("cutoff " + held, StringComparison.Ordinal), Wait, Poll).Result);
    }

    /// <summary>The project's look "metal" (settings.look) gives the editor's buttons the brushed-metal style; the picture shows it.</summary>
    [UiFact]
    public void The_metal_look_of_the_project_reaches_the_synth_editor()
    {
        using StudioApp first = StudioApp.Start();   // kept until the end: disposing it removes the scratch folder
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), Song);
        string file = Path.Combine(scratch, "project", ".ample", "project.json");
        System.Text.Json.Nodes.JsonObject project = System.Text.Json.Nodes.JsonNode.Parse(StudioApp.TextOf(file))!.AsObject();
        project["settings"]!.AsObject()["look"] = "metal";
        File.WriteAllText(file, project.ToJsonString());

        using StudioApp studio = StudioApp.Start(scratch, new Dictionary<string, string> { ["AMPLE_EXPERIMENTAL"] = "sections" });
        studio.WaitForTab("song.amplet");
        studio.ChooseBlock("lead");
        studio.WaitFor("Synth editor").Patterns.Invoke.Pattern.Invoke();
        AutomationElement window = Retry.WhileNull(() => studio.FindAnywhere("Synth lead"), Wait, Poll).Result ?? throw new TimeoutException("the editor did not open");
        studio.Need(Retry.WhileNull(() => window.FindFirstDescendant(studio.By.ByName("Section osc1")), Wait, Poll).Result);
        Assert.NotNull(window.FindFirstDescendant(studio.By.ByName("Add section")));
        studio.Picture(window, "synth-native-metal");
        studio.Picture(studio.Main, "studio-main-metal");   // the project is the workspace: the whole app has its look
    }

    /// <summary>
    /// The rest of #1824 through the real window: an option the song does not write yet is written into its section, a section is added and removed again, a value the
    /// block cannot take is refused with a message and leaves the text alone, and after all of it the saved text keeps every line it had (no source loss).
    /// </summary>
    [UiFact]
    public void Unwritten_options_sections_and_refusals_reach_the_song_and_lose_no_source()
    {
        using StudioApp first = StudioApp.Start();
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        string file = Path.Combine(scratch, "project", "song.amplet");
        File.WriteAllText(file, Song);

        using StudioApp studio = StudioApp.Start(scratch, new Dictionary<string, string> { ["AMPLE_EXPERIMENTAL"] = "sections" });
        studio.WaitForTab("song.amplet");
        studio.ChooseBlock("lead");
        studio.WaitFor("Synth editor").Patterns.Invoke.Pattern.Invoke();
        AutomationElement window = Retry.WhileNull(() => studio.FindAnywhere("Synth lead"), Wait, Poll).Result ?? throw new TimeoutException("the editor did not open");
        studio.Need(Retry.WhileNull(() => window.FindFirstDescendant(studio.By.ByName("Section osc1")), Wait, Poll).Result);
        string Saved()
        {
            studio.Menu("File", "Save");
            studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet"), Wait, Poll).Result);
            return OnDisk();
        }

        string OnDisk() => StudioApp.TextOf(file).Replace("\r\n", "\n", StringComparison.Ordinal);

        void AssertKeeps(string before, string text)
        {
            foreach (string line in before.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)) Assert.True(text.Contains(line, StringComparison.Ordinal), $"missing '{line}' in:\n{text}");
        }

        // an option the song does not write yet: smooth of mod1 is offered (#1811); a value typed there is written into mod 1
        TextBox smooth = (window.FindFirstDescendant(studio.By.ByName("smooth of mod1")) ?? throw new TimeoutException("no smooth box")).AsTextBox();
        smooth.Focus();   // focus-ok: a cell of the matrix commits when the focus leaves it
        smooth.Text = "5 ms";
        // a cell of the matrix commits when the focus leaves it (or on Enter), as when the person tabs on
        window.FindFirstDescendant(studio.By.ByName("Patch preset"))?.Focus();   // focus-ok: moving the focus away commits the cell
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet*"), Wait, Poll).Result);
        string withSmooth = Saved();
        // the value goes into the mod 1 line; every other byte of the song stays as it was
        Assert.Equal(Song.Replace("amount 20 % }", "amount 20 %  smooth 5 ms }", StringComparison.Ordinal), withSmooth);
        studio.Picture(window, "synth-native-unwritten");

        // a section is added from the bar and removed with its own button; the text is then what it was before
        (window.FindFirstDescendant(studio.By.ByName("Add section")) ?? throw new TimeoutException("no add button")).Patterns.Invoke.Pattern.Invoke();
        (Retry.WhileNull(() => studio.FindAnywhere("Add section env"), Wait, Poll).Result ?? throw new TimeoutException("no env in the add menu")).Patterns.Invoke.Pattern.Invoke();
        studio.Need(Retry.WhileNull(() => window.FindFirstDescendant(studio.By.ByName("Section env1")), Wait, Poll).Result);
        string withEnv = Saved();
        Assert.Matches(@"env 1 {", withEnv);
        AssertKeeps(withSmooth, withEnv);
        studio.Picture(window, "synth-native-section-added");
        (window.FindFirstDescendant(studio.By.ByName("Remove env1")) ?? throw new TimeoutException("no remove button")).Patterns.Invoke.Pattern.Invoke();
        UiAssert.True(Retry.WhileFalse(() => window.FindFirstDescendant(studio.By.ByName("Section env1")) is null, Wait, Poll).Result);
        Assert.Equal(withSmooth, Saved());

        // a value the option cannot take is never written: leaving the box puts the valid value back and the song stays as it was
        // (Enter on it shows the reason under the box: that needs a real key, see Enter_on_a_value_the_option_cannot_take_shows_the_reason)
        // the cards are built again after the removal: the box is looked up until it takes the focus (a slow desktop, as in Windows Sandbox, needs it)
        TextBox? cutoff = null;
        UiAssert.True(Retry.WhileFalse(() => TryFocus(window.FindFirstDescendant(studio.By.ByName("cutoff of filter1")), out cutoff), Wait, Poll).Result);
        cutoff!.Text = "loud";
        window.FindFirstDescendant(studio.By.ByName("Patch preset"))?.Focus();   // focus-ok: moving the focus away commits the cell
        UiAssert.True(Retry.WhileFalse(() => window.FindFirstDescendant(studio.By.ByName("cutoff of filter1"))?.AsTextBox().Text == "800 Hz", Wait, Poll).Result);
        Assert.Null(studio.DocumentTab("song.amplet*"));
        Assert.Equal(withSmooth, OnDisk());
        studio.Picture(window, "synth-native-refused");
    }

    /// <summary>Enter on a value the option cannot take keeps the text with the reason under the box (20 to 20000 Hz) and writes nothing (#1824). Real keys: test desktop only.</summary>
    [RealInputUiFact]
    public void Enter_on_a_value_the_option_cannot_take_shows_the_reason()
    {
        using StudioApp first = StudioApp.Start();
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        string file = Path.Combine(scratch, "project", "song.amplet");
        File.WriteAllText(file, Song);

        using StudioApp studio = StudioApp.Start(scratch, new Dictionary<string, string> { ["AMPLE_EXPERIMENTAL"] = "sections" });
        studio.WaitForTab("song.amplet");
        studio.ChooseBlock("lead");
        studio.WaitFor("Synth editor").Patterns.Invoke.Pattern.Invoke();
        AutomationElement window = Retry.WhileNull(() => studio.FindAnywhere("Synth lead"), Wait, Poll).Result ?? throw new TimeoutException("the editor did not open");
        AutomationElement cutoff = Retry.WhileNull(() => window.FindFirstDescendant(studio.By.ByName("cutoff of filter1")), Wait, Poll).Result ?? throw new TimeoutException("no cutoff box");
        studio.FocusForKeys(cutoff);
        studio.Keys(FlaUI.Core.WindowsAPI.VirtualKeyShort.CONTROL, FlaUI.Core.WindowsAPI.VirtualKeyShort.KEY_A);
        studio.Type("loud");
        studio.Keys(FlaUI.Core.WindowsAPI.VirtualKeyShort.ENTER);
        // the reason under the box: "not a number" for a word, the range ("20 to 20000 Hz") for a number outside it
        static bool IsRange(AutomationElement t) => t.Name == "not a number" || t.Name.Contains(" to ", StringComparison.Ordinal);
        AutomationElement? reason = Retry.WhileNull(
            () => window.FindAllDescendants(studio.By.ByControlType(FlaUI.Core.Definitions.ControlType.Text)).FirstOrDefault(IsRange),
            Wait, Poll).Result;
        studio.Picture(window, "synth-native-reason");
        Assert.NotNull(reason);
        Assert.Equal("loud", cutoff.AsTextBox().Text);
        Assert.Null(studio.DocumentTab("song.amplet*"));
        Assert.Equal(Song, StudioApp.TextOf(file).Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    private static bool TryFocus(AutomationElement? element, out TextBox? box)
    {
        box = element?.AsTextBox();
        if (box is null) return false;
        try
        {
            box.Focus();   // focus-ok: the box must hold the focus to commit when it leaves
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;   // the element was replaced while it was found
        }
    }
}
