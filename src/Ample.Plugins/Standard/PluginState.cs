using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Plugins.Standard;

/// <summary>
/// The state blob of a plugin (what its own window made). A block names it with <c>state "sha256:&lt;64 hex&gt;"</c>; the bytes are in the song as a
/// <c>blob</c> block (<see cref="PluginBlobs"/>) or in the project as <c>bin/&lt;64 hex&gt;.amplebin</c> (<see cref="AmpleBin"/>). The bytes are hashed on read and must be
/// what the id says.
/// </summary>
public static class PluginState
{
    /// <summary>The largest state that is read or written.</summary>
    public const int MaxBytes = AmpleBin.MaxBytes;

    /// <summary>Decodes the state a plugin sent as base64: a plugin can send anything, so bad text or a size over the cap is a failure of the plugin, never an exception of another kind.</summary>
    /// <param name="text">The text of the answer, or null or empty for no state.</param>
    /// <returns>The bytes, or null when there is no state.</returns>
    /// <exception cref="AmpleException">AMP5270: the text is not base64, or the state is bigger than <see cref="MaxBytes"/>.</exception>
    internal static byte[]? DecodeFromPlugin(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        if (text.Length > ((MaxBytes + 2) / 3 * 4) + 4) throw new AmpleException("AMP5270", "The plugin failed: it sent a state that is too big.");
        byte[] buffer = new byte[(text.Length / 4 * 3) + 3];
        if (!Convert.TryFromBase64String(text, buffer, out int written)) throw new AmpleException("AMP5270", "The plugin failed: it sent a state that is not base64.");
        if (written > MaxBytes) throw new AmpleException("AMP5270", "The plugin failed: it sent a state that is too big.");
        return buffer.AsSpan(0, written).ToArray();
    }

    /// <summary>The hex of a state id, or null when the text is not one.</summary>
    /// <param name="text">What the line says.</param>
    /// <returns>The 64 hex characters.</returns>
    public static string? HexOf(string text) => PluginBlobs.HexOf(text);

    /// <summary>The id a state is written as.</summary>
    /// <param name="state">The bytes.</param>
    /// <returns>sha256: and the hash.</returns>
    public static string IdOf(byte[] state) => PluginBlobs.IdOf(state);

    /// <summary>Reads the state a block names: from the song, else from the project's <c>bin</c> folder.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="block">The plugin block.</param>
    /// <returns>The bytes, or null when the block names no state.</returns>
    /// <exception cref="AmpleException">AMP5351: the id is not an id, the bytes are in neither place, too big, or not what the id says.</exception>
    public static byte[]? Read(string projectRoot, BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        string line = StandardHost.Value(block, "state");
        if (line.Length == 0) return null;
        string hex = HexOf(line) ?? throw new AmpleException("AMP5351", $"'{line}' is not a state id (sha256: and 64 hex characters).");
        byte[]? bytes = block.Blob is { } characters ? PluginBlobs.Decode(characters) ?? throw new AmpleException("AMP5351", $"The blob {hex[..12]}... is not base64url.") : FromFile(projectRoot, hex);
        if (bytes is null) throw new AmpleException("AMP5351", $"The state {hex[..12]}... is not in the song (a blob block) or in the project ({AmpleBin.PathOf(hex)}).");
        if (bytes.Length > MaxBytes) throw new AmpleException("AMP5351", "The state is too big.");
        if (HexOf(IdOf(bytes)) != hex) throw new AmpleException("AMP5351", $"The state {hex[..12]}... is not what its id says.");
        return bytes;
    }

    /// <summary>Reads the file of a state from the project.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="hex">The 64 hex characters of the id.</param>
    /// <returns>The bytes, or null when the project has no such file.</returns>
    /// <exception cref="AmpleException">AMP5351: the file is not a whole plugin-state file.</exception>
    public static byte[]? FromFile(string projectRoot, string hex)
    {
        string path = ProjectPath.Resolve(new PhysicalFileSystem(), projectRoot, AmpleBin.PathOf(hex));
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > MaxBytes + AmpleBin.MaxHeader) throw new AmpleException("AMP5351", "The state file is too big.");
        if (!AmpleBin.TryRead(File.ReadAllBytes(path), out AmpleBinFile? read, out string? problem) || read is null)
        {
            throw new AmpleException("AMP5351", $"{AmpleBin.PathOf(hex)}: {problem}");
        }

        return read.Kind == AmpleBin.PluginState ? read.Bytes : throw new AmpleException("AMP5351", $"{AmpleBin.PathOf(hex)} is a {read.Kind} file, not a plugin state.");
    }

    /// <summary>Writes a state as a file of the project and says its id.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="state">The bytes.</param>
    /// <param name="plugin">The plugin the state belongs to (a header line of the file), or empty.</param>
    /// <returns>The id for the <c>state</c> line.</returns>
    public static string WriteFile(string projectRoot, byte[] state, string plugin)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Length > MaxBytes) throw new AmpleException("AMP5351", "The state is too big (16 MiB at most).");
        string id = IdOf(state);
        string path = ProjectPath.Resolve(new PhysicalFileSystem(), projectRoot, AmpleBin.PathOf(id[7..]));
        if (File.Exists(path)) return id;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Dictionary<string, string> fields = plugin.Length > 0 ? new() { ["plugin"] = plugin } : [];
        AtomicFile.WriteNew(path, AmpleBin.Write(AmpleBin.PluginState, state, fields), overwrite: false);
        return id;
    }
}
