using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// The native drum voice editor (NT9 d) through the real window, with UI Automation patterns only (no mouse, no keys): open it from the Properties of a drum-voice block,
/// change the preset of one voice, see the text patch (the tab is marked changed) and take it back with one Undo. The feature is behind the experimental switch, so the Studio
/// starts with AMPLE_EXPERIMENTAL=sections. Pictures: AMPLE_STUDIO_UITEST_SHOTS=&lt;folder&gt; (taken of the editor window itself with PrintWindow, never of the screen).
/// </summary>
public sealed class DrumVoiceEditorUiTests
{
    private const string Song = "composition \"voices\" { ample 1  tempo 110  master-seed 3 }\n\ndrum-voice kit at 1 for 2 {\n  voice kick { preset 808-kick  decay 600ms }\n"
        + "  voice snare { preset 909-snare }\n  pattern kick:x...x...x...x... snare:....x.......x...\n}\n\nmaster master {\n  from kit.audio -> audio\n}\n";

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

    // Picks an item of a combo box with patterns only and tries again until done() says the choice landed. FlaUI's Select(string) finds an item only when the
    // list has made it (a long list makes the visible part only) and gives null without a word; the editor also rebuilds the box after the write, so the box
    // is looked up again on every try and a try on a box that went away counts as not done.
    private static void Choose(StudioApp studio, Func<ComboBox?> box, string item, Func<bool> done)
    {
        bool chosen = Retry.WhileFalse(() =>
        {
            if (done()) return true;
            try
            {
                ComboBox? combo = box();
                if (combo is null) return false;
                combo.Expand();
                AutomationElement? entry = combo.FindFirstDescendant(studio.By.ByName(item).And(studio.By.ByControlType(ControlType.ListItem)));
                if (entry is null && combo.Patterns.ItemContainer.IsSupported)
                {
                    entry = combo.Patterns.ItemContainer.Pattern.FindItemByProperty(null, combo.Automation.PropertyLibrary.Element.Name, item);
                    if (entry is not null && entry.Patterns.VirtualizedItem.IsSupported) entry.Patterns.VirtualizedItem.Pattern.Realize();
                }

                if (entry is null) return false;
                if (entry.Patterns.ScrollItem.IsSupported) entry.Patterns.ScrollItem.Pattern.ScrollIntoView();
                entry.Patterns.SelectionItem.Pattern.Select();
                if (combo.Patterns.ExpandCollapse.IsSupported) combo.Collapse();
            }
            catch (Exception e) when (e is COMException or FlaUI.Core.Exceptions.FlaUIException or InvalidOperationException)
            {
                return false;   // the box was rebuilt under the try
            }

            return done();
        }, Wait, Poll).Result;
        UiAssert.True(chosen);
    }

