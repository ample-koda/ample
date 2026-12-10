using System.IO;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The Studio builds AI blocks with the plugins of this machine, and a program the project names needs the person's yes first.</summary>
public sealed class StudioPluginTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-studio-plugin-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(folder, true); }
        catch (IOException) { }
    }

    [Fact]
    public async Task An_ace_block_has_a_renderer_and_asks_for_approval_of_the_projects_programs()
    {
        string root = Path.Combine(folder, "song");
        using StudioSession session = await StudioSession.OpenAsync(root, StudioSession.FindAmpleRoot(), CancellationToken.None);
        File.WriteAllText(Path.Combine(root, ".ample", "plugin-settings.json"), "{\"acestep\":{\"aceBinFolder\":\"C:\\nowhere\"}}");
        string song = "composition \"a\" { ample 1  tempo 96  master-seed 1 }\n\nsettings { acestep.backend cli }\n\n"
            + "ace-music song at 1 for 4 {\n  music_direction calm piano\n  seed 1\n}\n\nmaster output {\n  from song.audio -> audio\n}\n";
        string path = Path.Combine(root, "ace.amplet");
        File.WriteAllText(path, song);

        BuildOptions options = await session.WithPluginsAsync(Parser.Parse(song, session.Spec), new BuildOptions("bake"), CancellationToken.None);
        Assert.Contains(options.ExtraRenderers!, r => r.BlockType == "ace-music");

        // nothing is started for an unapproved program: the block fails with the reason, it is not skipped for want of a renderer
        BuildOutcome outcome = await session.BuildAsync(path, song);
        Assert.Contains("failed blocks song", outcome.Message, StringComparison.Ordinal);
        Assert.Single(session.PendingPluginApprovals());
    }
}
