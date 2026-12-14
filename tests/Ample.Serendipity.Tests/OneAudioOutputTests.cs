using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>Z2: only the shared output and the headphone cue open a sound device; every player of the Studio goes through them.</summary>
public sealed class OneAudioOutputTests
{
    [Fact]
    public void No_window_opens_a_device_of_its_own()
    {
        string source = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity");
        string[] own = [.. Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains("new AudioPlayer", StringComparison.Ordinal) || File.ReadAllText(f).Contains("new WasapiOut", StringComparison.Ordinal))
            .Select(Path.GetFileName).Order(StringComparer.Ordinal)!];
        // AudioPlayer.cs holds the older player, which nothing makes any more
        Assert.Equal(["AudioPlayer.cs", "CueOutput.cs", "StudioAudioOutput.cs"], own);
    }
}
