using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Ample.Setup
{
    /// <summary>
    /// The files that the elevated copy of the wizard may put into Program Files (security finding 179). They lie in the AMPLE folder of the person, where every
    /// program of that person can replace them, so a file counts only when it has the length and the SHA-256 that build-msi.ps1 wrote into this program. What is written are the
    /// bytes that were checked, never a second read of the file.
    /// </summary>
    internal sealed class SetupFiles
    {
        /// <summary>The name of the list inside this program (Ample.Setup.csproj, the property ElevatedFiles).</summary>
        internal const string ResourceName = "Ample.Setup.elevated-files.txt";

        private const int MaxLength = 512 * 1024 * 1024;
        private readonly SortedDictionary<string, Entry> entries;

        private SetupFiles(SortedDictionary<string, Entry> entries) { this.entries = entries; }

        /// <summary>What the list says of a file.</summary>
        private struct Entry
        {
            internal string Hash;
            internal int Length;
        }

        /// <summary>The list inside this program, or null when it was built without one (a build outside build-msi.ps1).</summary>
        internal static SetupFiles Embedded()
        {
            using (Stream stream = typeof(SetupFiles).Assembly.GetManifestResourceStream(ResourceName))
            {
                if (stream == null) return null;
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8)) return Parse(reader.ReadToEnd());
            }
        }

        /// <summary>Reads a list: one file a line, its SHA-256, its length and its path in the AMPLE folder with forward slashes, with two spaces between them.</summary>
        internal static SetupFiles Parse(string text)
        {
            SortedDictionary<string, Entry> found = new SortedDictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Length == 0) continue;
                string[] parts = line.Split(new[] { "  " }, 3, StringSplitOptions.None);
                int length;
                if (parts.Length != 3 || parts[0].Length != 64 || !IsHash(parts[0]) || !IsPlainPath(parts[2]) || found.ContainsKey(parts[2])
                    || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out length) || length > MaxLength)
                    throw new InvalidDataException("The list of the files of the wizard has a line that is not valid.");
                found.Add(parts[2], new Entry { Hash = parts[0], Length = length });
            }

            return new SetupFiles(found);
        }

        /// <summary>The files of a folder of the list, such as <c>vlc-plugin/ample</c>.</summary>
        internal List<string> In(string folder)
        {
            List<string> files = new List<string>();
            foreach (string path in entries.Keys)
            {
                if (path.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase)) files.Add(path);
            }

            return files;
        }

        /// <summary>True when the list names this file.</summary>
        internal bool Has(string path) { return entries.ContainsKey(path); }

        /// <summary>
        /// The bytes of a file of the list, read once and checked. A link in the AMPLE folder is refused, nobody can write the file while it is read, and no
        /// more is read than the list says. A link that is put there between the look and the opening gains nothing: the bytes must still be the right ones.
        /// </summary>
        /// <exception cref="InvalidDataException">The file is not in the list, or it is not the file the list was made of.</exception>
        internal byte[] Read(string root, string path)
        {
            Entry expected;
            if (!entries.TryGetValue(path, out expected)) throw new InvalidDataException(path + " is not a file of this AMPLE version. Nothing was copied.");
            string full = root;
            foreach (string part in path.Split('/'))
            {
                full = Path.Combine(full, part);   // security-ok: a path of the list inside this program (IsPlainPath), and the content is checked below
                if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException(path + " is a link, or lies in one. Install AMPLE again and try once more.");
            }

            using (FileStream stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.Length != expected.Length) throw Changed(path, "length");
                byte[] data = new byte[expected.Length];
                int count = 0, read;
                while (count < data.Length && (read = stream.Read(data, count, data.Length - count)) > 0) count += read;
                if (count < data.Length || stream.ReadByte() >= 0) throw Changed(path, "length");
                using (SHA256 sha = SHA256.Create())
                {
                    string actual = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", string.Empty);
                    if (!string.Equals(actual, expected.Hash, StringComparison.OrdinalIgnoreCase)) throw Changed(path, "checksum");
                }

                return data;
            }
        }

        private static InvalidDataException Changed(string path, string what)
        {
            return new InvalidDataException(path + " is not the file that AMPLE installed (its " + what + " differs). Install AMPLE again and try once more.");
        }

        /// <summary>Writes a file of the list as a new file: the bytes that were checked.</summary>
        internal void Copy(string root, string path, string target)
        {
            byte[] data = Read(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            using (FileStream stream = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None)) stream.Write(data, 0, data.Length);
        }

        private static bool IsHash(string text)
        {
            foreach (char c in text)
            {
                if (!Uri.IsHexDigit(c)) return false;
            }

            return true;
        }

        // a path inside the AMPLE folder: no drive, no start with a slash, no empty, "." or ".." part, no backslash, colon or control character
        private static bool IsPlainPath(string path)
        {
            foreach (char c in path)
            {
                if (c < ' ' || c == '\\' || c == ':') return false;
            }

            foreach (string part in path.Split('/'))
            {
                if (part.Length == 0 || part.Trim(' ', '.').Length == 0) return false;
            }

            return true;
        }
    }
}
