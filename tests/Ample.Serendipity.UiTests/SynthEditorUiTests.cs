using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// The native synth 2.0 editor (#1805) through the real window, with UI Automation patterns only (no mouse, no keys): open it from the Properties of a synth block,
/// see the sections, the matrix and the options the song does not write yet, change one value and take it back with one Undo, then apply a preset and take that
/// back with one Undo too. Behind the experimental switch (AMPLE_EXPERIMENTAL=sections). Pictures: AMPLE_STUDIO_UITEST_SHOTS=&lt;folder&gt; (PrintWindow of the editor).
/// </summary>
public sealed class SynthEditorUiTests
{
    private const string Song = "composition \"synth\" { ample 1  tempo 110  master-seed 3 }\n\nsynth lead at 1 for 2 {\n  osc 1 { wave saw }\n"
        + "  filter 1 { type lowpass  cutoff 800 Hz }\n  lfo 1 { shape sine  rate 2 Hz }\n  mod 1 { from lfo1  to filter1.cutoff  amount 20 % }\n}\n\n"
        + "master master {\n  from lead.audio -> audio\n}\n";

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(200);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr window, IntPtr device, uint flags);

    // a picture of one window of the Studio (its own pixels, whatever is in front of it)
    private static void Picture(AutomationElement window, string name)
    {
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_UITEST_SHOTS") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        System.Drawing.Rectangle bounds = window.BoundingRectangle;
        using Bitmap bitmap = new(Math.Max(1, bounds.Width), Math.Max(1, bounds.Height));
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            IntPtr device = graphics.GetHdc();
            try
            {
                _ = PrintWindow(window.Properties.NativeWindowHandle.Value, device, 2);   // PW_RENDERFULLCONTENT
            }
            finally
            {
                graphics.ReleaseHdc(device);
            }
        }

        bitmap.Save(Path.Combine(folder, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
    }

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
        Picture(window, "synth-native-open");

        TextBox cutoff = (window.FindFirstDescendant(studio.By.ByName("cutoff of filter1")) ?? throw new TimeoutException("no cutoff box")).AsTextBox();
        cutoff.Text = "2 kHz";
        // no Focus(): a value set through the Value pattern commits at once
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet*"), Wait, Poll).Result);
        UiAssert.True(Retry.WhileFalse(() => window.FindFirstDescendant(studio.By.ByName("cutoff of filter1"))?.AsTextBox().Text.StartsWith('2') == true, Wait, Poll).Result);
        Picture(window, "synth-native-cutoff");
        studio.Menu("Edit", "Undo");
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet"), Wait, Poll).Result);   // one Undo: the saved text is back

        ComboBox presets = (window.FindFirstDescendant(studio.By.ByName("Patch preset")) ?? throw new TimeoutException("no preset box")).AsComboBox();
        _ = presets.Select("Pluck");
        (window.FindFirstDescendant(studio.By.ByName("Use preset")) ?? throw new TimeoutException("no preset button")).Patterns.Invoke.Pattern.Invoke();
        UiAssert.True(Retry.WhileFalse(() => window.FindFirstDescendant(studio.By.ByName("Section env1")) is not null, Wait, Poll).Result);
        Picture(window, "synth-native-preset");
        studio.Menu("Edit", "Undo");
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet"), Wait, Poll).Result);   // one Undo takes the whole preset back
        UiAssert.True(Retry.WhileFalse(() => window.FindFirstDescendant(studio.By.ByName("Section env1")) is null, Wait, Poll).Result);
    }
}
