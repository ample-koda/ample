using Ample.Audio.Engine;
using Ample.Docs;
using Ample.Language;

namespace Ample.Testing;

/// <summary>The two songs of the Paste special tests. The model tests (Server) and the window tests (Serendipity) read these same texts.</summary>
internal static class PasteSpecialSongs
{
    internal const string Song = "composition \"a\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip riff at 1 for 4 {\n  notes \"1:0:1:60:100\"\n}\n\n"
        + "synth lead {\n  release 200 ms\n  from riff.notes -> notes\n}\n\nreverb space {\n  mix 25 %\n  from lead.audio -> audio\n}\n\n"
        + "mixer mix {\n  gains \"-6 0 0 0\"\n  from space.audio -> audio1\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";

    internal const string Other = "composition \"b\" { ample 4  tempo 120  master-seed 1 }\n\nsynth pad {\n  release 90 ms\n  attack 5 ms\n}\n\n"
        + "mixer mix {\n  gains \"0 0 0 0\"\n  from pad.audio -> audio1\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";

    internal static readonly SpecData Spec = SpecRoot.At(RepoRoot.Folder).LoadSpecData();
    internal static readonly SongEditContext Context = new(Spec, Parse, () => new ParseOptions());

    internal static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    internal static BlockPasteWork Work() => new(Other, Context, new(Parse(Song), ["lead"]), BlockPasteSort.OtherSong, null);
}
