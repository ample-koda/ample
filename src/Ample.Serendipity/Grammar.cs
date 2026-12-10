namespace Ample.Serendipity;

/// <summary>Small wording helpers for the messages of the studio.</summary>
internal static class Grammar
{
    /// <summary>The indefinite article for a word that is a block type or section kind: <c>an algorithm</c>, <c>a loop</c> (by the first letter).</summary>
    /// <param name="word">The word.</param>
    /// <returns>a or an.</returns>
    internal static string Article(string word) => word.Length > 0 && "aeiou".Contains(char.ToLowerInvariant(word[0]), StringComparison.Ordinal) ? "an" : "a";

    /// <summary>The word with its indefinite article: <c>an eq</c>.</summary>
    /// <param name="word">The word.</param>
    /// <returns>The phrase.</returns>
    internal static string A(string word) => Article(word) + " " + word;
}
