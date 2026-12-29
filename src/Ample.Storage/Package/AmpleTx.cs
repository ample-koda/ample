using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Storage.Takes;

namespace Ample.Storage.Package;

/// <summary>
/// The <c>.ampletx</c> file: one text file that holds a portable snapshot of a project. The head says what it is (<c>#AMPLETX 1</c>, <c>#kind full|derived</c>) and carries the manifest as one JSON line; then every file follows as an
/// entry, text files line by line (each line starts with <c>|</c>) and binary files as Base64 lines. The format never changes the bytes of a file: every entry names its SHA-256 and size, and reading it back checks both.
/// </summary>
public static class AmpleTx
{
    /// <summary>The format version this code writes and reads.</summary>
    public const int FormatVersion = 1;

    /// <summary>The roles an entry can have.</summary>
    public static class Roles
    {
        /// <summary>The song text (<c>.amplet</c>).</summary>
        public const string Song = "song";

        /// <summary>A file the song reads (a sample, a sequence, lyrics, a MIDI file, a SoundFont, a module).</summary>
        public const string Source = "source";

        /// <summary>A rendered audio file that stands in for a part of the graph (Derived export).</summary>
        public const string Derived = "derived";

        /// <summary>The final master of the saved state, for instant playback and comparison.</summary>
        public const string Master = "master-preview";

        /// <summary>Project settings that influence the sound (plugin defaults).</summary>
        public const string Settings = "settings";

        /// <summary>What a plugin of the computer that made the package gave for a block. An AMPLE that does not know this role writes it as a file that nothing uses.</summary>
        public const string PluginSound = "plugin-sound";
    }

    /// <summary>The bytes of 57 binary bytes become one line of 76 Base64 characters.</summary>
    internal const int LineBytes = 57;
}

/// <summary>What the writer is asked to put in the package.</summary>
/// <param name="Path">The path in the package (project-relative with <c>/</c>; packs as <c>pack/...</c>).</param>
/// <param name="Role">One of <see cref="AmpleTx.Roles"/>.</param>
/// <param name="MediaType">The media type, for example <c>audio/wav</c> or <c>text/plain</c>.</param>
/// <param name="OriginalName">The file name where it came from.</param>
/// <param name="OriginalPath">The path where it came from (relative to the project, or a pack reference).</param>
/// <param name="Text">The text, when the content is held in memory as text.</param>
/// <param name="Bytes">The bytes, when held in memory.</param>
/// <param name="File">A file on disk to read, when the content is big.</param>
/// <param name="Info">Extra facts for this entry (how it was made, what it replaced), shown when the package is inspected.</param>
/// <param name="ExpectedSha256">The SHA-256 the content had when the export looked at it, or null when nobody did: a file that has another one by now stops the writer.</param>
public sealed record TxSource(
    string Path, string Role, string MediaType, string OriginalName, string OriginalPath, string? Text = null, byte[]? Bytes = null, string? File = null, JsonObject? Info = null,
    string? ExpectedSha256 = null);

/// <summary>An entry of a package as it is read back.</summary>
public sealed class TxEntry
{
    /// <summary>Gets the path in the package.</summary>
    public string Path { get; init; } = string.Empty;

    /// <summary>Gets the role.</summary>
    public string Role { get; init; } = string.Empty;

    /// <summary>Gets <c>text</c> or <c>base64</c>.</summary>
    public string Encoding { get; init; } = "text";

    /// <summary>Gets the SHA-256 of the original bytes, lower-case hex.</summary>
    public string Sha256 { get; init; } = string.Empty;

    /// <summary>Gets the size of the original bytes.</summary>
    public long Size { get; init; }

    /// <summary>Gets the media type.</summary>
    public string MediaType { get; init; } = string.Empty;

    /// <summary>Gets the original file name.</summary>
    public string OriginalName { get; init; } = string.Empty;

    /// <summary>Gets the original path.</summary>
    public string OriginalPath { get; init; } = string.Empty;

    /// <summary>Gets whether a text entry ended with a line break.</summary>
    public bool TrailingNewline { get; init; }

    /// <summary>Gets the number of bytes of the body in the package file.</summary>
    public long BodyBytes { get; init; }

    /// <summary>Gets extra facts about the entry.</summary>
    public JsonObject? Info { get; init; }

