using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// A key of the piano roll through the real window, with UI Automation patterns only (the roll's Value pattern plays a pitch, as a click on a key does): the key
/// of a clip that a synth reads plays the synth's twin; the key of a clip that a sampler 2.0 reads plays the plain tone and the status says why.
/// Pictures: AMPLE_STUDIO_UITEST_SHOTS=&lt;folder&gt; (the Studio's own window through PrintWindow, never the screen).
/// </summary>
public sealed class RollAuditionUiTests
{
    private const string Song = "composition \"audition\" { ample 1  tempo 120  master-seed 3 }\n\n"
        + "midi-clip keys at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\n"
        + "midi-clip chops at 1 for 1 {\n  notes 1:0:1:62:100\n}\n\n"
        + "synth lead {\n  from keys.notes -> notes\n}\n\n"
        + "sampler hit {\n  zone 1 { file samples/a.wav  keys 0-127  root 60 }\n  from chops.notes -> notes\n}\n\n"
        + "mixer mix {\n  from lead.audio -> audio1\n  from hit.audio -> audio2\n}\n\n"
        + "master master {\n  from mix.audio -> audio\n}\n";

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(200);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr window, IntPtr device, uint flags);

    [UiFact]
    public void A_key_plays_the_synth_twin_and_a_sampler_2_0_key_says_why_it_is_a_tone()
    {
        using StudioApp first = StudioApp.Start();   // kept until the end: disposing it removes the scratch folder
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), Song);
        Directory.CreateDirectory(Path.Combine(scratch, "project", "samples"));
        short[] tone = [.. Enumerable.Range(0, 22050).Select(i => (short)(((i * 37 % 4000) - 2000) * 4))];
        File.WriteAllBytes(Path.Combine(scratch, "project", "samples", "a.wav"), Ample.Audio.Engine.Wav.Encode(tone, 44100));

        using StudioApp studio = StudioApp.Start(scratch, new Dictionary<string, string> { ["AMPLE_EXPERIMENTAL"] = "sections" });
        studio.WaitForTab("song.amplet");

        studio.ChooseBlock("keys");
        AutomationElement roll = ShowRoll(studio);
        // the first press may hear the tone while the twin renders; the press after it plays the kept sound
        UiAssert.True(Retry.WhileFalse(() => Press(roll, "60") == "60 synth lead", Wait, TimeSpan.FromMilliseconds(500)).Result,
            $"the roll played '{roll.Patterns.Value.Pattern.Value.Value}'");
        Picture(studio.Main, "roll-audition-synth");

        studio.ChooseBlock("chops");
        roll = ShowRoll(studio);
        UiAssert.True(Retry.WhileFalse(() => Press(roll, "62") == "62 tone" && studio.StatusText().Contains("hit has no live voice", StringComparison.Ordinal),
            Wait, TimeSpan.FromMilliseconds(500)).Result,
            $"the roll played '{roll.Patterns.Value.Pattern.Value.Value}'");
        UiAssert.True(studio.StatusText().Contains("hit has no live voice", StringComparison.Ordinal), $"status: '{studio.StatusText()}'");
        Picture(studio.Main, "roll-audition-sampler-two");
    }

    // the Piano roll view, then the roll itself (the tab and the roll share the name; the roll's class tells them apart)
    // a key press through the roll's value pattern; the value is what the roll heard last
    private static string Press(AutomationElement roll, string pitch)
    {
        roll.Patterns.Value.Pattern.SetValue(pitch);
        Thread.Sleep(300);
        return roll.Patterns.Value.Pattern.Value.Value;
    }

    private static AutomationElement ShowRoll(StudioApp studio)
    {
        studio.Need(Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByName("Piano roll").And(studio.By.ByControlType(FlaUI.Core.Definitions.ControlType.TabItem))),
            Wait, Poll).Result).AsTabItem().Select();
        return studio.Need(Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByName("Piano roll").And(studio.By.ByClassName("PianoRollView"))), Wait, Poll).Result);
    }

    private static void Picture(AutomationElement window, string name)
    {
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_UITEST_SHOTS") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        Rectangle bounds = window.BoundingRectangle;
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
}
