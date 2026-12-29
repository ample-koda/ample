using System.Text;
using Ample.Audio.IO;

namespace Ample.Plugins.Package;

/// <summary>
/// What an import does to the disk where the order counts (<see cref="TxImportJournal"/>): every step goes through here, so a test can let one fail, or cut the power after it.
/// A flush that fails is an <see cref="IOException"/>, never a step that is taken for done.
/// </summary>
internal static class TxDisk
{
    /// <summary>Gets what a test does before a step (its name and its path); an exception stands for a disk that refuses it.</summary>
    internal static AsyncLocal<Action<string, string>?> Before { get; } = new();

    /// <summary>Gets what a test does after a step.</summary>
    internal static AsyncLocal<Action<string, string>?> After { get; } = new();

    /// <summary>Puts the content of a file on the disk.</summary>
    /// <param name="file">The file.</param>
    public static void FlushFile(string file) => Do("flush file", file, () => AtomicFile.FlushToDisk(file));

    /// <summary>Puts the names in a folder on the disk.</summary>
    /// <param name="folder">The folder.</param>
    public static void FlushFolder(string folder) => Do("flush folder", folder, () => FolderFlush.Need(folder));

    /// <summary>Replaces a small file of the private folder; its content is on the disk after this, its name after a flush of the folder.</summary>
    /// <param name="root">The project folder.</param>
    /// <param name="file">The file.</param>
    /// <param name="text">The text.</param>
    public static void Write(string root, string file, string text) => Do("write", file, () => PrivateFile.ReplaceText(root, file, text));

    /// <summary>Adds a line to a file of the private folder, on the disk.</summary>
    /// <param name="root">The project folder.</param>
    /// <param name="file">The file.</param>
    /// <param name="line">The line.</param>
    public static void Append(string root, string file, string line)
    {
        PrivateFile.Refuse(root, file);
        Do("append", file, () =>
        {
            using FileStream stream = new(file, FileMode.Append, FileAccess.Write, FileShare.Read);
            stream.Write(Encoding.ASCII.GetBytes(line + "\n"));
            stream.Flush(flushToDisk: true);
        });
    }

    /// <summary>Moves a file, never over another one.</summary>
    /// <param name="from">The file.</param>
    /// <param name="to">Its new place.</param>
    public static void Move(string from, string to) => Do("move", to, () => File.Move(from, to, overwrite: false));

    /// <summary>Removes a file.</summary>
    /// <param name="file">The file; it does not have to be there.</param>
    public static void Delete(string file) => Do("delete", file, () => File.Delete(file));

    private static void Do(string step, string path, Action work)
    {
        Before.Value?.Invoke(step, path);
        work();
        After.Value?.Invoke(step, path);
    }
}
