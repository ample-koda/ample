using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>Finding 79 and the audit of the assistant backends: a program is named by the machine, never by the folder the Studio happens to start in.</summary>
[Collection("Working directory")]
public sealed class CodexLocatorTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-codexlocator-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string before = Environment.CurrentDirectory;

    public CodexLocatorTests() => Directory.CreateDirectory(root);

    public void Dispose()
    {
        Environment.CurrentDirectory = before;
        Directory.Delete(root, recursive: true);
    }

    private string Make(string folder, string file)
    {
        string dir = Path.Combine(root, folder);
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, file);
        File.WriteAllText(path, string.Empty);
        return path;
    }

    [WindowsFact("the search follows the Windows rules (codex.exe, .cmd, the drive and the current folder)")]
    public void A_relative_entry_of_the_search_path_is_not_read_against_the_current_folder()
    {
        Make("project", "codex.exe");
        Environment.CurrentDirectory = Path.Combine(root, "project");   // the folder the Studio was started from, holding a program of that name
        Assert.Null(CodexLocator.Search(null, "." + Path.PathSeparator + "..\\project" + Path.PathSeparator + "project"));
    }

    [WindowsFact("the search follows the Windows rules (codex.exe, .cmd, the drive and the current folder)")]
    public void A_full_entry_of_the_search_path_is_found()
    {
        string exe = Make("tools", "codex.exe");
        (string File, string[] Prefix)? found = CodexLocator.Search(null, "." + Path.PathSeparator + Path.GetDirectoryName(exe));
        Assert.Equal(exe, found!.Value.File);
        Assert.Empty(found.Value.Prefix);
    }

    [Theory]
    [InlineData("tool.cmd")]
    [InlineData("tool.bat")]
    [InlineData("tool.ps1")]
    [InlineData("tool.txt")]
    public void A_configured_file_that_a_shell_would_run_is_refused(string name)
    {
        string path = Make("configured", name);
        Assert.Null(CodexLocator.Search(path, string.Empty));
    }

    [WindowsFact("the search follows the Windows rules (codex.exe, .cmd, the drive and the current folder)")]
    public void A_configured_relative_path_is_refused_and_a_configured_full_exe_is_taken()
    {
        string exe = Make("configured", "codex.exe");
        Environment.CurrentDirectory = Path.Combine(root, "configured");
        Assert.Null(CodexLocator.Search("codex.exe", string.Empty));
        Assert.Equal(exe, CodexLocator.Search(exe, string.Empty)!.Value.File);
    }

    [WindowsFact("the search follows the Windows rules (codex.exe, .cmd, the drive and the current folder)")]
    public void An_entry_that_cannot_run_for_lack_of_node_does_not_end_the_search()
    {
        Make("npm-without-node", "codex.cmd");
        Make("npm-without-node/node_modules/@openai/codex/bin", "codex.js");
        string exe = Make("later", "codex.exe");
        string path = Path.Combine(root, "npm-without-node") + Path.PathSeparator + Path.GetDirectoryName(exe);
        Assert.Equal(exe, CodexLocator.Search(null, path)!.Value.File);   // the first entry has no node with a full path; the second has a program
    }

    [WindowsFact("the search follows the Windows rules (codex.exe, .cmd, the drive and the current folder)")]
    public void A_script_runs_with_a_node_that_has_a_full_path_and_never_with_the_bare_name()
    {
        string script = Make("npm", "codex.js");
        Assert.Null(CodexLocator.Search(script, string.Empty));   // no node next to the script or on the path: no program (the system would look in the current folder)
        string node = Make("elsewhere", "node.exe");
        (string File, string[] Prefix)? found = CodexLocator.Search(script, Path.GetDirectoryName(node));
        Assert.Equal(node, found!.Value.File);
        Assert.Equal([script], found.Value.Prefix);
    }
}
