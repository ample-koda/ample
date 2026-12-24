using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// #2516: every number and choice parameter of every effect, swept on a fixed signal. Two rules per parameter:
/// its default written out plays the same as leaving it out, and another value from the template's own range changes the sound.
/// A parameter that breaks a rule is listed in parameter-sweep.tsv with a reason; a new break, or a listed one that no longer breaks, fails.
/// After a deliberate change set AMPLE_UPDATE_PARAMETER_SWEEP=1 and run once: new rows get the reason "not checked yet", which must then be replaced.
/// </summary>
[Trait("Category", "Engine")]
public sealed class ParameterSweepTests
{
    private const int Rate = 16000;
    private const int Bar = 2 * Rate;
    private const string Unchecked = "not checked yet";

    // lines every render of a block type needs (as RendererVersionPinTests)
    private static readonly Dictionary<string, string> Base = new(StringComparer.Ordinal)
    {
        ["convolution"] = "  file \"probe.wav\"\n",
        ["ambience"] = "  file \"probe.wav\"\n",
    };

    private static short[] Signal(double hz, double swell, int phase) =>
        [.. Enumerable.Range(0, 2 * Bar).Select(i => (short)Math.Round(14000 * Math.Abs(Math.Sin(Math.PI * (i + phase) / (Rate * swell))) * Math.Sin(2 * Math.PI * hz * (i + phase) / Rate)))];

