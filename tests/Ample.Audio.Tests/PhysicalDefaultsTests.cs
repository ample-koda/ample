using System.Globalization;
using System.Text.Json;
using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>
/// Every model of the physical block (all groups): each option written at the template's default sounds the same as leaving it out, and the
/// numbers the code takes as defaults are the template's.
/// </summary>
public sealed class PhysicalDefaultsTests
{
    private const int Rate = 44100;
    private static readonly JsonElement Template = JsonDocument.Parse(File.ReadAllText(Path.Combine(FindRoot(), "spec", "templates", "physical.json"))).RootElement;

    public static TheoryData<string> AllModels() => [.. PhysicalModels.All.Keys.Order()];

    [Theory]
    [MemberData(nameof(AllModels))]
    [Trait("Speed", "Slow")]
    public void Each_option_written_at_its_default_is_the_same_as_leaving_it_out(string model)
    {
        double[] empty = Play(model, null, null);
        // tuning is left out: the renderer reads it with the song's version (PhysicalTuningPinTests)
        foreach ((string name, string value) in Defaults().Where(d => d.Key is not ("enabled" or "model" or "tuning")))
        {
            Assert.True(FirstDifference(Play(model, name, value), empty) == -1, $"{model}: writing {name} {value} changes the sound");
        }
    }

    [Fact]
    public void The_defaults_in_the_code_are_the_template_s()
    {
        Dictionary<string, string> defaults = Defaults();
        foreach ((string name, double value) in PhysicalModels.OptionDefaults)
        {
            // an auto default (the flute options a preset sets) names its value in the doc
            string text = defaults[name] == "auto" ? Docs()[name].Split("auto: ")[1] : defaults[name];
            double written = double.Parse(text.Split(' ')[0], CultureInfo.InvariantCulture);
            Assert.True(written == value, $"{name}: template {defaults[name]}, code {value}");
        }
    }

    private static Dictionary<string, string> Docs() =>
        Template.GetProperty("parameters").EnumerateArray().ToDictionary(p => p.GetProperty("name").GetString()!, p => p.GetProperty("doc").GetString()!);

    private static Dictionary<string, string> Defaults() =>
        Template.GetProperty("parameters").EnumerateArray().ToDictionary(p => p.GetProperty("name").GetString()!, p => p.GetProperty("default").GetString()!);

    private static double[] Play(string model, string? name, string? value)
    {
        Func<string, string> text = n => n == "model" ? model : n == name ? value! : string.Empty;
        double[] y = new double[Rate / 4];
        PhysicalRenderer.Note[] notes = [new PhysicalRenderer.Note(0, Rate / 8, 62, 100), new PhysicalRenderer.Note(Rate / 16, Rate / 8, 69, 90)];
        PhysicalRenderer.Render(PhysicalRenderer.Knobs.Of(text), text, notes, Rate, 1, y);
        return y;
    }

    private static int FirstDifference(double[] a, double[] b)
    {
        for (int i = 0; i < a.Length; i++)
        {
            if (BitConverter.DoubleToInt64Bits(a[i]) != BitConverter.DoubleToInt64Bits(b[i])) return i;
        }

        return -1;
    }

    private static string FindRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }
}