    [UiFact]
    public void A_preset_change_in_the_editor_patches_the_song_and_one_Undo_takes_it_back()
    {
        using StudioApp first = StudioApp.Start();   // kept until the end: disposing it removes the scratch folder
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), Song);

        using StudioApp studio = StudioApp.Start(scratch, new Dictionary<string, string> { ["AMPLE_EXPERIMENTAL"] = "sections" });
        studio.WaitForTab("song.amplet");
        studio.ChooseBlock("kit");
        studio.WaitFor("Drum voice editor").Patterns.Invoke.Pattern.Invoke();
        AutomationElement window = Retry.WhileNull(() => studio.FindAnywhere("Drum voices of kit"), Wait, Poll).Result ?? throw new TimeoutException("the editor did not open");
        studio.Need(Retry.WhileNull(() => window.FindFirstDescendant(studio.By.ByName("Preset of kick")), Wait, Poll).Result);
        Assert.NotNull(window.FindFirstDescendant(studio.By.ByName("Preset of snare")));
        Picture(window, "drum-voice-native-open");

        // the text was patched: the tab says changed
        Choose(studio, () => window.FindFirstDescendant(studio.By.ByName("Preset of kick").And(studio.By.ByControlType(ControlType.ComboBox)))?.AsComboBox(), "909-kick",
            () => studio.DocumentTab("song.amplet*") is not null);
        // the editor draws itself again from the patched text: the box of the kick now says the new preset
        UiAssert.True(Retry.WhileFalse(() => window.FindFirstDescendant(studio.By.ByName("Preset of kick"))?.AsComboBox().SelectedItem?.Name == "909-kick", Wait, Poll).Result);
        Picture(window, "drum-voice-native-changed");

        studio.Menu("Edit", "Undo");
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet"), Wait, Poll).Result);   // one Undo: the saved text is back
    }

    [UiFact]
    public void The_mode_and_metal_cards_are_added_with_the_buttons_and_fit_a_narrow_window()
    {
        using StudioApp first = StudioApp.Start();
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), Song);

        using StudioApp studio = StudioApp.Start(scratch, new Dictionary<string, string> { ["AMPLE_EXPERIMENTAL"] = "sections" });
        studio.WaitForTab("song.amplet");
        studio.ChooseBlock("kit");
        studio.WaitFor("Drum voice editor").Patterns.Invoke.Pattern.Invoke();
        AutomationElement window = Retry.WhileNull(() => studio.FindAnywhere("Drum voices of kit"), Wait, Poll).Result ?? throw new TimeoutException("the editor did not open");
        Assert.NotNull(Retry.WhileNull(() => window.FindFirstDescendant(studio.By.ByName("Add mode to kick")), Wait, Poll).Result);
        window.FindFirstDescendant(studio.By.ByName("Add mode to kick"))!.Patterns.Invoke.Pattern.Invoke();
        Assert.NotNull(Retry.WhileNull(() => window.FindFirstDescendant(studio.By.ByName("mode 1 of kick")), Wait, Poll).Result);
        window.FindFirstDescendant(studio.By.ByName("Add metal to kick"))!.Patterns.Invoke.Pattern.Invoke();
        Assert.NotNull(Retry.WhileNull(() => window.FindFirstDescendant(studio.By.ByName("metal of kick")), Wait, Poll).Result);
        Assert.NotNull(window.FindFirstDescendant(studio.By.ByName("Cutoff sweep end (Hz) of kick")));
        Assert.False(window.FindFirstDescendant(studio.By.ByName("Add metal to kick"))!.IsEnabled);   // one metal layer
        Picture(window, "drum-voice-native-cards");
        foreach (int width in new[] { 300, 240 })
        {
            window.Patterns.Transform.Pattern.Resize(width, window.BoundingRectangle.Height);
            Thread.Sleep(700);   // the window lays itself out again
            Picture(window, "drum-voice-native-cards-" + width);
        }

        studio.Menu("Edit", "Undo");
        studio.Menu("Edit", "Undo");
        Assert.NotNull(Retry.WhileNull(() => studio.DocumentTab("song.amplet"), Wait, Poll).Result);   // two steps, two Undo: the saved text is back
    }

    [UiFact]
    public void The_kit_button_of_a_drums_block_opens_the_list_of_built_in_kits()
    {
        string song = "composition \"k\" { ample 1  tempo 110  master-seed 3 }\n\ndrums beat at 1 for 2 {\n  kit 808\n  pattern beat-A\n}\n\nmaster master {\n  from beat.audio -> audio\n}\n";
        using StudioApp first = StudioApp.Start();
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), song);

        using StudioApp studio = StudioApp.Start(scratch);
        studio.WaitForTab("song.amplet");
        studio.ChooseBlock("beat");
        _ = Task.Run(() => { try { studio.WaitFor("Choose kit").Patterns.Invoke.Pattern.Invoke(); } catch (System.Runtime.InteropServices.COMException) { } });   // the menu opens inside the call
        AutomationElement item = Retry.WhileNull(() => studio.FindAnywhere("ample-circuit"), Wait, TimeSpan.FromMilliseconds(20)).Result ?? throw new TimeoutException("the list did not open");
        AutomationElement popup = item;
        while (popup.ControlType != FlaUI.Core.Definitions.ControlType.Window && popup.Parent is not null) popup = popup.Parent;
        Picture(popup, "kit-menu");
        item.Patterns.Invoke.Pattern.Invoke();
        _ = studio.WaitForTab("song.amplet*");   // the kit line was written
    }
}
