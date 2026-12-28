namespace Ample.Audio.Engine;

// This file is in the IO folder on purpose: it writes files of the project, and only the infrastructure folders do that (BlackBoxTests).
/// <summary>
/// The two small files of the plugin rules: the project list (<c>.ample/plugin-rules.json</c>) and the result of the reproducibility check per block
/// (<c>.ample/plugin-repro/&lt;hash&gt;.json</c>).
/// </summary>
public static class PluginRuleFiles
{
    private const int MaxBytes = 256 * 1024;

    private static string ListFile(string projectRoot) => Path.Combine(projectRoot, ".ample", "plugin-rules.json");

    private static string CheckFile(string projectRoot, string block) =>
        Path.Combine(projectRoot, ".ample", "plugin-repro", HashOf(block) + ".json");

    private static string HashOf(string block) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(block)))[..32].ToLowerInvariant();

    /// <summary>Reads the project list as text.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The text, or null when there is none or it cannot be read.</returns>
    public static string? ReadList(string projectRoot) => Read(projectRoot, ListFile(projectRoot));

    /// <summary>Writes the project list.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="text">The JSON text.</param>
    /// <returns>False when the project cannot be written.</returns>
    public static bool WriteList(string projectRoot, string text) => Write(projectRoot, ListFile(projectRoot), text);

    /// <summary>Reads the check result of a block as text.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="block">The block name.</param>
    /// <returns>The text, or null.</returns>
    public static string? ReadCheck(string projectRoot, string block) => Read(projectRoot, CheckFile(projectRoot, block));

    /// <summary>Writes the check result of a block.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="block">The block name.</param>
    /// <param name="text">The JSON text.</param>
    /// <returns>False when the project cannot be written.</returns>
    public static bool WriteCheck(string projectRoot, string block, string text) => Write(projectRoot, CheckFile(projectRoot, block), text);

    private static string? Read(string projectRoot, string file)
    {
        try
        {
            return projectRoot.Length == 0 || !File.Exists(file) || new FileInfo(file).Length > MaxBytes ? null : File.ReadAllText(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool Write(string projectRoot, string file, string text)
    {
        if (projectRoot.Length == 0) return false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            Ample.Audio.IO.AtomicFile.ReplaceText(file, text);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
