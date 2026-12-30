using System.Drawing;
using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace Ample.Serendipity.UiTests;

/// <summary>Koda is pointed at things with a real mouse: Ctrl and drag looks at one thing, Ctrl+Shift and drag looks at one more.</summary>
[StudioCloses]
public sealed class KodaAimUiTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15), Poll = TimeSpan.FromMilliseconds(150);

    private const string Song = "composition \"n\" { ample 4  tempo 120  master-seed 1 }\n\ndrums beat at 1 for 4 {\n  pattern kick:x...x...x...x...\n}\n\n"
        + "synth lead at 1 for 4 {\n  notes 1:0:1:60:96\n}\n\nmixer console {\n  inputs 4\n  from beat.audio -> audio1\n  from lead.audio -> audio2\n}\n\n"
        + "master out {\n  from console.audio -> audio\n}\n";

    [RealInputUiFact]
    public void Ctrl_Shift_and_a_drag_adds_a_second_lane_and_a_third_thing()
    {
        using StudioApp first = StudioApp.Start();
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder, project = first.ProjectFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(project, "song.amplet"), Song);
        StudioApp.ChooseWorkflow(scratch, "nectar");
        using StudioApp studio = StudioApp.Start(scratch);
        studio.WaitForTab("song.amplet");
        AutomationElement playlist = Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByClassName("PlaylistView")), Wait, Poll).Result
            ?? throw new TimeoutException("no Playlist" + studio.Dump());
        studio.Menu("Assistance", "Koda", "Show Koda");
        AutomationElement koda = studio.WaitFor("Koda helper");
        Rectangle seen = Rectangle.Empty;
        bool Rests()
        {
            Rectangle before = seen;
            seen = koda.BoundingRectangle;
            return !seen.IsEmpty && seen == before;
        }

        UiAssert.True(Retry.WhileFalse(Rests, Wait, TimeSpan.FromMilliseconds(400)).Result, "Koda stands still once it has come in");
        Point Lane(string block) => new(playlist.BoundingRectangle.Left + 60, studio.OnLine(playlist, block, 2).Y);
        Point Head()
        {
            Rectangle box = koda.BoundingRectangle;
            return new Point(box.Left + (int)(box.Width * 0.36), box.Top + (int)(box.Height * 0.68));
        }

        void Says(string part) => UiAssert.True(Retry.WhileFalse(() => studio.StatusText().Contains(part, StringComparison.Ordinal), Wait, Poll).Result, part + ": " + studio.StatusText());

        studio.WhileHeld(VirtualKeyShort.CONTROL, () => studio.Sweep(Head(), Lane("beat"), FlaUI.Core.Input.MouseButton.Left));
        Says("the lane beat");
        studio.Pictures("koda-aim-one");
        void Add(Point to) => studio.WhileHeld(VirtualKeyShort.CONTROL, () => studio.WhileHeld(VirtualKeyShort.SHIFT, () => studio.Sweep(Head(), to, FlaUI.Core.Input.MouseButton.Left)));
        Add(Lane("lead"));
        Says("the lane beat and the lane lead");
        Add(studio.OnLine(playlist, "beat", 2.5));
        Says("the lane beat and the lane lead and ");
        studio.Pictures("koda-aim-three");
    }
}
