using Ample.Audio.IO;

namespace Ample.Core.Tests;

/// <summary>The one rule for names that steer git, an assistant or an editor (security findings 72, 220 and 204), in every spelling that opens them.</summary>
public sealed class SteeringFilesTests
{
    [Theory]
    [InlineData(".git/config")]
    [InlineData("sub/.git/hooks/pre-commit")]
    [InlineData(".GIT/config")]
    [InlineData("a/../.git/config")]
    [InlineData("sub\\.git\\config")]
    [InlineData(".git./config")]
    [InlineData(".git /config")]
    [InlineData(".git::$INDEX_ALLOCATION/config")]
    [InlineData("GIT~1/config")]
    [InlineData(".g\u200cit/config")]
    [InlineData(".git")]
    public void The_folder_of_git_is_known_in_every_spelling(string path)
    {
        Assert.True(SteeringFiles.IsGit(path));
        Assert.True(SteeringFiles.Steers(path));
    }

    [Theory]
    [InlineData(".claude/settings.json")]
    [InlineData("sub/.mcp.json")]
    [InlineData("claude.md")]
    [InlineData("CLAUDE.md.")]
    [InlineData("AGENTS.md")]
    [InlineData(".vscode/tasks.json")]
    [InlineData(".cursor/mcp.json")]
    [InlineData(".github/copilot-instructions.md")]
    [InlineData(".gitmodules")]
    public void What_steers_an_assistant_or_an_editor_is_known(string path) => Assert.True(SteeringFiles.Steers(path));

    [Theory]
    [InlineData("song.amplet")]
    [InlineData("samples/git/kick.wav")]
    [InlineData("samples/digit~1.wav")]
    [InlineData("samples/claude.wav")]
    [InlineData("docs/agents.txt")]
    [InlineData(".gitignore")]
    [InlineData("git~x/a.wav")]
    [InlineData("vscode/a.wav")]
    public void The_files_of_a_song_are_not(string path)
    {
        Assert.False(SteeringFiles.IsGit(path));
        Assert.False(SteeringFiles.Steers(path));
    }
}
