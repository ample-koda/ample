using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The curve of the peq panel is worked out with the biquads of the engine (numbers measured on the engine in PeqTwoTests), and pictures of the panel (AMPLE_SHOTS_DIR).</summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class PeqPanelTests
{
    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        return SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    }

    private const string Song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\npeq eq1 {\n  band1_type lowcut\n  band1_hz 2000 Hz\n  band1_q 0.7071\n"
        + "  band 1 { slope 24 }\n  band 7 { hz 3000 Hz  gain 6 dB  q 1 }\n  band 8 { type tilt  hz 1000 Hz  gain 4 dB }\n"
        + "  phase { mode linear  quality medium  follow-curves on }\n  output { gain -2 dB }\n}\n";

    private static (BlockNode Node, Ample.Audio.Voice.PeqPatch Patch) Read()
    {
        Environment.SetEnvironmentVariable("AMPLE_EXPERIMENTAL", "sections");
        AmpleDocument doc = Parser.Parse(Song, Spec, new ParseOptions { RequireProjectLine = false });
        BlockNode node = doc.Blocks.Single(b => b.Name == "eq1");
        return (node, Ample.Audio.Voice.SynthPatchReader.ReadPeq("eq1", node.Sections, Spec.Templates["peq"].Sections));
    }

    [Fact]
    public void The_linear_phase_delay_is_the_one_the_engine_has_and_an_eq_with_sections_has_the_curve_of_its_biquads()
    {
        Assert.Equal(8192 / 2 * 1000.0 / 44100, Ample.Audio.Voice.PeqResponse.LinearDelayMs("medium"), 6);
        Environment.SetEnvironmentVariable("AMPLE_EXPERIMENTAL", "sections");
        string text = "composition " + (char)34 + "x" + (char)34 + " { ample 1  tempo 100  master-seed 1 }" + (char)10 + (char)10 + "eq e1 {" + (char)10
            + "  mid 6 dB" + (char)10 + "  mid { hz 1000 Hz  q 4 }" + (char)10 + "}" + (char)10;
        AmpleDocument doc = Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });
        BlockNode node = doc.Blocks.Single(b => b.Name == "e1");
        Ample.Audio.Voice.EqPatch patch = Ample.Audio.Voice.SynthPatchReader.ReadEq("e1", node.Sections, Spec.Templates["eq"].Sections);
        Dictionary<string, string> values = node.Parameters.ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
        Assert.InRange(EffectMath.EqualizerResponse(1000, values, patch), 5.8, 6.2);
        Assert.True(EffectMath.EqualizerResponse(2000, values, patch) < EffectMath.EqualizerResponse(2000, values) - 1);
    }

    [Fact]
    public void The_curve_has_the_gains_the_engine_measures_for_slopes_bands_7_and_8_and_the_output_gain()
    {
        (BlockNode node, Ample.Audio.Voice.PeqPatch patch) = Read();
        Dictionary<string, string> values = node.Parameters.ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
        // 24 dB per octave low cut at 2 kHz: -25.5 dB an octave below (engine: -25.50), plus about 2 dB of band 7 and the tilt; the output gain is -2 dB
        Assert.InRange(EffectMath.PeqResponse(1000, values, patch) + 2, -24.5, -22.5);
        Assert.InRange(EffectMath.PeqResponse(8000, values, patch) + 2, 1, 6.5);
        // without the sections the flat six bands only, as before
        Assert.InRange(EffectMath.PeqResponse(1000, values), -13.6, -12.3);
        Assert.Equal(0, EffectMath.PeqResponse(1000, new Dictionary<string, string>()), 6);
    }

    // every band has a handle, and a band with a section writes its section (run in the same STA thread as the pictures: the panel keeps brushes per thread)
    private static void HandleChecks()
    {
        {
            {
                (BlockNode node, Ample.Audio.Voice.PeqPatch patch) = Read();
                List<IReadOnlyList<(string Name, string Value)>> writes = [];
                EffectPanelContext context = new("peq", node.Parameters.ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal), Spec.Templates["peq"].ParameterSpecs, 100, 4, writes.Add)
                {
                    LiveMeter = () => null,
                    Peq = patch,
                };
                EffectPlot plot = Descendants<EffectPlot>(EffectPanels.Build(context)!).Single();
                Action<string, string> show = context.Show!;   // of this panel: the next line makes another one
                Assert.Equal(8, plot.Handles.Count);
                Assert.Contains(Descendants<TextBlock>(EffectPanels.Build(context)!), n => n.Text.Contains("43 filter redesigns per second", StringComparison.Ordinal));
                PlotHandle seven = plot.Handles.Single(h => h.Name == "Band 7");
                seven.Nudge(12, 2);
                seven.Commit();
                Assert.Equal([("band7.hz", "6000 Hz"), ("band7.gain", "7 dB")], Assert.Single(writes));
                PlotHandle two = plot.Handles.Single(h => h.Name == "Band 2");
                two.Nudge(0, 2);
                two.Commit();
                Assert.Equal("band2_gain", writes[1][1].Name);
                double before = seven.At().X;
                show("band7.hz", "9000 Hz");   // turned in the list: the curve and its handle follow, and nothing is written
                Assert.True(seven.At().X > before);
                Assert.Equal(2, writes.Count);
            }
        }
    }

    private const string FewSections = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\npeq eq2 {\n  band3_hz 900 Hz\n  band3_gain 3 dB\n  band 1 { slope 24 }\n}\n";

    // every band has rows and a handle, also without a section; an edit writes the section (on the STA thread of the pictures)
    private static void AbsentBandChecks()
    {
        Environment.SetEnvironmentVariable("AMPLE_EXPERIMENTAL", "sections");
        AmpleDocument doc = Parser.Parse(FewSections, Spec, new ParseOptions { RequireProjectLine = false });
        BlockNode node = doc.Blocks.Single(b => b.Name == "eq2");
        IReadOnlyList<SectionGroup> groups = SectionRows.Of(node, Spec.Templates["peq"]);
        Assert.Equal(["band1", "band2", "band3", "band4", "band5", "band6", "band7", "band8"], groups.Where(g => g.Path.StartsWith("band", StringComparison.Ordinal)).Select(g => g.Path));
        SectionRow hz = groups.Single(g => g.Path == "band3").Rows.Single(r => r.Name == "hz");
        Assert.Equal(("band3.hz", false, "900 Hz"), (hz.Path, hz.Written, hz.Default));   // the flat option shows as the greyed value
        Assert.Equal("4000 Hz", groups.Single(g => g.Path == "band7").Rows.Single(r => r.Name == "hz").Default);
        // the edit of a row of such a band writes its section
        EditResult edit = Edits.SetParameter(doc, "eq2", hz.Path, "1000 Hz", Spec);
        Assert.Contains("  band 3 { hz 1000 Hz }", Edits.Apply(string.Join('\n', doc.Lines), edit.Edits), StringComparison.Ordinal);

        // a handle for each of the eight bands; a drag of band 8 writes band8.hz and band8.gain
        Ample.Audio.Voice.PeqPatch patch = Ample.Audio.Voice.SynthPatchReader.ReadPeq("eq2", node.Sections, Spec.Templates["peq"].Sections);
        List<IReadOnlyList<(string Name, string Value)>> writes = [];
        EffectPanelContext context = new("peq", node.Parameters.ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal), Spec.Templates["peq"].ParameterSpecs, 100, 4, writes.Add)
        {
            LiveMeter = () => null,
            Peq = patch,
        };
        EffectPlot plot = Descendants<EffectPlot>(EffectPanels.Build(context)!).Single();
        Assert.Equal(8, plot.Handles.Count);
        PlotHandle eight = plot.Handles.Single(h => h.Name == "Band 8");
        eight.Nudge(-12, 2);
        eight.Commit();
        Assert.Equal([("band8.hz", "8000 Hz"), ("band8.gain", "1 dB")], Assert.Single(writes));
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject d) continue;
            if (d is T hit) yield return hit;
            foreach (T inner in Descendants<T>(d)) yield return inner;
        }
    }

    [Fact]
    public void The_panel_has_a_handle_per_band_and_is_drawn_whole_at_two_widths_and_two_scales()
    {
        string? dir = Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR");
        Exception? failed = null;
        WpfThread.Run(() => { try { Shoot(dir); } catch (Exception ex) { failed = ex; } });
        Assert.Null(failed);
    }

    private static void Shoot(string? dir)
    {
        HandleChecks();
        AbsentBandChecks();
        if (dir is not null) Directory.CreateDirectory(dir);
        (BlockNode node, Ample.Audio.Voice.PeqPatch patch) = Read();
        foreach (double width in new[] { 300.0, 760.0 })
        {
            foreach (double scale in new[] { 1.0, 1.5 })
            {
                PropertiesPanel panel = new() { SectionsOverride = node, Width = width };
                panel.Show(node, Spec, null);
                EffectPanelContext context = new("peq", node.Parameters.ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal), Spec.Templates["peq"].ParameterSpecs, 100, 4, _ => { })
                {
                    LiveMeter = () => null,
                    Peq = patch,
                };
                FrameworkElement built = EffectPanels.Build(context)!;
                Grid host = new() { Width = width, Background = Brushes.Black };
                StackPanel stack = new();
                stack.Children.Add(built);
                stack.Children.Add(panel);
                host.Children.Add(stack);
                host.LayoutTransform = new ScaleTransform(scale, scale);
                host.Measure(new Size(width * scale, 3000));
                host.Arrange(new Rect(0, 0, host.DesiredSize.Width, host.DesiredSize.Height));
                host.UpdateLayout();
                Assert.True(host.DesiredSize.Width > 0 && host.DesiredSize.Height > 100);
                if (dir is null) continue;
                RenderTargetBitmap bmp = new((int)Math.Ceiling(host.DesiredSize.Width), (int)Math.Ceiling(host.DesiredSize.Height), 96, 96, PixelFormats.Pbgra32);
                bmp.Render(host);
                PngBitmapEncoder png = new();
                png.Frames.Add(BitmapFrame.Create(bmp));
                using FileStream file = File.Create(Path.Combine(dir, $"peq-w{width:0}-{scale * 100:0}.png"));
                png.Save(file);
            }
        }
    }

    [Fact]
    public void A_write_to_the_band_sections_of_an_eq_goes_into_the_section_and_adds_one_that_is_missing()
    {
        Environment.SetEnvironmentVariable("AMPLE_EXPERIMENTAL", "sections");
        string text = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\neq e1 {\n  low_hz 300 Hz\n  mid { gain 2 dB }\n  output { gain -1 dB }\n}\n";
        AmpleDocument doc = Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });
        (string? one, string? error) = BlockGraph.WithParameter(doc, text, "e1", "mid.q", "3", Spec);
        Assert.Null(error);
        Assert.Contains("  mid { gain 2 dB  q 3 }\n", one, StringComparison.Ordinal);
        (string? two, string? error2) = BlockGraph.WithParameter(doc, text, "e1", "high.q", "1.5", Spec);
        Assert.Null(error2);
        Assert.Contains("high {", two, StringComparison.Ordinal);
        Assert.DoesNotContain(Parser.Parse(two!, Spec, new ParseOptions { RequireProjectLine = false }).Diagnostics, d => d.Severity == Severity.Error);
    }
}
