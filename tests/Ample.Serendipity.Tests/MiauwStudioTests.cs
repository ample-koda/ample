using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Plugins;

namespace Ample.Serendipity.Tests;

/// <summary>The built-in cat (miauw) in the Studio: its description agrees with the block, its lines are its own names, and its avatar draws.</summary>
public sealed class MiauwStudioTests
{
    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        return SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    }

    [Fact]
    public void The_description_has_the_parameters_and_defaults_of_the_block()
    {
        InstalledPlugin cat = MiauwPlugin.Description;
        Assert.True(cat.BuiltIn);
        TemplateSpec block = Spec.Templates[MiauwPlugin.BlockType];
        Assert.Equal(15, cat.Params.Count);
        foreach (PluginParam p in cat.Params)
        {
            Assert.True(block.Parameters.TryGetValue(p.Id, out string? fallback), $"the block has no parameter {p.Id}");
            Assert.True(p.TryRead(fallback!, out double read), $"{p.Id}: the default '{fallback}' of the block is not a value of the cat");
            Assert.Equal(p.Default, read, 9);
        }

        // every parameter of the block but enabled and math is shown by the cat's controls: math is a reading of the maths that only steers the bend step (#2792), not a sound control
        Assert.Equal([.. block.Parameters.Keys.Where(k => k is not ("enabled" or "math")).Order(StringComparer.Ordinal)], [.. cat.Params.Select(p => p.Id).Order(StringComparer.Ordinal)]);
        Assert.Equal(13, cat.Presets.Count);
        Assert.All(cat.Presets.Values.SelectMany(v => v.Keys), id => Assert.Contains(cat.Params, p => p.Id == id));
        Assert.Equal(["Cat", "Movement", "Sound"], cat.Pages.Select(p => p.Title));
    }

    [Fact]
    public void The_cat_writes_its_own_line_names_and_reads_names()
    {
        InstalledPlugin cat = MiauwPlugin.Description;
        Assert.Equal("gain", cat.LineOf("gain"));   // a plugin's gain is the line param-gain; the cat's gain is gain
        Assert.Equal("vibratoDelay", cat.LineOf("vibratoDelay"));
        Dictionary<string, string> lines = new() { ["voice"] = "\"Milo\"", ["gain"] = "0.5", ["poly"] = "off" };
        Dictionary<string, double> values = PluginValues.Resolve(cat, name => lines.TryGetValue(name, out string? v) ? v.Trim('"') : string.Empty);
        Assert.Equal(1, values["voice"]);
        Assert.Equal(0.5, values["gain"]);
        Assert.Equal(0, values["poly"]);
        Assert.Equal(0.9, values["decay"]);
    }

    [Fact]
    public void The_avatar_is_accepted_and_drawn()
    {
        Exception? failed = null;
        WpfThread.Run(() =>
        {
            try
            {
                PluginAvatar avatar = MiauwPlugin.Avatar;
                Assert.True(avatar.Layers > 5);
                System.Windows.Media.DrawingVisual visual = new();
                using (System.Windows.Media.DrawingContext dc = visual.RenderOpen())
                {
                    avatar.Draw(dc, new System.Windows.Rect(0, 0, 400, 440), new LlamaState(72, 0.3, 0.9, 0.9), 1.0);
                }

                System.Windows.Media.Imaging.RenderTargetBitmap bitmap = new(400, 440, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                bitmap.Render(visual);
                byte[] pixels = new byte[400 * 440 * 4];
                bitmap.CopyPixels(pixels, 400 * 4, 0);
                Assert.Contains(pixels, b => b != 0);   // something was drawn
            }
            catch (Exception exception)
            {
                failed = exception;
            }
        });
        Assert.Null(failed);
    }
}