    private static readonly Lazy<string> ProbeProject = new(() =>
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-parameter-sweep");
        Directory.CreateDirectory(root);
        uint state = 12345;
        short[] burst = new short[Rate / 4];
        for (int i = 0; i < burst.Length; i++)
        {
            state = (state * 1664525) + 1013904223;
            burst[i] = (short)(((int)(state >> 17) - 16384) >> (i * 8 / burst.Length));
        }

        File.WriteAllBytes(Path.Combine(root, "probe.wav"), Wav.Encode(burst, Rate));
        return root;
    });

    private static string SweepFile([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "parameter-sweep.tsv");

    private static async Task<string> HashAsync(IBlockRenderer renderer, string lines)
    {
        string body = Base.GetValueOrDefault(renderer.BlockType, string.Empty) + lines;
        string song = "composition \"x\" { ample 3  tempo 120  master-seed 7 }\n\n" + renderer.BlockType + " c {\n" + body + "}\n";
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "c");
        byte[] input = StereoWav.Encode(new StereoBuffer(Signal(220, 0.25, 0), Signal(330, 0.3, 4000)), Rate);
        Dictionary<string, byte[]> inputs = new() { ["in"] = input, ["key"] = Wav.Encode(Signal(90, 0.4, 0), Rate) };
        if (renderer.BlockType is "talkbox" or "vocoder") inputs["modulator"] = Wav.Encode(Signal(140, 0.15, 0), Rate);
        if (renderer.BlockType == "vocoder") inputs["carrier"] = input;
        RenderRequest request = new(block, EngineRig.Spec.Templates[renderer.BlockType], Rate, Bar, 1, 2, new HashSet<int> { 1, 2 }, inputs, 7, ProbeProject.Value);
        IReadOnlyList<RenderOutput> outputs = await renderer.RenderAsync(request, CancellationToken.None);
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (RenderOutput output in outputs.OrderBy(o => o.Role, StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(output.Role));
            hash.AppendData(output.Data);
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static string Written(string value) => value.Contains(' ', StringComparison.Ordinal) && !value.StartsWith('"') && !char.IsDigit(value[0]) && value[0] != '-' ? "\"" + value + "\"" : value;

    // another value from the template's own range: the next option of a choice, a number a quarter of the range away (inside min and max)
    internal static string? Other(TemplateParameterSpec p)
    {
        if (p.Kind == "choice")
        {
            return p.Options?.FirstOrDefault(o => !string.Equals(o, p.Default, StringComparison.OrdinalIgnoreCase));
        }

        if (p.Kind != "number" || p.Min is not double min || p.Max is not double max || max <= min) return null;
        string text = p.Default.Trim();
        int end = 0;
        while (end < text.Length && (char.IsDigit(text[end]) || text[end] is '-' or '+' or '.')) end++;
        bool known = double.TryParse(text[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out double value);
        string unit = p.Unit ?? (known ? text[end..].Trim() : string.Empty);
        double step = (max - min) / 4, other = !known ? min + ((max - min) / 2) : value + step <= max ? value + step : value - step;
        if (p.Step is double grid && grid > 0) other = min + (Math.Round((other - min) / grid) * grid);
        if (known && Math.Abs(other - value) < 1e-9) return null;
        string number = other.ToString("0.####", CultureInfo.InvariantCulture);
        return unit.Length > 0 ? number + " " + unit : number;
    }

    private static async Task<(SortedDictionary<string, string> Found, int Swept)> SweepAsync()
    {
        SortedDictionary<string, string> found = new(StringComparer.Ordinal);
        int swept = 0;
        foreach (IBlockRenderer renderer in AudioEffects.All.Concat(ExtraEffects.All).Concat(TrimBlock.All).GroupBy(r => r.BlockType, StringComparer.Ordinal).Select(g => g.First()))
        {
            TemplateSpec template = EngineRig.Spec.Templates[renderer.BlockType];
            string plain;
            try
            {
                plain = await HashAsync(renderer, string.Empty);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                found[renderer.BlockType + "\t*"] = "the plain block does not render: " + e.GetType().Name;
                continue;
            }

            foreach (TemplateParameterSpec p in template.ParameterSpecs.Values.Where(x => x.AffectsOutput && x.Kind is "number" or "choice"))
            {
                string key = renderer.BlockType + "\t" + p.Name;
                if (p.Name == "enabled") continue;   // off is the bypass: proven by the bypass tests
                swept++;
                List<string> broken = [];
                if (p.Default.Trim().Length > 0)
                {
                    try
                    {
                        if (await HashAsync(renderer, "  " + p.Name + " " + Written(p.Default.Trim()) + "\n") != plain) broken.Add("default written differs from omitted");
                    }
                    catch (Exception e) when (e is not OutOfMemoryException)
                    {
                        broken.Add("default written does not render");
                    }
                }

                string? other = Other(p);
                if (other is null)
                {
                    broken.Add("no other value in the template's range");
                }
                else
                {
                    try
                    {
                        if (await HashAsync(renderer, "  " + p.Name + " " + Written(other) + "\n") == plain) broken.Add("value " + other + " changes nothing");
                    }
                    catch (Ample.Core.Abstractions.AmpleException e) when (e.DiagnosticCode == "AMP5350" && e.Message.Contains("is not installed", StringComparison.Ordinal))
                    {
                        // a ready-made impulse response comes from a pack that a fresh checkout (CI) has not made: the machine, not the parameter.
                        // Not swept then (review of ample#704): the minimum count must not include it
                        swept--;
                    }
                    catch (Exception e) when (e is not OutOfMemoryException)
                    {
                        broken.Add("value " + other + " does not render");
                    }
                }

                if (broken.Count > 0) found[key] = string.Join("; ", broken);
            }
        }

        return (found, swept);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Every_effect_parameter_changes_the_sound_and_its_default_equals_omitting_it()
    {
        (SortedDictionary<string, string> found, int swept) = await SweepAsync();
        Assert.True(swept >= 290, $"only {swept} parameters were swept");   // an empty sweep proves nothing
        string file = SweepFile();
        Dictionary<string, (string Finding, string Reason)> listed = File.Exists(file)
            ? File.ReadAllLines(file).Where(l => l.Length > 0 && !l.StartsWith('#')).Select(l => l.Split('\t')).ToDictionary(c => c[0] + "\t" + c[1], c => (c[2], c[3]), StringComparer.Ordinal)
            : new(StringComparer.Ordinal);
        if (Environment.GetEnvironmentVariable("AMPLE_UPDATE_PARAMETER_SWEEP") == "1")
        {
            StringBuilder text = new("# type\tparameter\tfinding\treason (ParameterSweepTests, #2516). Replace \"" + Unchecked + "\" with the reason or fix the block.\n");
            foreach ((string key, string finding) in found)
            {
                string reason = listed.TryGetValue(key, out (string Finding, string Reason) row) && row.Finding == finding ? row.Reason : Unchecked;
                text.Append(key).Append('\t').Append(finding).Append('\t').Append(reason).Append('\n');
            }

            File.WriteAllText(file, text.ToString());
            return;
        }

        List<string> wrong = [];
        foreach ((string key, string finding) in found)
        {
            if (!listed.TryGetValue(key, out (string Finding, string Reason) row)) wrong.Add("new: " + key.Replace('\t', '.') + ": " + finding);
            else if (row.Finding != finding) wrong.Add("changed: " + key.Replace('\t', '.') + ": " + finding + " (listed: " + row.Finding + ")");
            else if (string.IsNullOrWhiteSpace(row.Reason) || row.Reason.Trim() == Unchecked) wrong.Add("no reason: " + key.Replace('\t', '.'));   // review of ample#704
        }

        wrong.AddRange(listed.Keys.Where(k => !found.ContainsKey(k)).Select(k => "fixed, remove the row: " + k.Replace('\t', '.')));
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Theory]
    [InlineData("choice", "precise", null, null, null, null, "legacy")]
    [InlineData("number", "-18 dB", -60.0, 0.0, null, "dB", "-3 dB")]
    [InlineData("number", "0 dB", -60.0, 0.0, null, "dB", "-15 dB")]
    [InlineData("number", "50", 0.0, 100.0, 5.0, null, "75")]
    [InlineData("number", "auto", 0.0, 100.0, null, null, "50")]
    public void Other_picks_a_value_inside_the_template_range(string kind, string def, double? min, double? max, double? step, string? unit, string expected)
    {
        TemplateParameterSpec p = new("x", "x", "text", def, null, false, false, kind, kind == "choice" ? ["precise", "legacy"] : null, min, max, step, unit);
        Assert.Equal(expected, Other(p));
    }
}
