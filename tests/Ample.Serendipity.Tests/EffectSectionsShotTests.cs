using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Pictures of the compressor and limiter panels and the chorus and eq sections at 300 and 760 px, 100 and 150 % (written only when AMPLE_SHOTS_DIR is set).</summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class EffectSectionsShotTests
{
    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    [Fact]
    public void The_compressor_panel_and_the_chorus_sections_are_drawn_whole()
    {
        string? dir = Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        Exception? failed = null;
        WpfThread.Run(() => { try { Shoot(dir); } catch (Exception ex) { failed = ex; } });
        Assert.Null(failed);
    }

    private static void Shoot(string dir)
    {
        Directory.CreateDirectory(dir);
        string text = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\ncompressor squeeze {\n  threshold -20 dB\n  ratio 0.6\n  curve { type vintage  knee 9 dB  range 12 dB }\n}\n\n"
            + "chorus wide {\n  mix 60 %\n  voices { count 4 }\n  lfo { shape sine }\n}\n\n"
            + "gate tight {\n  threshold -32 dB\n  release 120 ms\n  curve { ratio 6  knee 6 dB  range 30 dB  hysteresis 12 dB }\n  detector { lookahead 6 ms }\n}\n\n"
            + "limiter cap {\n  ceiling -3 dB\n  release 120 ms\n  input { gain 9 dB }\n  curve { knee 6 dB }\n  detector { true-peak on }\n}\n\n"
            + "eq tone {\n  low { gain 6 dB  q 1.5 }\n  mid { gain -5 dB  hz auto(1:400, 5:2500)  q 3 }\n  high { gain 3 dB  hz 3000 Hz  q 0.7 }\n  output { gain -1 dB }\n}\n";
        Environment.SetEnvironmentVariable("AMPLE_EXPERIMENTAL", "sections");
        AmpleDocument doc = Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });
        foreach (double width in new[] { 300.0, 760.0 })
        {
            foreach (double scale in new[] { 1.0, 1.5 })
            {
                foreach (string name in new[] { "squeeze", "wide", "tone", "cap", "tight" })
                {
                    BlockNode node = doc.Blocks.Single(b => b.Name == name);
                    PropertiesPanel panel = new() { SectionsOverride = node, Width = width };
                    panel.Show(node, Spec, null);
                    Grid host = new() { Width = width, Background = Brushes.Black };
                    StackPanel stack = new();
                    if (name == "squeeze")
                    {
                        // the compressor panel of the Properties (the song document is not needed for it): the curve of the sections and the played reduction
                        EffectPanelContext context = new("compressor", node.Parameters.ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal),
                            Spec.Templates["compressor"].ParameterSpecs, 100, 4, _ => { })
                        {
                            LiveMeter = () => null,
                            PlayedReduction = () => 7.5,
                            Compressor = Ample.Audio.Voice.SynthPatchReader.ReadCompressor(name, node.Sections, Spec.Templates["compressor"].Sections),
                        };
                        FrameworkElement built = EffectPanels.Build(context)!;
                        foreach (LiveMeterStrip strip in Descendants<LiveMeterStrip>(built)) strip.Update();
                        stack.Children.Add(built);
                    }

                    if (name == "tight")
                    {
                        // the gate panel: the curve with ratio, knee and range, the close level, and the played reduction
                        EffectPanelContext context = new("gate", node.Parameters.ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal),
                            Spec.Templates["gate"].ParameterSpecs, 100, 4, _ => { })
                        {
                            LiveMeter = () => null,
                            PlayedReduction = () => 18,
                            Gate = Ample.Audio.Voice.SynthPatchReader.ReadGate(name, node.Sections, Spec.Templates["gate"].Sections),
                        };
                        FrameworkElement built = EffectPanels.Build(context)!;
                        foreach (LiveMeterStrip strip in Descendants<LiveMeterStrip>(built)) strip.Update();
                        stack.Children.Add(built);
                    }

                    if (name == "cap")
                    {
                        // the limiter panel: the curve with the gain in and the knee, and the played reduction in its meter strip
                        EffectPanelContext context = new("limiter", node.Parameters.ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal),
                            Spec.Templates["limiter"].ParameterSpecs, 100, 4, _ => { })
                        {
                            LiveMeter = () => null,
                            PlayedReduction = () => 4.5,
                            Limiter = Ample.Audio.Voice.SynthPatchReader.ReadLimiter(name, node.Sections, Spec.Templates["limiter"].Sections),
                        };
                        FrameworkElement built = EffectPanels.Build(context)!;
                        foreach (LiveMeterStrip strip in Descendants<LiveMeterStrip>(built)) strip.Update();
                        stack.Children.Add(built);
                    }

                    if (name == "tone")
                    {
                        // the eq panel: its curve from the sections, then the Q and mid-hz rows of the Properties
                        EffectPanelContext context = new("eq", node.Parameters.ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal),
                            Spec.Templates["eq"].ParameterSpecs, 100, 4, _ => { })
                        {
                            Eq = Ample.Audio.Voice.SynthPatchReader.ReadEq(name, node.Sections, Spec.Templates["eq"].Sections),
                        };
                        stack.Children.Add(EffectPanels.Build(context)!);
                    }

                    stack.Children.Add(panel);
                    host.Children.Add(stack);
                    host.LayoutTransform = new ScaleTransform(scale, scale);
                    host.Measure(new Size(width * scale, 2400));
                    host.Arrange(new Rect(0, 0, host.DesiredSize.Width, host.DesiredSize.Height));
                    host.UpdateLayout();
                    RenderTargetBitmap bmp = new((int)Math.Ceiling(host.DesiredSize.Width), (int)Math.Ceiling(host.DesiredSize.Height), 96, 96, PixelFormats.Pbgra32);
                    bmp.Render(host);
                    PngBitmapEncoder png = new();
                    png.Frames.Add(BitmapFrame.Create(bmp));
                    using FileStream file = File.Create(Path.Combine(dir, $"{name}-w{width:0}-{scale * 100:0}.png"));
                    png.Save(file);
                }
            }
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        if (root is T hit) yield return hit;
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject d) continue;
            foreach (T found in Descendants<T>(d)) yield return found;
        }
    }
}
