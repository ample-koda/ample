using System.IO;
using System.Windows;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>A VST3 plugin that is added to a song gets the host it was picked with, whatever the version of the song.</summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class NewPluginHostTests
{
    [Theory]
    [InlineData(3, true)]
    [InlineData(3, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task A_VST3_plugin_is_added_with_the_host_it_was_picked_with(int version, bool oldHost)
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-host-" + Guid.NewGuid().ToString("N")[..8]);
        InstalledPlugin plugin = new("vst3.maker.tone", "Tone", "1.0", string.Empty, "folder", "glue", [],
            new Dictionary<string, IReadOnlyDictionary<string, double>>(), null)
        {
            Kind = "effect",
            OldHost = oldHost,
            Foreign = new ForeignPlugin("vst3", "file", "hash", 0, "uid", "1.0", "maker", 64, true, true, []),
        };
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
            WpfThread.Run(() =>
            {
                string song = "composition \"n\" { ample " + version.ToString(System.Globalization.CultureInfo.InvariantCulture) + "  tempo 120  master-seed 1 }\n\n"
                    + "master out {\n}\n";
                SongDocument doc = new(session, Path.Combine(project, "new.amplet"), song);
                Window window = new() { Width = 900, Height = 600, Content = doc, ShowActivated = false };
                window.Show();
                try
                {
                    WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
                    doc.AddPlugin(plugin);
                    WpfThread.PumpUntilChecked(doc);
                    BlockNode made = doc.Parsed!.Blocks.Single(b => b.Type == PluginSchema.EffectType);
                    Assert.Equal(oldHost, Vst3Host.IsLegacy(made, AmpleVersions.Of(doc.Parsed.Project)));
                }
                finally
                {
                    window.Close();
                }
            });
        }
        finally
        {
            try { Directory.Delete(project, true); } catch (IOException) { }
        }
    }
}
