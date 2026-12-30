using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>The project's look (settings.look) on the sampler's card and editor and on an effect's card: pictures of both looks.</summary>
[StudioCloses]
public sealed class EditorLookUiTests
{
    private const string Song = "composition \"looks\" { ample 1  tempo 110  master-seed 3 }\n\nsampler s at 1 for 2 {\n"
        + "  zone 1 { file samples/a.wav  keys 36-59 }\n  zone 2 { file samples/b.wav  keys 60-84  loop { mode forward } }\n}\n\n"
        + "peq eq3 {\n  from s.audio -> audio\n  band 2 { hz 500 Hz  q 2 }\n}\n\n"
        + "master master {\n  from eq3.audio -> audio\n}\n";

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(200);

    [UiFact]
    public void The_sampler_and_an_effect_in_the_default_look() => Pictures("default");

    [UiFact]
    public void The_sampler_and_an_effect_in_the_metal_look() => Pictures("metal");

    // one second of a decaying tone with two overtones, 16-bit mono at 44.1 kHz
    private static byte[] Tone(double hz)
    {
        const int Rate = 44100;
        using MemoryStream stream = new();
        using BinaryWriter w = new(stream);
        w.Write("RIFF"u8);
        w.Write(36 + (Rate * 2));
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(Rate);
        w.Write(Rate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(Rate * 2);
        for (int i = 0; i < Rate; i++)
        {
            double t = (double)i / Rate, v = Math.Exp(-3 * t) * ((0.6 * Math.Sin(2 * Math.PI * hz * t)) + (0.25 * Math.Sin(4 * Math.PI * hz * t)) + (0.1 * Math.Sin(6 * Math.PI * hz * t)));
            w.Write((short)(v * 30000));
        }

        w.Flush();
        return stream.ToArray();
    }

    private static void Pictures(string look)
    {
        using StudioApp first = StudioApp.Start();   // kept until the end: disposing it removes the scratch folder
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), Song);
        Directory.CreateDirectory(Path.Combine(scratch, "project", "samples"));
        File.WriteAllBytes(Path.Combine(scratch, "project", "samples", "a.wav"), Tone(220));   // a real file, so the waveform shows
        File.WriteAllBytes(Path.Combine(scratch, "project", "samples", "b.wav"), Tone(440));
        string file = Path.Combine(scratch, "project", ".ample", "project.json");
        System.Text.Json.Nodes.JsonObject project = System.Text.Json.Nodes.JsonNode.Parse(StudioApp.TextOf(file))!.AsObject();
        project["settings"]!.AsObject()["look"] = look;
        File.WriteAllText(file, project.ToJsonString());

        using StudioApp studio = StudioApp.Start(scratch, new Dictionary<string, string> { ["AMPLE_EXPERIMENTAL"] = "sections" });
        studio.WaitForTab("song.amplet");
        studio.ChooseBlock("eq3");
        studio.Need(Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByName("Section band2")), Wait, Poll).Result);
        studio.Picture(studio.Main, "effect-" + look);

        studio.ChooseBlock("s");
        studio.WaitFor("Sampler editor");
        studio.Picture(studio.Main, "sampler-card-" + look);
        studio.WaitFor("Sampler editor").Patterns.Invoke.Pattern.Invoke();
        AutomationElement window = Retry.WhileNull(() => studio.FindAnywhere("Sampler s"), Wait, Poll).Result ?? throw new TimeoutException("the editor did not open");
        studio.Picture(window, "sampler-editor-" + look);
    }
}
