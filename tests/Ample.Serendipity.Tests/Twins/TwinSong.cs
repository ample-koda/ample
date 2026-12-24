using System.Text.Json.Nodes;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The songs of the vectors: a text in the arguments of a case, parsed as the Studio parses it.</summary>
internal static class TwinSong
{
    /// <summary>The block types of this repository.</summary>
    public static SpecData Spec { get; } = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    /// <summary>The song of a case.</summary>
    /// <param name="a">The arguments.</param>
    /// <param name="name">The argument that holds the text.</param>
    /// <returns>The document.</returns>
    public static AmpleDocument Song(this JsonNode? a, string name = "text") => Parse(a.Word(name));

    /// <summary>A song text parsed.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The document.</returns>
    public static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });
}