    /// <summary>Gets the offset of the body in the package file.</summary>
    public long BodyOffset { get; internal set; }
}

/// <summary>Writes a package.</summary>
public static class TxWriter
{
    private static readonly UTF8Encoding Utf8 = new(false);

    /// <summary>Writes the package file. The entries come in a fixed order (role, then path), so the same project gives the same file.</summary>
    /// <param name="outputPath">The package file; it must not be there yet.</param>
    /// <param name="kind"><c>full</c> or <c>derived</c>.</param>
    /// <param name="manifest">The manifest.</param>
    /// <param name="sources">The files.</param>
    /// <param name="cancellationToken">Stops the writing; nothing is left then.</param>
    /// <returns>The SHA-256 of the written package file.</returns>
    /// <exception cref="AmpleException">AMP5420 for files that cannot be in one package, AMP5435 when the package is there already, AMP5436 when a file changed.</exception>
    public static string Write(string outputPath, string kind, JsonObject manifest, IReadOnlyList<TxSource> sources, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(sources);
        if (sources.Count > TxPackage.MaxEntries)
        {
            throw new AmpleException("AMP5420", $"A package holds at most {TxPackage.MaxEntries} files, and this one would have {sources.Count}: no AMPLE could open it.");
        }

        List<(TxSource Source, TxEntry Entry, byte[]? Held)> prepared = [];
        foreach (TxSource s in sources.OrderBy(x => RoleOrder(x.Role)).ThenBy(x => x.Path, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            prepared.Add(Prepare(s));
        }

        // without case, as every reader compares them: a package is opened on computers that do not tell A.wav from a.wav
        if (prepared.GroupBy(p => p.Entry.Path, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
        {
            throw new AmpleException("AMP5420", $"A package cannot hold two files with the same path ({twice.Key}).");
        }

        JsonObject head = (JsonObject)manifest.DeepClone();
        head["packageFormat"] = AmpleTx.FormatVersion;
        head["kind"] = kind;
        head["entries"] = new JsonArray(prepared.Select(p => (JsonNode)EntryJson(p.Entry)).ToArray());
        string? temporary = null;   // a random name made exclusively next to the package (issue #2546): a link at a fixed "<file>.part" is never written through
        string result;
        try
        {
            using (SHA256 hash = SHA256.Create())
            {
                using (FileStream file = Ample.Audio.IO.AtomicFile.CreateTemp(outputPath, out temporary))
                using (CryptoStream crypto = new(file, hash, CryptoStreamMode.Write, leaveOpen: true))
                {
                    void Line(string text) { byte[] b = Utf8.GetBytes(text + "\n"); crypto.Write(b, 0, b.Length); }
                    Line($"#AMPLETX {AmpleTx.FormatVersion}");
                    Line("#kind " + kind);
                    Line("#manifest " + head.ToJsonString());
                    foreach ((TxSource source, TxEntry entry, byte[]? held) in prepared)
                    {
                        Line("#entry " + EntryJson(entry).ToJsonString());
                        if (entry.Encoding == "text")
                        {
                            string text = source.Text ?? Utf8.GetString(held!);
                            string[] lines = text.Split('\n');
                            int count = entry.TrailingNewline ? lines.Length - 1 : lines.Length;
                            for (int i = 0; i < count; i++)
                            {
                                Line("|" + lines[i]);
                            }
                        }
                        else
                        {
                            using Stream content = held is not null ? new MemoryStream(held) : new FileStream(source.File!, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
                            using IncrementalHash again = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                            byte[] buffer = new byte[AmpleTx.LineBytes * 1024];
                            int read;
                            while ((read = ReadFull(content, buffer)) > 0)
                            {
                                cancellationToken.ThrowIfCancellationRequested();
                                again.AppendData(buffer, 0, read);
                                StringBuilder chunk = new(read / 3 * 4 + read / AmpleTx.LineBytes * 2 + 8);
                                for (int at = 0; at < read; at += AmpleTx.LineBytes)
                                {
                                    chunk.Append(Convert.ToBase64String(buffer, at, Math.Min(AmpleTx.LineBytes, read - at))).Append('\n');
                                }

                                byte[] bytes = Utf8.GetBytes(chunk.ToString());
                                crypto.Write(bytes, 0, bytes.Length);
                            }

                            // the head above has the hash of the first reading; a file that changed since then would make a package no reader takes
                            if (Convert.ToHexStringLower(again.GetHashAndReset()) != entry.Sha256) throw Changed(source);
                        }

                        Line("#end");
                    }

                    Line("#endpackage");
                    crypto.FlushFinalBlock();
                    file.Flush(true);
                }

                result = Convert.ToHexStringLower(hash.Hash!);
            }
        }
        catch
        {
            if (temporary is not null) Ample.Audio.IO.AtomicFile.TryDelete(temporary);
            throw;
        }

        try
        {
            Ample.Audio.IO.AtomicFile.MoveOrDelete(temporary!, outputPath, overwrite: false);
        }
        catch (IOException) when (File.Exists(outputPath))
        {
            throw new AmpleException("AMP5435", $"There is already a file called {Path.GetFileName(outputPath)}. Choose another name: an existing package is never overwritten.");
        }

        return result;
    }

    private static AmpleException Changed(TxSource s) => new("AMP5436", $"The file {s.OriginalPath} changed while the package was made. Nothing was written; export again.");

    private static int RoleOrder(string role) => role switch { AmpleTx.Roles.Song => 0, AmpleTx.Roles.Settings => 1, AmpleTx.Roles.Source => 2, AmpleTx.Roles.Derived => 3, AmpleTx.Roles.Master => 4, _ => 5 };

    private static int ReadFull(Stream stream, byte[] buffer)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = stream.Read(buffer, total, buffer.Length - total);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    private static JsonObject EntryJson(TxEntry e)
    {
        JsonObject o = new()
        {
            ["path"] = e.Path,
            ["role"] = e.Role,
            ["encoding"] = e.Encoding,
            ["sha256"] = e.Sha256,
            ["size"] = e.Size,
            ["mediaType"] = e.MediaType,
            ["originalName"] = e.OriginalName,
            ["originalPath"] = e.OriginalPath,
            ["trailingNewline"] = e.TrailingNewline,
            ["bodyBytes"] = e.BodyBytes,
        };
        if (e.Info is not null)
        {
            o["info"] = e.Info.DeepClone();
        }

        return o;
    }

    private static (TxSource, TxEntry, byte[]?) Prepare(TxSource s)
    {
        byte[]? held = s.Bytes;
        if (s.Text is not null)
        {
            held = Utf8.GetBytes(s.Text);
        }

        long size;
        string sha;
        if (held is not null)
        {
            size = held.Length;
            sha = Convert.ToHexStringLower(SHA256.HashData(held));
        }
        else
        {
            using FileStream stream = new(s.File ?? throw new AmpleException("AMP5420", "A package file needs content."), FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
            size = stream.Length;
            sha = Convert.ToHexStringLower(SHA256.HashData(stream));
        }

        if (s.ExpectedSha256 is { } expected && expected != sha) throw Changed(s);
        bool asText = held is not null && IsPlainText(held);
        long body;
        bool trailing = false;
        if (asText)
        {
            string text = Utf8.GetString(held!);
            trailing = text.EndsWith('\n');
            string[] lines = text.Split('\n');
            int count = trailing ? lines.Length - 1 : lines.Length;
            body = 0;
            for (int i = 0; i < count; i++)
            {
                body += 1 + Utf8.GetByteCount(lines[i]) + 1;
            }
        }
        else
        {
            long lines = (size + AmpleTx.LineBytes - 1) / AmpleTx.LineBytes;
            body = ((size + 2) / 3 * 4) + lines;
        }

        TxEntry entry = new()
        {
            Path = s.Path,
            Role = s.Role,
            Encoding = asText ? "text" : "base64",
            Sha256 = sha,
            Size = size,
            MediaType = s.MediaType,
            OriginalName = s.OriginalName,
            OriginalPath = s.OriginalPath,
            TrailingNewline = trailing,
            BodyBytes = body,
            Info = s.Info,
        };
        return (s, entry, held);
    }

    /// <summary>Text that can be stored line by line without changing a byte: valid UTF-8, no byte order mark, no carriage returns, no control characters other than tab.</summary>
    private static bool IsPlainText(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return false;
        }

        foreach (byte b in bytes)
        {
            if (b == '\r' || b == 0 || (b < 0x20 && b != '\n' && b != '\t'))
            {
                return false;
            }
        }

        try
        {
            string text = new UTF8Encoding(false, true).GetString(bytes);
            return Utf8.GetBytes(text).AsSpan().SequenceEqual(bytes);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}

/// <summary>A package that was read: its head, its manifest and its entries (the bodies are read on demand).</summary>
/// <remarks>A package from <see cref="OpenAny"/> may own a temporary folder: dispose it when nothing of it is read any more.</remarks>
public sealed class TxPackage : IDisposable
{
    /// <summary>The most entries a package may hold, for every reader and for the writer (a project AMPLE exports has some hundreds).</summary>
    public const int MaxEntries = 20_000;

    /// <summary>The most bytes a package in a zip may unpack to. A bigger package is shared without the zip: nothing is unpacked then.</summary>
    public const long MaxUnwrappedBytes = 4L << 30;

    private static readonly UTF8Encoding Utf8 = new(false);

    private string? temporary;

    private TxPackage(string path)
    {
        FilePath = path;
    }

    /// <summary>Removes the temporary folder of a package that came out of a zip.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref temporary, null) is { } folder) DeleteQuietly(folder);
    }

    /// <summary>
    /// Opens a package, also one in a zip: that one is unpacked into a folder of its own below <paramref name="tmpFolder"/>, which is gone when the
    /// opening fails and when the package is disposed (security finding 213).
    /// </summary>
    /// <param name="path">The .ampletx or .ampletx.zip file.</param>
    /// <param name="tmpFolder">Where a zip may be unpacked.</param>
    /// <returns>The package.</returns>
    public static TxPackage OpenAny(string path, string tmpFolder)
    {
        string own = Path.Combine(tmpFolder, "unzip-" + Guid.NewGuid().ToString("N"));
        try
        {
            string plain = Unwrap(path, own);
            TxPackage package = Open(plain);
            if (plain != path) package.temporary = own;
            return package;
        }
        catch
        {
            DeleteQuietly(own);
            throw;
        }
    }

    private static void DeleteQuietly(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // another program looks at the file: it stays in the project's own tmp folder
        }
    }

    /// <summary>Gets the package file.</summary>
    public string FilePath { get; }

    /// <summary>Gets the format version of the package.</summary>
    public int Version { get; private set; }

    /// <summary><c>full</c> or <c>derived</c>.</summary>
    public string Kind { get; private set; } = string.Empty;

    /// <summary>Gets the manifest.</summary>
    public JsonObject Manifest { get; private set; } = [];

    /// <summary>Gets the entries.</summary>
    public IReadOnlyList<TxEntry> Entries { get; private set; } = [];

    /// <summary>Opens a package and reads its index (the bodies are skipped, so this is fast for big packages).</summary>
    public static TxPackage Open(string path) => Open(path, MaxEntries);

    /// <summary>
    /// The longest head line (#manifest, #entry) a package may have, and the most of all #entry lines together: a file without line breaks, or with long heads,
    /// is refused before it fills the memory.
    /// </summary>
    public const int MaxHeadBytes = 64 << 20;

    /// <summary>Opens a package and reads its index, refusing it as soon as it has more than <paramref name="maxEntries"/> entries (counted while reading).</summary>
    /// <param name="path">The .ampletx file.</param>
    /// <param name="maxEntries">The most entries the caller takes.</param>
    /// <returns>The package.</returns>
    public static TxPackage Open(string path, int maxEntries) => Open(path, maxEntries, MaxHeadBytes);

    internal static TxPackage Open(string path, int maxEntries, long maxHeads)
    {
        TxPackage package = new(path);
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
        long position = 0;
        string Read()
        {
            List<byte> line = [];
            int b;
            while ((b = stream.ReadByte()) >= 0)
            {
                position++;
                if (b == '\n')
                {
                    return Utf8.GetString([.. line]);
                }

                line.Add((byte)b);
                if (line.Count > MaxHeadBytes)
                {
                    throw new AmpleException("AMP5421", "A head line of the package is longer than " + (MaxHeadBytes >> 20) + " MB: it is not a package AMPLE made.");
                }
            }

            throw new AmpleException("AMP5421", "The package ends too early; it is not a complete .ampletx file.");
        }

        string first = Read();
        if (!first.StartsWith("#AMPLETX ", StringComparison.Ordinal) || !int.TryParse(first.AsSpan(9), out int version))
        {
            throw new AmpleException("AMP5421", "This is not an .ampletx file (it does not start with #AMPLETX).");
        }

        if (version < 1)
        {
            throw new AmpleException("AMP5421", $"The package says it has format {version}, which does not exist: it is damaged.");
        }

        package.Version = version;
        if (version > AmpleTx.FormatVersion)
        {
            throw new AmpleException("AMP5422", $"This package uses .ampletx format {version}; this AMPLE reads format {AmpleTx.FormatVersion} and older.");
        }

        string kindLine = Read();
        if (!kindLine.StartsWith("#kind ", StringComparison.Ordinal))
        {
            throw new AmpleException("AMP5421", "The package has no #kind line.");
        }

        package.Kind = kindLine[6..].Trim();
        string manifestLine = Read();
        if (!manifestLine.StartsWith("#manifest ", StringComparison.Ordinal))
        {
            throw new AmpleException("AMP5421", "The package has no #manifest line.");
        }

        package.Manifest = HeadObject(manifestLine[10..]) ?? throw new AmpleException("AMP5421", "The manifest of the package is not valid.");
        List<TxEntry> entries = [];
        HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);
        bool song = false;
        long heads = 0;
        while (true)
        {
            long lineStart = position;
            string line = Read();
            if (line == "#endpackage")
            {
                if (position != stream.Length) throw new AmpleException("AMP5421", "The package goes on after its end: it is damaged.");
                break;
            }

            if (!line.StartsWith("#entry ", StringComparison.Ordinal))
            {
                throw new AmpleException("AMP5421", "The package has a line that is not an entry head (the text is not shown: a file that is not a package must not echo its content).");
            }

            if (entries.Count >= maxEntries)
            {
                throw new AmpleException("AMP5421", $"The package holds more than {maxEntries} entries.");
            }

            heads += position - lineStart;
            if (heads > maxHeads)
            {
                throw new AmpleException("AMP5421", $"The entry heads of the package are longer than {maxHeads} bytes together: it is not a package AMPLE made.");
            }

            TxEntry entry = HeadObject(line[7..]) is { } head ? ReadHead(head, position) : throw DamagedHead();
            if (!paths.Add(entry.Path))
            {
                throw new AmpleException("AMP5421", $"The package holds {entry.Path} twice: it is damaged.");
            }

            if (entry.Role == AmpleTx.Roles.Song && song) throw new AmpleException("AMP5421", "The package holds more than one song: it is damaged.");
            song |= entry.Role == AmpleTx.Roles.Song;
            // the size is what the file says about itself: a negative one jumps back and the same head is read again for ever, a long one jumps past the end
            if (entry.BodyBytes < 0 || entry.BodyBytes > stream.Length - position)
            {
                throw new AmpleException("AMP5421", $"The entry {entry.Path} says its body has a length that does not fit in the file: the package is damaged.");
            }

            // and the size of the file belongs to the length of its body: who makes room for the one is not given the other
            if (!Fits(entry))
            {
                throw new AmpleException("AMP5421", $"The entry {entry.Path} does not have the size that it says: the package is damaged.");
            }

            stream.Seek(entry.BodyBytes, SeekOrigin.Current);
            position += entry.BodyBytes;
            if (Read() != "#end")
            {
                throw new AmpleException("AMP5421", $"The entry {entry.Path} does not end where it should: the package is damaged.");
            }

            entries.Add(entry);
        }

        package.Entries = entries;
        return package;
    }

    // Base64 has one length for every size. A text has a mark for every line and at most one line break more than the file, and every line but the last has a byte of its own
    private static bool Fits(TxEntry entry)
    {
        long size = entry.Size, body = entry.BodyBytes;
        if (size < 0 || size > body) return false;   // so nothing below can overflow
        if (entry.Encoding == "text") return body == 0 || (body > size && body - size <= size + 2);
        return body == ((size + 2) / 3 * 4) + ((size + AmpleTx.LineBytes - 1) / AmpleTx.LineBytes);
    }

    // the JSON object of a head line, or null: text that is no JSON, or JSON that is no object, is a damaged package and no error of the program (SA-14)
    private static JsonObject? HeadObject(string text)
    {
        try
        {
            JsonObject? o = JsonNode.Parse(text) as JsonObject;
            Read(o);
            return o;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    // reads every name and text once: a name that is there twice, or half of a surrogate pair (InvalidOperationException), is noticed here and not where it is used
    private static void Read(JsonNode? node)
    {
        if (node is JsonObject o) foreach ((_, JsonNode? each) in o) Read(each);
        else if (node is JsonArray a) foreach (JsonNode? each in a) Read(each);
        else if (node is JsonValue v) _ = v.TryGetValue(out string? _);
    }

    private static AmpleException DamagedHead() =>
        new("AMP5421", "The head of an entry of the package is not valid (the text is not shown): the package is damaged.");

    private static TxEntry ReadHead(JsonObject o, long bodyOffset)
    {
        T Need<T>(string name) => o[name] is JsonValue v && v.TryGetValue(out T? value) && value is not null ? value : throw DamagedHead();
        T Optional<T>(string name, T otherwise) => o[name] is null ? otherwise : Need<T>(name);
        return new TxEntry
        {
            Path = Need<string>("path"),
            Role = Need<string>("role"),
            Encoding = Need<string>("encoding") is ("text" or "base64") and var encoding ? encoding : throw DamagedHead(),
            Sha256 = Hash(Need<string>("sha256")),
            Size = Need<long>("size"),
            MediaType = Optional("mediaType", string.Empty),
            OriginalName = Optional("originalName", string.Empty),
            OriginalPath = Optional("originalPath", string.Empty),
            TrailingNewline = Optional("trailingNewline", false),
            BodyBytes = Need<long>("bodyBytes"),
            Info = o["info"] as JsonObject,
            BodyOffset = bodyOffset,
        };
    }

    // a file is kept under the hash of its entry, so the hash is a hash and never the text of a path (security finding 262)
    private static string Hash(string text) => Takebank.IsId("sha256:" + text) ? text : throw DamagedHead();

    /// <summary>Finds an entry by its path.</summary>
    public TxEntry? Find(string path) => Entries.FirstOrDefault(e => string.Equals(e.Path, path, StringComparison.Ordinal));

    /// <summary>Reads the bytes of an entry into a stream and checks the size and the SHA-256.</summary>
    public void CopyTo(TxEntry entry, Stream destination)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(destination);
        using FileStream stream = new(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
        stream.Seek(entry.BodyOffset, SeekOrigin.Begin);
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long written = 0;
        void Put(byte[] data, int count)
        {
            if (written + count > entry.Size) throw Mismatch(entry);   // before it is written: a file never becomes longer than it says
            hash.AppendData(data, 0, count);
            destination.Write(data, 0, count);
            written += count;
        }

        byte[] buffer = new byte[1 << 16];
        long left = entry.BodyBytes;
        if (entry.Encoding == "text")
        {
            // every line of the body is "|" with the text and a line break; the last line break is only of the file when the head says so
            byte[] text = new byte[buffer.Length + 1];
            bool lineStart = true, held = false;
            while (left > 0)
            {
                int read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                if (read == 0) throw new AmpleException("AMP5421", "The package ends too early.");
                left -= read;
                int to = 0;
                for (int i = 0; i < read; i++)
                {
                    if (!lineStart)
                    {
                        if (buffer[i] == '\n') lineStart = held = true;
                        else text[to++] = buffer[i];
                        continue;
                    }

                    if (buffer[i] != '|') throw new AmpleException("AMP5421", $"The text entry {entry.Path} has a line without its | mark.");
                    if (held) text[to++] = (byte)'\n';
                    lineStart = held = false;
                }

                Put(text, to);
            }

            if (!lineStart) throw new AmpleException("AMP5421", $"The text entry {entry.Path} does not end where it should: the package is damaged.");
            if (held && entry.TrailingNewline) Put("\n"u8.ToArray(), 1);
        }
        else
        {
            StringBuilder pending = new();
            while (left > 0)
            {
                int read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                if (read == 0)
                {
                    throw new AmpleException("AMP5421", $"The entry {entry.Path} ends too early.");
                }

                left -= read;
                for (int i = 0; i < read; i++)
                {
                    if (buffer[i] != '\n' && buffer[i] != '\r')
                    {
                        pending.Append((char)buffer[i]);
                    }
                }

                int usable = pending.Length / 4 * 4;
                if (usable > 0)
                {
                    byte[] decoded = Decoded(entry, pending.ToString(0, usable));
                    pending.Remove(0, usable);
                    Put(decoded, decoded.Length);
                }
            }

            if (pending.Length > 0)
            {
                byte[] decoded = Decoded(entry, pending.ToString());
                Put(decoded, decoded.Length);
            }

        }

        string sha = Convert.ToHexStringLower(hash.GetHashAndReset());
        if (written != entry.Size || !string.Equals(sha, entry.Sha256, StringComparison.Ordinal))
        {
            throw Mismatch(entry);
        }
    }

    private static AmpleException Mismatch(TxEntry entry) =>
        new("AMP5423", $"The file {entry.Path} in the package does not match its SHA-256 and size: the package is damaged.");

    private static byte[] Decoded(TxEntry entry, string base64)
    {
        try
        {
            return Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            throw new AmpleException("AMP5421", $"The entry {entry.Path} holds characters that cannot be in it: the package is damaged.");
        }
    }

    /// <summary>Reads an entry that is text.</summary>
    public string ReadText(TxEntry entry)
    {
        using MemoryStream memory = new();
        CopyTo(entry, memory);
        return Utf8.GetString(memory.ToArray());
    }

    /// <summary>Reads a whole entry into memory (for small files only).</summary>
    public byte[] ReadBytes(TxEntry entry)
    {
        using MemoryStream memory = new();
        CopyTo(entry, memory);
        return memory.ToArray();
    }

    /// <summary>Gets the SHA-256 of the package file.</summary>
    public string FileSha256()
    {
        using FileStream stream = new(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    /// <summary>Makes the plain package file out of a <c>.ampletx.zip</c> (the package that is inside it is written to <paramref name="folder"/>); a plain package is returned as it is.</summary>
    public static string Unwrap(string path, string folder) => Unwrap(path, folder, MaxUnwrappedBytes);

    internal static string Unwrap(string path, string folder, long maxBytes)
    {
        if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        try
        {
            using System.IO.Compression.ZipArchive zip = System.IO.Compression.ZipFile.OpenRead(path);
            System.IO.Compression.ZipArchiveEntry inner = zip.Entries.FirstOrDefault(e => e.Name.EndsWith(".ampletx", StringComparison.OrdinalIgnoreCase))
                ?? throw new AmpleException("AMP5421", "The zip does not contain an .ampletx file.");
            Directory.CreateDirectory(folder);
            string target = Path.Combine(folder, "inner.ampletx");   // a fixed name: the name inside the zip is text from outside
            Ample.Audio.IO.SafeZip.ExtractEntry(inner, target, maxBytes);
            return target;
        }
        catch (InvalidDataException ex)
        {
            throw new AmpleException("AMP5421", "The zip of the package is damaged.", ex);
        }
    }

    /// <summary>Puts the package in a normal zip next to it, with the highest compression (the package itself stays exactly as it is).</summary>
    public static string Compress(string packagePath) => Compress(packagePath, MaxUnwrappedBytes);

    internal static string Compress(string packagePath, long maxBytes)
    {
        if (new FileInfo(packagePath).Length > maxBytes)
        {
            throw new AmpleException("AMP5420", $"The package is larger than {maxBytes >> 30} GB, and no AMPLE would open it from a zip. Export it without the zip.");
        }

        string zipPath = packagePath + ".zip";
        FileStream file = Ample.Audio.IO.AtomicFile.CreateTemp(zipPath, out string temporary);
        try
        {
            using (file)
            using (System.IO.Compression.ZipArchive zip = new(file, System.IO.Compression.ZipArchiveMode.Create))
            {
                System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(zip, packagePath, Path.GetFileName(packagePath), System.IO.Compression.CompressionLevel.SmallestSize);
            }
        }
        catch
        {
            Ample.Audio.IO.AtomicFile.TryDelete(temporary);
            throw;
        }

        try
        {
            Ample.Audio.IO.AtomicFile.MoveOrDelete(temporary, zipPath, overwrite: false);
        }
        catch (IOException) when (File.Exists(zipPath))
        {
            throw new AmpleException("AMP5435", $"There is already a file called {Path.GetFileName(zipPath)}. Choose another name: an existing package is never overwritten.");
        }

        return zipPath;
    }
}
