using Ample.Audio.Stk;

namespace Ample.Audio.Engine;

/// <summary>
/// The models of group 2 of the physical block: the FM instruments of STK (rhodey, wurley, tubebell, beethree, hevymetl, percflut, fmvoices).
/// An option left out or written auto sends nothing, so the voice is STK's own.
/// </summary>
internal static partial class PhysicalModels
{
    /// <summary>The FM models: the word of the option and the voice.</summary>
    private static readonly (string Name, Func<int, StkFm> Make)[] FmModels =
    [
        ("rhodey", rate => new StkRhodey(rate)),
        ("wurley", rate => new StkWurley(rate)),
        ("tubebell", rate => new StkTubeBell(rate)),
        ("beethree", rate => new StkBeeThree(rate)),
        ("hevymetl", rate => new StkHevyMetl(rate)),
        ("percflut", rate => new StkPercFlut(rate)),
        ("fmvoices", rate => new StkFmVoices(rate)),
    ];

    /// <summary>A percent option as 0..1, or null when it is left out or auto (the model's own).</summary>
    internal static double? Written(Func<string, string> text, string name)
    {
        string t = text(name);
        if (t is "" or "auto") return null;
        return Math.Clamp(PhysicalRenderer.Number(t, 0) / 100.0, 0.0, 1.0);
    }

    static partial void AddGroup2(Dictionary<string, PhysicalModel> models)
    {
        foreach ((string name, Func<int, StkFm> make) in FmModels)
        {
            models.Add(name, new PhysicalModel(name, (text, rate, _) => Fm(WithExact(make(rate), ExactOf(text)), text)));   // percflut reads it
        }

        models.Add("modalbar", new PhysicalModel("modalbar", (text, rate, _) => ModalBar(new StkModalBar(rate), text)));
        models.Add("bandedwg", new PhysicalModel("bandedwg", (text, rate, _) => BandedWG(new StkBandedWG(rate), text)));
        models.Add("voicform", new PhysicalModel("voicform", (text, rate, random) => VoicForm(new StkVoicForm(rate, random), text)));
        models.Add("mesh2d", new PhysicalModel("mesh2d", (text, _, _) => Mesh2D(new StkMesh2D(10, 10), text)));
        models.Add("resonate", new PhysicalModel("resonate", (text, rate, random) => Resonate(new StkResonate(rate, random), text)));
    }

    /// <summary>The presets of modalbar (STK control 16: 0 to 8) and of bandedwg (0 to 3), by the word of the preset option.</summary>
    internal static readonly string[] ModalBarPresets = ["marimba", "vibraphone", "agogo", "wood1", "reso", "wood2", "beats", "two-fixed", "clump"];

    internal static readonly string[] BandedPresets = ["bar", "tuned-bar", "glass", "bowl"];

    // the vibrato rate in Hz, or null for auto
    private static double? VibratoRate(Func<string, string> text) =>
        text("vibrato-rate") is { Length: > 0 } rate && rate != "auto" ? Math.Clamp(PhysicalRenderer.Number(rate, 6), 0, 20) : null;

    // modalbar: preset (16), then stick hardness (2), position (4), stick mix (8), vibrato depth (1) and rate
    private static StkModalBar ModalBar(StkModalBar bar, Func<string, string> text)
    {
        int preset = Array.IndexOf(ModalBarPresets, text("preset"));
        if (preset >= 0) bar.SetPreset(preset);
        if (Written(text, "hardness") is { } hardness) bar.ControlChange(2, hardness * 128);
        if (Written(text, "position") is { } position) bar.ControlChange(4, position * 128);
        if (Written(text, "stick") is { } stick) bar.ControlChange(8, stick * 128);
        if (Written(text, "vibrato") is { } depth) bar.ControlChange(1, depth * 128);
        if (VibratoRate(text) is { } hz) bar.SetVibratoRate(hz);
        return bar;
    }

    // bandedwg: preset (16); a pressure in percent bows (2; 0 % plucks), velocity plucks
    private static StkBandedWG BandedWG(StkBandedWG banded, Func<string, string> text)
    {
        int preset = Array.IndexOf(BandedPresets, text("preset"));
        if (preset >= 0) banded.SetPreset(preset);
        string pressure = text("pressure");
        if (pressure is not ("" or "velocity") && !Automation.Is(pressure) && Written(text, "pressure") is { } bow) banded.ControlChange(2, bow * 128);
        return banded;
    }

    // voicform: vowel (4), noise (2: voiced 1 - value, unvoiced 0.01 x value), vibrato depth (1) and rate
    private static StkVoicForm VoicForm(StkVoicForm voice, Func<string, string> text)
    {
        if (Written(text, "vowel") is { } vowel) voice.ControlChange(4, vowel * 128);
        if (Written(text, "noise") is { } noise) voice.ControlChange(2, noise * 128);
        if (Written(text, "vibrato") is { } depth) voice.ControlChange(1, depth * 128);
        if (VibratoRate(text) is { } hz) voice.SetVibratoRate(hz);
        return voice;
    }

    // mesh2d: size (2 and 4: 2 to 12 junctions a side), position (1: where it is struck, along the diagonal)
    private static StkMesh2D Mesh2D(StkMesh2D mesh, Func<string, string> text)
    {
        if (Written(text, "size") is { } size)
        {
            mesh.ControlChange(2, size * 128);
            mesh.ControlChange(4, size * 128);
        }

        if (Written(text, "position") is { } position) mesh.ControlChange(1, position * 128);
        return mesh;
    }

    // resonate: the pole radius (4: 0.9999 x value)
    private static StkResonate Resonate(StkResonate resonate, Func<string, string> text)
    {
        if (Written(text, "resonance") is { } radius) resonate.ControlChange(4, radius * 128);
        return resonate;
    }

    // the FM controls of STK under plain names: modulation (control 2), crossfade (4; fmvoices: vowel), vibrato depth (1), vibrato rate (Hz)
    private static StkFm Fm(StkFm fm, Func<string, string> text)
    {
        if (Written(text, "modulation") is { } modulation) fm.ControlChange(2, modulation * 128);
        if (Written(text, fm is StkFmVoices ? "vowel" : "crossfade") is { } crossfade) fm.ControlChange(4, crossfade * 128);
        if (Written(text, "vibrato") is { } depth) fm.ControlChange(1, depth * 128);
        if (VibratoRate(text) is { } hz) fm.SetModulationSpeed(hz);
        return fm;
    }
}
