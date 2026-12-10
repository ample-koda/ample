using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Z125: the mixer keeps its strips when a check finds the song unchanged in what the mixer shows (it took 44 ms to make them again at every check of a big song).</summary>
public sealed class MixerShowKeyTests
{
    private static readonly SpecData Spec = LoadSpec();

    private const string Song = "composition \"mix\" { ample 1  tempo 100  master-seed 1 }\n\n"
        + "drums beat at 1 for 4 {\n  pattern kick:x...x...x...x...\n}\n\n"
        + "drums bass at 1 for 4 {\n  pattern hat:x.x.x.x.x.x.x.x.\n}\n\n"
        + "mixer mix {\n  inputs 2\n  gains \"0 -3\"\n  from beat.audio -> audio1\n  from bass.audio -> audio2\n}\n\n"
        + "master out {\n  from mix.audio -> audio\n}\n";

    private static string KeyOf(string text) => MixerShowKey.Of(Parser.Parse(text, Spec));

    [Fact]
    public void The_same_song_gives_the_same_key_and_no_song_gives_none()
    {
        Assert.Equal(KeyOf(Song), KeyOf(Song));
        Assert.NotEqual(string.Empty, KeyOf(Song));
        Assert.Equal(string.Empty, MixerShowKey.Of(null));
    }

    [Fact]
    public void A_change_of_what_the_mixer_shows_changes_the_key()
    {
        string key = KeyOf(Song);
        Assert.NotEqual(key, KeyOf(Song.Replace("gains \"0 -3\"", "gains \"0 -6\"", StringComparison.Ordinal)));   // a fader
        Assert.NotEqual(key, KeyOf(Song.Replace("from bass.audio -> audio2", "from beat.audio -> audio2", StringComparison.Ordinal)));   // the wiring
        Assert.NotEqual(key, KeyOf(Song.Replace("drums bass at 1 for 4 {\n", "drums bass at 1 for 4 {\n  tint red\n", StringComparison.Ordinal)));   // a tint
    }

    [Fact]
    public void A_change_the_mixer_does_not_show_leaves_the_key_alone()
    {
        string key = KeyOf(Song);
        Assert.Equal(key, KeyOf(Song.Replace("pattern kick:x...x...x...x...", "pattern kick:x.x.x...x...x...", StringComparison.Ordinal)));   // the notes of a drum block
        Assert.Equal(key, KeyOf(Song.Replace("tempo 100", "tempo 120", StringComparison.Ordinal)));
    }

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }
}
