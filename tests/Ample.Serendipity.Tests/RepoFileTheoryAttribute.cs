namespace Ample.Serendipity.Tests;

/// <summary>A theory that needs a file of the sources that is not in every copy of them: Skipped with the reason where it is missing (#2523).</summary>
/// <param name="relativePath">The path of the file, from the root of the sources, with forward slashes.</param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class RepoFileTheoryAttribute(string relativePath) : TheoryAttribute
{
    /// <inheritdoc/>
    public override string? Skip { get => base.Skip ?? new RepoFileFactAttribute(relativePath).Skip; set => base.Skip = value; }
}
